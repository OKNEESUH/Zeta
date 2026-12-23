using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Park.Core.Configuration;
using Park.Core.Models;

namespace Park.Library;

public enum DownloadStatus
{
    Queued,
    Running,
    Paused,
    Completed,
    Failed,
    Cancelling,
}

public delegate void VideoDownloadProgress(double fraction, long bytesReceived, long? totalBytes);

public sealed class DownloadTaskItem
{
    public required string Uid { get; init; }
    public required WorkItem Work { get; init; }
    public required string ChapterId { get; init; }
    public required string ChapterTitle { get; init; }
    public required string DirectoryPath { get; init; }
    public DownloadStatus Status { get; set; } = DownloadStatus.Queued;
    private int _completedUnits;
    public int CompletedUnits
    {
        get => Volatile.Read(ref _completedUnits);
        set => Volatile.Write(ref _completedUnits, value);
    }
    public void MarkUnitCompleted() => Interlocked.Increment(ref _completedUnits);
    public int TotalUnits { get; set; }
    public string? ErrorMessage { get; set; }
    public long CreatedAt { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    internal CancellationTokenSource? ActiveCts { get; set; }
    internal TaskCompletionSource? Settled { get; set; }

    public double ProgressRatio => TotalUnits > 0 ? Math.Clamp((double)CompletedUnits / TotalUnits, 0.0, 1.0) : 0.0;
}

/// <summary>
/// Three-tier concurrency download scheduler aligned with DEVELOPMENT.md:
/// - downloadSiteConcurrency (default 3): max active sites simultaneously
/// - downloadTaskConcurrency (default 1): max active tasks per site
/// - downloadConcurrency (default 3): max concurrent pages inside a comic chapter task
/// Supports atomic pending.json -> pages.json publication and deletion intents.
/// </summary>
public sealed partial class DownloadCoordinator
{
    private readonly ParkDatabase _db;
    private readonly Lock _lock = new();
    private readonly List<DownloadTaskItem> _tasks = [];
    private readonly Dictionary<string, string> _invalid = new(StringComparer.Ordinal);
    private IReadOnlyList<StoredMovie> _movies = [];
    public sealed record StoredMovie(WorkItem Work, DownloadStatus Status, IReadOnlyList<ChapterInfo> Available, ChapterInfo? Next,
        int CompletedUnits = 0, int TotalUnits = 0, double Progress = 0.0, string? Error = null,
        long? TransferBytesPerSecond = null, long? TransferRemainingSeconds = null);
    private readonly Dictionary<string, double> _videoProgress = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _videoProgressAt = new(StringComparer.Ordinal);
    private sealed class VideoTransferSample
    {
        public long Bytes;
        public long? Total;
        public long SampleBytes;
        public long SampleAt;
        public long UpdatedAt;
        public double BytesPerSecond;
    }
    private readonly Dictionary<string, VideoTransferSample> _videoTransfers = new(StringComparer.Ordinal);
    public IReadOnlyList<StoredMovie> StoredMovies
    {
        get
        {
            lock (_lock)
            {
                if (_videoProgress.Count == 0 && _videoTransfers.Count == 0) return _movies;
                return _movies.Select(m => _videoProgress.TryGetValue(m.Work.Uid, out var progress)
                    ? m with { Progress = progress } : m).Select(m =>
                {
                    if (!_videoTransfers.TryGetValue(m.Work.Uid, out var transfer) ||
                        Environment.TickCount64 - transfer.UpdatedAt > 3000 || transfer.BytesPerSecond <= 0)
                        return m;
                    var remaining = transfer.Total is > 0 && transfer.Bytes < transfer.Total
                        ? (long?)Math.Ceiling((transfer.Total.Value - transfer.Bytes) / transfer.BytesPerSecond)
                        : null;
                    return m with { TransferBytesPerSecond = (long)Math.Round(transfer.BytesPerSecond), TransferRemainingSeconds = remaining };
                }).ToArray();
            }
        }
    }
    private readonly SemaphoreSlim _recovering = new(1, 1);
    private readonly HashSet<string> _activeSites = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _activeTasksPerSite = new(StringComparer.Ordinal);
    private bool _suspended;
    private readonly HashSet<string> _interrupted = new(StringComparer.Ordinal);
    private readonly HashSet<string> _activeVideos = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (CancellationTokenSource Cancel, TaskCompletionSource Settled)> _videoJobs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deletingVideos = new(StringComparer.Ordinal);

    public event Action? TasksChanged;

    public Func<DownloadTaskItem, int, CancellationToken, Task>? ExecuteAdapter { get; set; }

    /// <summary>视频任务执行器（Park.App 侧实现：经回环 HLS 下载并改写 download_tasks）。</summary>
    public Func<StoredMovie, VideoDownloadProgress, CancellationToken, Task>? ExecuteVideoAdapter { get; set; }

    public DownloadCoordinator(ParkDatabase db)
    {
        _db = db;
    }

    public IReadOnlyList<DownloadTaskItem> Snapshot()
    {
        lock (_lock) return [.. _tasks];
    }

    public Task<string> ExportEpisodeAsync(WorkItem work, ChapterInfo chapter, string directory, CancellationToken cancellation) =>
        _db.Progress.ExportVideoEpisodeAsync(new(work.Source, work.Id, chapter.Id), directory, cancellation);

    public async Task ChooseEpisodeLineAsync(StoredMovie movie, ChapterInfo chapter, Park.Native.Bindings.VideoLines lines, uint index)
    {
        await _db.Progress.ChooseEpisodeLineAsync(new(movie.Work.Source, movie.Work.Id, chapter.Id), lines, index).ConfigureAwait(false);
        // 共享事务将待重试状态改为排队，运行中的任务保留原状态。只更新此次操作的任务。
        lock (_lock)
            _movies = _movies.Select(m => m.Work.Uid == movie.Work.Uid && m.Status != DownloadStatus.Running
                ? m with { Status = DownloadStatus.Queued } : m).ToArray();
        TasksChanged?.Invoke();
    }

    public IReadOnlyList<KeyValuePair<string, string>> InvalidRecords()
    {
        lock (_lock) return [.. _invalid];
    }

    private static DownloadTaskItem? ReadRecord(Microsoft.Data.Sqlite.SqliteDataReader row) => ReadRecord(row, out _);

    private static DownloadTaskItem? ReadRecord(Microsoft.Data.Sqlite.SqliteDataReader row, out StoredMovie? movie)
    {
        movie = null;
        try
        {
            var uid = row.GetString(0);
            var source = row.GetString(1);
            using var doc = JsonDocument.Parse(row.GetString(2));
            var root = doc.RootElement;
            if (root.TryGetProperty("media", out var media) && media.GetString() == "video" &&
                root.TryGetProperty("item", out var item) && item.Deserialize<JsonObject>() is { } metadata &&
                metadata["source"]?.ToString() == source)
            {
                var stored = WorkItem.FromJson(source, metadata, "video");
                if (stored.Id.Length == 0 || uid != $"{source}:{stored.Id}") return null;
                var movieStatus = root.GetProperty("status").GetInt32();
                if (movieStatus is < 0 or > 4) return null;
                var chapters = root.GetProperty("chapters").EnumerateArray()
                    .Select(c => new ChapterInfo(c.GetProperty("id").GetString() ?? throw new JsonException(),
                        c.GetProperty("title").GetString() ?? throw new JsonException())).ToList();
                var completed = root.TryGetProperty("completed", out var done)
                    ? done.Deserialize<HashSet<string>>() ?? throw new JsonException() : [];
                bool removing = root.TryGetProperty("deletingChapters", out var deleting) && deleting.ValueKind != JsonValueKind.Null;
                if (removing)
                {
                    var removed = deleting.Deserialize<string[]>() ?? throw new JsonException();
                    if (removed.Length == 0) completed.Clear();
                    else completed.ExceptWith(removed);
                }
                var next = removing || movieStatus == (int)DownloadStatus.Completed ? null : chapters.FirstOrDefault(c => !completed.Contains(c.Id));
                var available = chapters.Where(c => completed.Contains(c.Id)).ToArray();
                var error = root.TryGetProperty("error", out var errorElement) && errorElement.ValueKind == JsonValueKind.String
                    ? errorElement.GetString() : null;
                var movieProgress = chapters.Count > 0 ? Math.Min(1.0, (double)available.Length / chapters.Count) : 0.0;
                movie = new StoredMovie(stored, (DownloadStatus)movieStatus, available, next,
                    available.Length, chapters.Count, movieProgress, error);
                return null;
            }
            if (root.GetProperty("work").Deserialize<System.Text.Json.Nodes.JsonObject>() is not { } workData) return null;
            var work = WorkItem.FromJson(source, workData);
            var chapter = root.GetProperty("chapterId").GetString();
            if (string.IsNullOrEmpty(work.Id) || string.IsNullOrEmpty(chapter) || uid != $"{source}:{work.Id}:{chapter}") return null;
            var state = root.TryGetProperty("status", out var st) ? st.GetString() : null;
            var status = Enum.TryParse<DownloadStatus>(state, true, out var parsed) ? parsed : DownloadStatus.Paused;
            return new DownloadTaskItem
            {
                Uid = uid, Work = work, ChapterId = chapter,
                ChapterTitle = root.GetProperty("chapterTitle").GetString() ?? string.Empty,
                DirectoryPath = row.GetString(3), CreatedAt = row.GetInt64(4),
                CompletedUnits = root.TryGetProperty("completed", out var cu) ? cu.GetInt32() : 0,
                TotalUnits = root.TryGetProperty("total", out var tu) ? tu.GetInt32() : 0,
                Status = status == DownloadStatus.Running ? DownloadStatus.Queued : status,
            };
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or FormatException or InvalidOperationException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }

    public async Task LoadFromDatabaseAsync(CancellationToken ct = default)
    {
        var (loaded, invalid, movies) = await _db.ReadAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT uid, source, json, dir, created_at FROM download_tasks ORDER BY created_at DESC;";
            var list = new List<DownloadTaskItem>();
            var damaged = new Dictionary<string, string>(StringComparer.Ordinal);
            var storedMovies = new List<StoredMovie>();
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                if (ReadRecord(r, out var movie) is { } task) list.Add(task);
                else if (movie is not null) storedMovies.Add(movie);
                else damaged.Add(r.GetString(0), r.GetString(1));
            }
            return (list, damaged, storedMovies);
        }, ct).ConfigureAwait(false);
        lock (_lock)
        {
            _movies = movies.AsReadOnly();
            _tasks.Clear();
            _tasks.AddRange(loaded);
            _invalid.Clear();
            foreach (var entry in invalid) _invalid.Add(entry.Key, entry.Value);
            foreach (var key in _videoProgress.Keys.Where(key => !_activeVideos.Contains(key)).ToArray())
            {
                _videoProgress.Remove(key);
                _videoProgressAt.Remove(key);
                _videoTransfers.Remove(key);
            }
        }
        foreach (var pending in loaded.Where(t => t.Status == DownloadStatus.Cancelling))
        {
            if (!IsOwnedDirectoryPath(pending.DirectoryPath)) continue;
            try { await DeleteTaskAsync(pending.Uid, ct).ConfigureAwait(false); }
            catch (IOException) { /* 保留删除意图，允许从下载页重试。 */ }
            catch (UnauthorizedAccessException) { /* 下载目录可能暂时不可访问。 */ }
        }
        PumpQueue();
        TasksChanged?.Invoke();
    }

    public async Task RecoverRecordAsync(string uid, bool remove, CancellationToken ct = default)
    {
        await _recovering.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (_lock) { if (!_invalid.ContainsKey(uid)) return; }
            var restored = await _db.WriteTransactionAsync<DownloadTaskItem?>(async (conn, tx) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$uid", uid);
                cmd.CommandText = "SELECT uid, source, json, dir, created_at FROM download_tasks WHERE uid=$uid";
                await using (var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
                    if (ReadRecord(reader, out var movie) is { } healthy) return healthy;
                    if (movie is not null) throw new InvalidOperationException();
                }
                if (!remove) throw new InvalidDataException();
                cmd.CommandText = "DELETE FROM download_tasks WHERE uid=$uid";
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                return null;
            }, ct).ConfigureAwait(false);
            lock (_lock)
            {
                _invalid.Remove(uid);
                if (restored is not null) _tasks.Insert(0, restored);
            }
            TasksChanged?.Invoke();
            if (restored?.Status == DownloadStatus.Cancelling &&
                IsOwnedDirectoryPath(restored.DirectoryPath))
                await DeleteTaskAsync(uid, ct).ConfigureAwait(false);
            else if (restored is not null) PumpQueue();
        }
        finally { _recovering.Release(); }
    }

    public Task AdoptFavoriteChaptersAsync(WorkItem work, IReadOnlyList<string> chapters) =>
        AdoptChaptersAsync(work.Source, work.Id, chapters, DownloadStatus.Queued);

    public async Task ImportComicAsync(string path, string chapterTitle)
    {
        var id = await _db.Progress.ImportComicAsync(path, AppSettings.Instance.DownloadDirectory, chapterTitle).ConfigureAwait(false);
        await AdoptChaptersAsync("local", id, ["_"], DownloadStatus.Completed).ConfigureAwait(false);
    }

    private async Task AdoptChaptersAsync(string source, string id, IReadOnlyList<string> chapters, DownloadStatus status)
    {
        if (chapters.Count == 0) return;
        var added = await _db.ReadAsync(async conn =>
        {
            var records = new List<DownloadTaskItem>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT uid,source,json,dir,created_at FROM download_tasks WHERE uid=$uid AND source=$source";
            cmd.Parameters.AddWithValue("$source", source);
            var key = cmd.Parameters.Add("$uid", Microsoft.Data.Sqlite.SqliteType.Text);
            foreach (var chapter in chapters)
            {
                key.Value = $"{source}:{id}:{chapter}";
                await using var rows = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
                if (await rows.ReadAsync().ConfigureAwait(false) && ReadRecord(rows) is { } task && task.Status == status)
                    records.Add(task);
            }
            return records;
        }).ConfigureAwait(false);
        lock (_lock)
        {
            foreach (var task in added)
                if (_tasks.All(other => other.Uid != task.Uid)) _tasks.Insert(0, task);
        }
        TasksChanged?.Invoke();
        PumpQueue();
    }

    public async Task<DownloadTaskItem> EnqueueAsync(WorkItem work, string chapterId, string chapterTitle, CancellationToken ct = default)
    {
        var uid = $"{work.Source}:{work.Id}:{chapterId}";
        DownloadTaskItem? existing;
        lock (_lock)
        {
            if (_invalid.ContainsKey(uid)) throw new InvalidDataException();
            existing = _tasks.FirstOrDefault(t => t.Uid == uid);
            if (existing is not null)
            {
                if (existing.Status is DownloadStatus.Paused or DownloadStatus.Failed)
                {
                    existing.Status = DownloadStatus.Queued;
                    existing.ErrorMessage = null;
                }
            }
        }

        if (existing is not null)
        {
            await PersistTaskAsync(existing, ct).ConfigureAwait(false);
            TasksChanged?.Invoke();
            PumpQueue();
            return existing;
        }

        DownloadTaskItem item;
        lock (_lock)
        {
            item = new DownloadTaskItem
            {
                Uid = uid,
                Work = work,
                ChapterId = chapterId,
                ChapterTitle = chapterTitle,
                DirectoryPath = UniqueDirectory(OwnedDirectory(work, chapterTitle, uid)),
            };
            _tasks.Insert(0, item);
        }
        await PersistTaskAsync(item, ct).ConfigureAwait(false);
        TasksChanged?.Invoke();
        PumpQueue();
        return item;
    }

    private static string OwnedDirectory(WorkItem work, string chapterTitle, string uid)
    {
        var source = DownloadNaming.Clean(work.Source, 32);
        if (source.Length == 0) source = "source";
        var name = DownloadNaming.Compose(work.Title, chapterTitle, 96);
        if (name.Length == 0)
            name = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(uid)))[..24];
        return Path.Combine(AppSettings.Instance.DownloadDirectory, source, name);
    }

    /// <summary>同一作品/章节重复入队时给目录追加「 (2)」等序号，避免复用已有下载目录。</summary>
    private string UniqueDirectory(string directory)
    {
        if (!Directory.Exists(directory) && _tasks.All(t =>
                !string.Equals(Path.TrimEndingDirectorySeparator(t.DirectoryPath), directory, StringComparison.OrdinalIgnoreCase)))
            return directory;
        for (var n = 2; ; n++)
        {
            var candidate = $"{directory} ({n})";
            if (!Directory.Exists(candidate) && _tasks.All(t =>
                    !string.Equals(Path.TrimEndingDirectorySeparator(t.DirectoryPath), candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
    }

    /// <summary>下载目录下恰为「一级来源 / 一级作品」的相对路径（兼容旧哈希目录与新标题目录）。</summary>
    private static bool IsOwnedDirectoryPath(string path)
    {
        try
        {
            var allowedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppSettings.Instance.DownloadDirectory));
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var rel = Path.GetRelativePath(allowedRoot, full);
            if (Path.IsPathRooted(rel) || rel is "." or ".." ||
                rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return false;
            var parts = rel.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0;
        }
        catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public void Pause(string uid)
    {
        DownloadTaskItem? target;
        lock (_lock)
        {
            target = _tasks.FirstOrDefault(t => t.Uid == uid);
            if (target is null) return;
            if (target.Status == DownloadStatus.Queued)
            {
                target.Status = DownloadStatus.Paused;
            }
            else if (target.Status == DownloadStatus.Running)
            {
                target.Status = DownloadStatus.Paused;
                target.ActiveCts?.Cancel();
            }
        }
        _ = PersistTaskAsync(target);
        TasksChanged?.Invoke();
    }

    public void ResumeTask(string uid)
    {
        DownloadTaskItem? target;
        lock (_lock)
        {
            target = _tasks.FirstOrDefault(t => t.Uid == uid);
            if (target is null || target.Status is not (DownloadStatus.Paused or DownloadStatus.Failed)) return;
            target.Status = DownloadStatus.Queued;
            target.ErrorMessage = null;
        }
        _ = PersistTaskAsync(target);
        TasksChanged?.Invoke();
        PumpQueue();
    }

    public async Task<int> DeleteReadChaptersAsync(LibraryStore library, CancellationToken ct = default)
    {
        var candidates = Snapshot().Where(t => t.Status == DownloadStatus.Completed && t.Work.MediaKind == "comic"
            && t.Work.Source is not ("local" or "_local"));
        int removed = 0;
        foreach (var work in candidates.GroupBy(t => (t.Work.Source, t.Work.Id)))
        {
            var chapters = await library.GetChapterProgressAsync(work.Key.Source, work.Key.Id, ct).ConfigureAwait(false);
            foreach (var task in work.Where(t => chapters.GetValueOrDefault(t.ChapterId)?.Read == true))
            {
                await DeleteTaskAsync(task.Uid, ct).ConfigureAwait(false);
                removed++;
            }
        }
        return removed;
    }

    public async Task DeleteTaskAsync(string uid, CancellationToken ct = default)
    {
        DownloadTaskItem? target;
        Task settled;
        lock (_lock)
        {
            target = _tasks.FirstOrDefault(t => t.Uid == uid);
            if (target is null) return;
            target.Status = DownloadStatus.Cancelling;
            target.ActiveCts?.Cancel();
            settled = target.Settled?.Task ?? Task.CompletedTask;
        }
        TasksChanged?.Invoke();

        // Persist deletion intent before deleting files & DB row per DEVELOPMENT.md
        await PersistTaskAsync(target, ct).ConfigureAwait(false);
        await settled.WaitAsync(ct).ConfigureAwait(false);

        if (Directory.Exists(target.DirectoryPath))
        {
            var fullTarget = Path.GetFullPath(target.DirectoryPath);
            var allowedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppSettings.Instance.DownloadDirectory));
            var rel = Path.GetRelativePath(allowedRoot, fullTarget);
            if (Path.IsPathRooted(rel) || rel is "." or ".." || rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new IOException("下载目录不可用");
            for (var folder = new DirectoryInfo(fullTarget); !string.Equals(folder.FullName, allowedRoot, StringComparison.OrdinalIgnoreCase); folder = folder.Parent!)
                if (folder.LinkTarget is not null) throw new IOException("下载目录不可用");
            Directory.Delete(fullTarget, recursive: true);
        }

        await _db.WriteTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM download_tasks WHERE uid = $u;";
            cmd.Parameters.AddWithValue("$u", uid);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        lock (_lock)
        {
            _tasks.Remove(target);
        }
        TasksChanged?.Invoke();
    }

    public async Task DeleteVideoAsync(string source, string work, string[] chapters)
    {
        var uid = source + ":" + work;
        (CancellationTokenSource Cancel, TaskCompletionSource Settled)? job;
        lock (_lock)
        {
            if (!_deletingVideos.Add(uid)) return;
            job = _videoJobs.TryGetValue(uid, out var active) ? active : null;
        }
        try
        {
            if (job is { } running)
            {
                try { await running.Cancel.CancelAsync().ConfigureAwait(false); }
                catch (ObjectDisposedException) { }
                await running.Settled.Task.ConfigureAwait(false);
            }
            await _db.Progress.DeleteDownloadAsync(source, work, chapters).ConfigureAwait(false);
            await LoadFromDatabaseAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (_lock) _deletingVideos.Remove(uid);
            TasksChanged?.Invoke();
            PumpQueue();
        }
    }

    public async Task SuspendAllAsync()
    {
        Task[] pending;
        lock (_lock)
        {
            _suspended = true;
            foreach (var item in _tasks.Where(t => t.Status == DownloadStatus.Running))
                _interrupted.Add(item.Uid);
            pending = _tasks.Where(t => t.ActiveCts is not null)
                .SelectMany(t => new[] { t.Settled!.Task, t.ActiveCts!.CancelAsync() }).Concat(SuspendGameJobs()).ToArray();
        }
        await Task.WhenAll(pending).ConfigureAwait(false);
    }

    public void ResumeAll()
    {
        lock (_lock)
        {
            foreach (var task in _tasks.Where(t => t.Status == DownloadStatus.Paused && _interrupted.Contains(t.Uid)))
                task.Status = DownloadStatus.Queued;
            _interrupted.Clear();
            ResumeGameJobs();
            _suspended = false;
        }
        PumpQueue();
    }

    private void PumpQueue()
    {
        var maxSites = AppSettings.Instance.DownloadSiteConcurrency;
        var maxTasksPerSite = AppSettings.Instance.DownloadTaskConcurrency;
        var pageConcurrency = AppSettings.Instance.DownloadConcurrency;

        var toStart = new List<(DownloadTaskItem Task, CancellationTokenSource Cts)>();
        var games = new List<GameJob>();
        var videos = new List<(StoredMovie Movie, CancellationTokenSource Cts)>();
        lock (_lock)
        {
            if (_suspended || (ExecuteAdapter is null && ExecuteVideoAdapter is null)) return;
            foreach (var candidate in _tasks.Where(t => t.Status == DownloadStatus.Queued && t.ActiveCts is null))
            {
                var src = candidate.Work.Source;
                if (!ReserveSite(src,maxSites,maxTasksPerSite)) continue;

                var cts = new CancellationTokenSource();
                candidate.Status = DownloadStatus.Running;
                candidate.ActiveCts = cts;
                candidate.Settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                toStart.Add((candidate, cts));
            }
            foreach (var job in _games.Values)
            {
                if (job.Cancel is not null || !ReserveSite(job.Key.Source,maxSites,maxTasksPerSite)) continue;
                job.Cancel = new CancellationTokenSource();
                games.Add(job);
            }
            if (ExecuteVideoAdapter is not null)
            {
                foreach (var movie in _movies.Where(m => m.Next is not null &&
                             m.Status is DownloadStatus.Queued or DownloadStatus.Running &&
                             !_activeVideos.Contains(m.Work.Uid) && !_deletingVideos.Contains(m.Work.Uid)))
                {
                    if (!ReserveSite(movie.Work.Source, maxSites, maxTasksPerSite)) continue;
                    if (!_activeVideos.Add(movie.Work.Uid)) continue;
                    var cancel = new CancellationTokenSource();
                    _videoJobs[movie.Work.Uid] = (cancel, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
                    videos.Add((movie, cancel));
                }
            }
        }

        foreach (var (task, cts) in toStart)
        {
            TasksChanged?.Invoke();
            _ = RunSingleTaskAsync(task, pageConcurrency, cts);
        }
        foreach (var game in games) _ = Task.Run(() => RunGameAsync(game));
        foreach (var (movie, cts) in videos) _ = RunVideoMovieAsync(movie, cts);
    }

    /// <summary>把「下载」对话框选中的章节加入视频任务（选线由原生按 grants 生成 videoSelection）。</summary>
    public async Task EnqueueVideoAsync(WorkItem work, IReadOnlyList<ChapterInfo> chapters,
        Park.Native.Bindings.VideoLines lines, uint index, CancellationToken ct = default)
    {
        if (chapters.Count == 0) return;
        var title = DownloadNaming.Clean(work.Title, 40);
        var fallback = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{work.Source}:{work.Id}")))[..16];
        var root = Path.Combine(AppSettings.Instance.DownloadDirectory, title.Length > 0 ? title : fallback);
        Directory.CreateDirectory(root);
        var single = chapters.Count == 1 ? chapters[0].Id : null;
        var domain = work.RawJson["domain"]?.ToString() ?? work.Category;
        var book = new Park.Native.Bindings.DownloadBook(work.Source, work.Id, work.Title, "video", domain,
            work.Cover, single);
        var list = chapters.Select(c => new Park.Native.Bindings.OfflineChapter(c.Id, c.Title)).ToArray();
        await _db.Progress.EnqueueVideoAsync(book, list, root, lines, index)
            .ConfigureAwait(false);
        await LoadFromDatabaseAsync(ct).ConfigureAwait(false);
        TasksChanged?.Invoke();
    }

    private async Task RunVideoMovieAsync(StoredMovie movie, CancellationTokenSource cts)
    {
        var uid = movie.Work.Uid;
        lock (_lock)
        {
            _movies = _movies.Select(m => m.Work.Uid == uid ? m with { Status = DownloadStatus.Running } : m).ToArray();
            _videoProgress[uid] = movie.Progress;
            _videoProgressAt.Remove(uid);
            _videoTransfers.Remove(uid);
        }
        TasksChanged?.Invoke();
        try
        {
            if (ExecuteVideoAdapter is { } adapter)
                await adapter(movie, (progress, bytes, total) => ReportVideoProgress(uid, progress, bytes, total), cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }
        finally
        {
            // Keep the job registered until its final database refresh has
            // finished, so deletion cannot race a stale refresh or restart it.
            try { await LoadFromDatabaseAsync().ConfigureAwait(false); } catch (Exception) { }
            TaskCompletionSource? settled;
            lock (_lock)
            {
                settled = _videoJobs.Remove(uid, out var job) ? job.Settled : null;
                _activeVideos.Remove(uid);
                _videoProgress.Remove(uid);
                _videoProgressAt.Remove(uid);
                _videoTransfers.Remove(uid);
                ReleaseSite(movie.Work.Source);
            }
            cts.Dispose();
            settled?.TrySetResult();
            TasksChanged?.Invoke();
            PumpQueue();
        }
    }

    private bool ReserveSite(string site,int maxSites,int perSite)
    {
        _activeTasksPerSite.TryGetValue(site,out var count);
        if (count >= perSite || count == 0 && _activeSites.Count >= maxSites) return false;
        _activeSites.Add(site);
        _activeTasksPerSite[site] = count + 1;
        return true;
    }

    private void ReleaseSite(string site)
    {
        if (--_activeTasksPerSite[site] == 0)
        {
            _activeTasksPerSite.Remove(site);
            _activeSites.Remove(site);
        }
    }

    private async Task RunSingleTaskAsync(DownloadTaskItem task, int pageConcurrency, CancellationTokenSource cts)
    {
        try
        {
            var adapter = ExecuteAdapter;
            if (adapter is not null)
            {
                await adapter(task, pageConcurrency, cts.Token).ConfigureAwait(false);
                lock (_lock)
                {
                    if (task.Status == DownloadStatus.Running)
                        task.Status = DownloadStatus.Completed;
                }
            }
        }
        catch (OperationCanceledException)
        {
            lock (_lock)
            {
                if (task.Status == DownloadStatus.Running)
                    task.Status = DownloadStatus.Paused;
            }
        }
        catch (Exception)
        {
            lock (_lock)
            {
                if (task.Status == DownloadStatus.Running)
                {
                    task.Status = DownloadStatus.Failed;
                    task.ErrorMessage = "下载失败";
                }
            }
        }
        finally
        {
            Exception? failure = null;
            try
            {
                if (task.Status != DownloadStatus.Cancelling)
                    await PersistTaskAsync(task).ConfigureAwait(false);
            }
            catch (Exception error) { failure = error; }
            lock (_lock)
            {
                if (failure is null) task.Settled!.TrySetResult();
                else task.Settled!.TrySetException(failure);
                task.Settled = null;
                task.ActiveCts = null;
                ReleaseSite(task.Work.Source);
            }
            cts.Dispose();
            TasksChanged?.Invoke();
            PumpQueue();
        }
    }

    public void NotifyProgress() => TasksChanged?.Invoke();

    /// <summary>视频下载器上报整部视频的下载进度（0..1，含当前章节的分片进度）；同一作品 150ms 内至多通知界面一次。</summary>
    public void ReportVideoProgress(string movieUid, double progress)
        => ReportVideoProgress(movieUid, progress, 0, null);

    public void ReportVideoProgress(string movieUid, double progress, long bytesReceived, long? totalBytes)
    {
        if (!double.IsFinite(progress)) return;
        progress = Math.Clamp(progress, 0.0, 1.0);
        var now = Environment.TickCount64;
        var notify = false;
        lock (_lock)
        {
            _videoProgress[movieUid] = progress;
            if (bytesReceived <= 0)
            {
                _videoTransfers.Remove(movieUid);
            }
            else
            {
                if (!_videoTransfers.TryGetValue(movieUid, out var transfer) || bytesReceived < transfer.Bytes ||
                    transfer.Total != totalBytes)
                {
                    transfer = new VideoTransferSample { Bytes = bytesReceived, Total = totalBytes,
                        SampleBytes = bytesReceived, SampleAt = now, UpdatedAt = now };
                    _videoTransfers[movieUid] = transfer;
                }
                else
                {
                    if (now - transfer.SampleAt >= 500 && bytesReceived >= transfer.SampleBytes)
                    {
                        var instantaneous = (bytesReceived - transfer.SampleBytes) * 1000.0 / Math.Max(1, now - transfer.SampleAt);
                        transfer.BytesPerSecond = transfer.BytesPerSecond <= 0
                            ? instantaneous : transfer.BytesPerSecond * 0.65 + instantaneous * 0.35;
                        transfer.SampleBytes = bytesReceived;
                        transfer.SampleAt = now;
                    }
                    transfer.Bytes = bytesReceived;
                    transfer.Total = totalBytes;
                    transfer.UpdatedAt = now;
                }
            }
            if (!_videoProgressAt.TryGetValue(movieUid, out var last) || now - last >= 150)
            {
                _videoProgressAt[movieUid] = now;
                notify = true;
            }
        }
        if (notify) TasksChanged?.Invoke();
    }

    private Task PersistTaskAsync(DownloadTaskItem item, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(new
        {
            status = item.Status.ToString(),
            work = item.Work.RawJson,
            chapterId = item.ChapterId,
            chapterTitle = item.ChapterTitle,
            completed = item.CompletedUnits,
            total = item.TotalUnits,
        });

        return _db.WriteTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO download_tasks (uid, source, json, dir, created_at)
                VALUES ($u, $s, $j, $d, $c)
                ON CONFLICT(uid) DO UPDATE SET json = excluded.json, dir = excluded.dir;
                """;
            cmd.Parameters.AddWithValue("$u", item.Uid);
            cmd.Parameters.AddWithValue("$s", item.Work.Source);
            cmd.Parameters.AddWithValue("$j", payload);
            cmd.Parameters.AddWithValue("$d", item.DirectoryPath);
            cmd.Parameters.AddWithValue("$c", item.CreatedAt);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct);
    }
}
