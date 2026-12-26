using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Park.Core.Models;
using Park.Library;
using Park.Native.Bindings;

namespace Park.App.Services;

/// <summary>
/// 视频下载执行器：经原生播放路由（127.0.0.1 回环）拉取内容——HLS 分片拼成单个完整文件
/// （TS 分片拼为 video_{n}.ts，fMP4 分片的 init 段加分片拼为 video_{n}.mp4），
/// 直链（mp4/mp3/m4a…）按原始媒体文件落盘。
/// 带独立音轨的 master 仍用本地 playlist 布局（与 native/park-ffi/src/offline/bundle.rs 的 local_playlist 校验一致）；
/// 单文件由 native/park-media/src/hls/local.rs 的 media_type 按文件头识别。
/// </summary>
internal static class VideoDownloadService
{
    private static readonly HttpClient Loopback = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>下载该作品所有未完成章节，逐章更新 download_tasks 记录。</summary>
    public static async Task RunAsync(DownloadCoordinator.StoredMovie movie, VideoDownloadProgress reportProgress, CancellationToken ct)
    {
        // 启动恢复时任务会在主窗口创建前开始，浏览器宿主句柄尚未就绪；等宿主窗口就绪后再调用插件。
        while (AppHost.Instance.Sources.HostWindowHandle == 0)
            await Task.Delay(100, ct).ConfigureAwait(false);
        var uid = $"{movie.Work.Source}:{movie.Work.Id}";
        var (directory, state) = await ReadTaskAsync(uid, ct).ConfigureAwait(false);
        if (directory is null || state is null) return;
        Directory.CreateDirectory(directory);
        var chapters = state["chapters"] as JsonArray ?? [];
        var completed = new HashSet<string>(StringComparer.Ordinal);
        if (state["completed"] is JsonArray done)
            foreach (var node in done)
                if (node?.GetValue<string>() is { Length: > 0 } doneId) completed.Add(doneId);
        var files = state["videoFiles"] as JsonObject ?? new JsonObject();
        state["videoFiles"] = files;
        var workTitle = movie.Work.Title;
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in files)
            if (node.Value is JsonValue value && value.TryGetValue<string>(out var existingName) && existingName.Length > 0)
                usedNames.Add(existingName);
        var selection = state["videoSelection"]?.DeepClone();
        long bytes = state["bytes"] is JsonValue bytesValue && bytesValue.TryGetValue<long>(out var parsed) ? parsed : 0;
        var total = chapters.Count;
        var chapterUnits = Math.Max(1, total);
        state["status"] = 1;
        state["error"] = null;
        state["done"] = completed.Count;
        state["total"] = total;
        await WriteTaskAsync(uid, state, ct).ConfigureAwait(false);
        reportProgress((double)completed.Count / chapterUnits, 0, null);
        void ReportChapter(double fraction, long bytesReceived = 0, long? totalBytes = null) =>
            reportProgress((completed.Count + Math.Clamp(fraction, 0.0, 1.0)) / chapterUnits, bytesReceived, totalBytes);
        try
        {
        for (var i = 0; i < chapters.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (chapters[i] is not JsonObject chapter) continue;
            var id = chapter["id"]?.GetValue<string>();
            var title = chapter["title"]?.GetValue<string>() ?? id ?? string.Empty;
            if (string.IsNullOrEmpty(id) || completed.Contains(id)) continue;
            var baseName = DownloadNaming.Compose(workTitle, title, 96);
            if (baseName.Length == 0) baseName = $"video_{i + 1}";
            using (var lines = await AppHost.Instance.Sources.DownloadLinesAsync(movie.Work,
                       new ChapterInfo(id, title), ct).ConfigureAwait(false))
            {
                var options = lines.Options();
                if (options.Length == 0) throw new SourceError("NOT_FOUND", "此影片暂无可用播放地址");
                var index = PickIndex(options, selection);
                (string Name, long Size)? downloaded;
                try
                {
                    using var request = new Request();
                    using var registration = ct.Register(request.Cancel);
                    using var session = lines.Play(index, request);
                    var start = new Uri(session.LocalUrl());
                    downloaded = await DownloadMediaAsync(start, baseName, i + 1, directory, usedNames, ReportChapter, ct)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) when (string.Equals(movie.Work.Source, "pimpbunny", StringComparison.OrdinalIgnoreCase)
                                        && !ct.IsCancellationRequested)
                {
                    downloaded = null;
                }
                if (downloaded is null && string.Equals(movie.Work.Source, "pimpbunny", StringComparison.OrdinalIgnoreCase))
                {
                    var selectedLabel = options[index].Label;
                    var selectedOrdinal = options.Take(index)
                        .Count(option => string.Equals(option.Label, selectedLabel, StringComparison.OrdinalIgnoreCase));
                    var fallbackName = UniqueName(baseName, "mp4", directory, usedNames);
                    var fallbackPath = Path.Combine(directory, fallbackName);
                    var fallbackSize = await AppHost.Instance.Sources.DownloadPimpBunnyVideoAsync(movie.Work,
                        new ChapterInfo(id, title), selectedLabel, selectedOrdinal, fallbackPath, ReportChapter, ct)
                        .ConfigureAwait(false);
                    if (fallbackSize is > 0)
                    {
                        try { File.Delete(fallbackPath + ".part"); } catch (IOException) { }
                        downloaded = (fallbackName, fallbackSize.Value);
                    }
                }
                if (downloaded is null) throw new SourceError("PARSE", "视频数据无效");
                var completedDownload = downloaded.Value;
                bytes += completedDownload.Size;
                files[id] = completedDownload.Name;
            }
            completed.Add(id);
            state["completed"] = new JsonArray(completed.Select(v => (JsonNode)v).ToArray());
            state["bytes"] = bytes;
            state["done"] = completed.Count;
            state["total"] = total;
            state["status"] = completed.Count >= total ? 3 : 1;
            state["error"] = null;
            await WriteTaskAsync(uid, state, ct).ConfigureAwait(false);
            reportProgress((double)completed.Count / chapterUnits, 0, null);
        }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            state["status"] = 4;
            state["error"] = error.Message;
            await WriteTaskAsync(uid, state, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>按任务记录里保存的选线（label/ordinal）在当前线路列表中找对应下标。</summary>
    private static int PickIndex(VideoLine[] options, JsonNode? selection)
    {
        var label = selection?["label"]?.GetValue<string>();
        var ordinal = selection?["ordinal"] is JsonValue node && node.TryGetValue<int>(out var value) ? value : 0;
        var matches = Enumerable.Range(0, options.Length).Where(i => options[i].Label == label).ToList();
        if (matches.Count == 1) return matches[0];
        if (matches.Count > 0) return matches[Math.Clamp(ordinal, 0, matches.Count - 1)];
        for (var i = 0; i < options.Length; i++)
            if (options[i].Preferred) return i;
        return 0;
    }

    /// <summary>
    /// 下载一条线路的媒体：HLS 清单（#EXTM3U）分片拼成单个文件（带独立音轨的 master 仍用本地 playlist 布局）；
    /// 直链（mp4/mp3/m4a…）按响应类型与文件头选择扩展名，流式写入。文件名取作品/章节标题主干。
    /// 返回落盘文件名与字节数；无效媒体返回 null，HTTP/网络错误保留明确错误，用户取消继续向上传播。
    /// </summary>
    private static async Task<(string Name, long Size)?> DownloadMediaAsync(Uri start, string baseName, int ordinal,
        string directory, ISet<string> used, Action<double, long, long?> onProgress, CancellationToken ct)
    {
        try
        {
            using var response = await Loopback.GetAsync(start, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw HttpFailure(response);
            using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var head = new byte[16];
            var read = 0;
            while (read < head.Length)
            {
                var got = await stream.ReadAsync(head.AsMemory(read, head.Length - read), ct).ConfigureAwait(false);
                if (got == 0) break;
                read += got;
            }
            var offset = read >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF ? 3 : 0;
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is not null &&
                (mediaType.Contains("text/html", StringComparison.OrdinalIgnoreCase) ||
                 mediaType.Contains("json", StringComparison.OrdinalIgnoreCase)))
                return null;
            if ((read - offset >= 7 && head.AsSpan(offset, 7).SequenceEqual("#EXTM3U"u8))
                || mediaType?.Contains("mpegurl", StringComparison.OrdinalIgnoreCase) == true)
            {
                return await DownloadHlsAsync(start, baseName, ordinal, directory, used,
                    fraction => onProgress(fraction, 0, null), ct).ConfigureAwait(false);
            }

            var name = UniqueName(baseName, DirectExtension(head.AsSpan(0, read), mediaType), directory, used);
            var path = Path.Combine(directory, name);
            var partial = path + ".part";
            long size = 0;
            var declaredLength = response.Content.Headers.ContentLength;
            var fileMode = FileMode.Create;
            var copyStream = stream;
            HttpResponseMessage? rangeResponse = null;
            var partialLength = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            try
            {
                if (partialLength > 0 && HasMatchingPrefix(partial, head.AsSpan(0, read)))
                {
                    if (declaredLength is > 0 && partialLength == declaredLength.Value)
                    {
                        File.Move(partial, path, overwrite: true);
                        onProgress(1.0, partialLength, declaredLength);
                        return (name, partialLength);
                    }
                    if (declaredLength is null || partialLength < declaredLength.Value)
                    {
                        using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, start);
                        rangeRequest.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(partialLength, null);
                        try
                        {
                            rangeResponse = await Loopback.SendAsync(rangeRequest, HttpCompletionOption.ResponseHeadersRead, ct)
                                .ConfigureAwait(false);
                        }
                        catch (HttpRequestException) { }
                        var contentRange = rangeResponse?.Content.Headers.ContentRange;
                        if (rangeResponse?.StatusCode == System.Net.HttpStatusCode.PartialContent &&
                            contentRange?.From == partialLength && contentRange.Length is > 0 &&
                            (declaredLength is null || contentRange.Length == declaredLength) &&
                            (contentRange.To is null || contentRange.To == contentRange.Length - 1))
                        {
                            copyStream = await rangeResponse.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                            declaredLength = contentRange.Length;
                            size = partialLength;
                            fileMode = FileMode.Append;
                        }
                        else
                        {
                            rangeResponse?.Dispose();
                            rangeResponse = null;
                            try { File.Delete(partial); } catch (IOException) { }
                        }
                    }
                }
                else if (partialLength > 0)
                {
                    try { File.Delete(partial); } catch (IOException) { }
                }

                await using (var file = new FileStream(partial, fileMode, FileAccess.Write, FileShare.None,
                                 81920, useAsync: true))
                {
                    if (fileMode == FileMode.Create)
                    {
                        await file.WriteAsync(head.AsMemory(0, read), ct).ConfigureAwait(false);
                        size = read;
                    }
                    onProgress(declaredLength is > 0 ? Math.Min(1.0, (double)size / declaredLength.Value) : 0.0,
                        size, declaredLength);
                    var buffer = new byte[81920];
                    while (true)
                    {
                        var got = await copyStream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                        if (got == 0) break;
                        await file.WriteAsync(buffer.AsMemory(0, got), ct).ConfigureAwait(false);
                        size += got;
                        onProgress(declaredLength is > 0 ? Math.Min(1.0, (double)size / declaredLength.Value) : 0.0,
                            size, declaredLength);
                    }
                    await file.FlushAsync(ct).ConfigureAwait(false);
                }
                if (declaredLength is > 0 && size != declaredLength.Value)
                    throw new IOException("The media response ended before its declared length.");
                if (size == 0)
                {
                    File.Delete(partial);
                    return null;
                }
                File.Move(partial, path, overwrite: true);
                onProgress(1.0, size, declaredLength);
                return (name, size);
            }
            finally { rangeResponse?.Dispose(); }
        }
        catch (HttpRequestException)
        {
            throw new SourceError("NETWORK", "媒体请求失败");
        }
    }

    private static bool HasMatchingPrefix(string partialPath, ReadOnlySpan<byte> currentHead)
    {
        try
        {
            using var existing = new FileStream(partialPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var prefixLength = (int)Math.Min(Math.Min(existing.Length, currentHead.Length), 16);
            if (prefixLength == 0) return false;
            Span<byte> prefix = stackalloc byte[16];
            var read = existing.Read(prefix[..prefixLength]);
            return read == prefixLength && prefix[..read].SequenceEqual(currentHead[..read]);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>按标题主干与扩展名组出唯一文件名（同目录里已有同名文件时追加「 (2)」等序号）。</summary>
    private static string UniqueName(string baseName, string extension, string directory, ISet<string> used)
    {
        var name = $"{baseName}.{extension}";
        for (var n = 2; !used.Add(name) || File.Exists(Path.Combine(directory, name)); n++)
            name = $"{baseName} ({n}).{extension}";
        return name;
    }

    /// <summary>直链媒体的落盘扩展名：优先响应 Content-Type，其次文件头魔数（与原生 media_type 的识别保持一致）。</summary>
    private static string DirectExtension(ReadOnlySpan<byte> head, string? mediaType)
    {
        switch (mediaType?.ToLowerInvariant())
        {
            case "audio/flac" or "audio/x-flac": return "flac";
            case "audio/ogg": return "ogg";
            case "audio/wav" or "audio/x-wav" or "audio/wave": return "wav";
            case "audio/aac" or "audio/aacp": return "aac";
            case "audio/mpeg" or "audio/mp3": return "mp3";
            case "audio/mp4" or "audio/m4a" or "audio/x-m4a": return "m4a";
            case "video/mp4": return "mp4";
            case "video/webm": return "webm";
            case "video/mp2t": return "ts";
        }
        if (head.Length >= 4)
        {
            if (head[0] == 0x66 && head[1] == 0x4C && head[2] == 0x61 && head[3] == 0x43) return "flac";
            if (head[0] == 0x4F && head[1] == 0x67 && head[2] == 0x67 && head[3] == 0x53) return "ogg";
            if (head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46) return "wav";
            if (head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3) return "webm";
            if (head[0] == 0x49 && head[1] == 0x44 && head[2] == 0x33) return "mp3";
        }
        if (head.Length >= 2 && head[0] == 0xFF && (head[1] & 0xF6) == 0xF0) return "aac";
        if (head.Length >= 1 && (head[0] & 0xE0) == 0xE0 && head.Length >= 2 && (head[1] & 0x06) != 0) return "mp3";
        if (head.Length >= 1 && head[0] == 0x47) return "ts";
        if (head.Length >= 12 && head[4] == 0x66 && head[5] == 0x74 && head[6] == 0x79 && head[7] == 0x70) return "mp4";
        return "mp4";
    }

    /// <summary>
    /// 拉取播放入口（master 或单轨 media playlist）并把分片拼成单个完整文件（标题名 .mp4 / .ts）；
    /// 带独立音轨的 master 保持本地 playlist 布局（URL 安全的标题名 .m3u8 + 分轨分片）。
    /// 返回落盘文件名与字节数；失败返回 null。
    /// </summary>
    private static async Task<(string Name, long Size)?> DownloadHlsAsync(Uri start, string baseName, int ordinal,
        string directory, ISet<string> used, Action<double> onProgress, CancellationToken ct)
    {
        var text = await FetchTextAsync(start, ct).ConfigureAwait(false);
        if (text is null || !text.Contains("#EXTM3U")) return null;
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Any(l => l.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal)))
        {
            var baseUri = new Uri(start, ".");
            var audio = lines.FirstOrDefault(l => l.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal) && l.Contains("URI=\""));
            var video = lines.LastOrDefault(l => !l.StartsWith('#'));
            if (video is null) return null;
            if (audio is not null)
            {
                // 音视频分轨的 master 无法直接拼接：保持本地 playlist + 分轨分片布局。
                var name = UniqueName(DownloadNaming.UrlSafe(baseName, $"video_{ordinal}"), "m3u8", directory, used);
                var audioUri = new Uri(baseUri, audio.Split("URI=\"", StringSplitOptions.None)[1].Split('"')[0]);
                var videoUri = new Uri(baseUri, video);
                var tracks = Path.Combine(directory, name + ".part.tracks");
                Directory.CreateDirectory(tracks);
                var videoPrefix = name + ".part.tracks/video.m3u8.part.hls";
                var audioPrefix = name + ".part.tracks/audio.m3u8.part.hls";
                var videoBytes = await DownloadTrackAsync(videoUri, Path.Combine(tracks, "video.m3u8"),
                    Path.Combine(directory, videoPrefix), videoPrefix, fraction => onProgress(fraction * 0.5), ct).ConfigureAwait(false);
                var audioBytes = await DownloadTrackAsync(audioUri, Path.Combine(tracks, "audio.m3u8"),
                    Path.Combine(directory, audioPrefix), audioPrefix, fraction => onProgress(0.5 + fraction * 0.5), ct).ConfigureAwait(false);
                if (videoBytes is null || audioBytes is null) return null;
                var master = new StringBuilder()
                    .AppendLine("#EXTM3U")
                    .AppendLine("#EXT-X-VERSION:7")
                    .Append("#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"audio\",NAME=\"audio\",DEFAULT=YES,AUTOSELECT=YES,URI=\"")
                    .Append(name).AppendLine(".part.tracks/audio.m3u8\"")
                    .AppendLine("#EXT-X-STREAM-INF:BANDWIDTH=1000000,AUDIO=\"audio\"")
                    .Append(name).AppendLine(".part.tracks/video.m3u8")
                    .ToString();
                await File.WriteAllTextAsync(Path.Combine(directory, name), master, ct).ConfigureAwait(false);
                onProgress(1.0);
                return (name, videoBytes.Value + audioBytes.Value + master.Length);
            }
            return await DownloadMergedTrackAsync(new Uri(baseUri, video), baseName, directory, used, onProgress, ct).ConfigureAwait(false);
        }
        return await DownloadMergedTrackAsync(start, baseName, directory, used, onProgress, ct).ConfigureAwait(false);
    }

    /// <summary>下载单轨 media playlist 的全部分片，按播放顺序拼成单个文件（fMP4 含 init 段）。</summary>
    private static async Task<(string Name, long Size)?> DownloadMergedTrackAsync(Uri playlistUri, string baseName,
        string directory, ISet<string> used, Action<double> onProgress, CancellationToken ct)
    {
        var text = await FetchTextAsync(playlistUri, ct).ConfigureAwait(false);
        if (text is null) return null;
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var segments = new List<Uri>();
        string? map = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                var at = line.IndexOf("URI=\"", StringComparison.Ordinal);
                if (at >= 0) map = line[(at + 5)..].Split('"')[0];
            }
            else if (!line.StartsWith('#'))
            {
                segments.Add(new Uri(playlistUri, line));
            }
        }
        if (segments.Count == 0) return null;
        var extension = map is null ? "ts" : "mp4";
        var name = UniqueName(baseName, extension, directory, used);
        var path = Path.Combine(directory, name);
        var partial = path + ".part";
        long total = 0;
        var completed = false;
        var units = segments.Count + (map is null ? 0 : 1);
        var finishedUnits = 0;
        try
        {
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None,
                             81920, useAsync: true))
            {
                if (map is not null)
                {
                    var init = await FetchBytesAsync(new Uri(playlistUri, map), ct).ConfigureAwait(false);
                    if (init is null || init.Length == 0) return null;
                    await file.WriteAsync(init, ct).ConfigureAwait(false);
                    total += init.Length;
                    finishedUnits++;
                    onProgress((double)finishedUnits / units);
                }
                foreach (var segment in segments)
                {
                    var data = await FetchBytesAsync(segment, ct).ConfigureAwait(false);
                    if (data is null || data.Length == 0) return null;
                    await file.WriteAsync(data, ct).ConfigureAwait(false);
                    total += data.Length;
                    finishedUnits++;
                    onProgress((double)finishedUnits / units);
                }
                await file.FlushAsync(ct).ConfigureAwait(false);
            }
            File.Move(partial, path, overwrite: true);
            completed = true;
            onProgress(1.0);
            return (name, total);
        }
        finally
        {
            if (!completed)
            {
                try { if (File.Exists(partial)) File.Delete(partial); } catch (Exception) { }
            }
        }
    }

    /// <summary>下载一条 media playlist 的全部分片并写出本地 playlist（仅用于独立音轨的 master 布局）。</summary>
    private static async Task<long?> DownloadTrackAsync(Uri playlistUri, string playlistPath, string segmentDirectory,
        string prefix, Action<double> onProgress, CancellationToken ct)
    {
        var text = await FetchTextAsync(playlistUri, ct).ConfigureAwait(false);
        if (text is null) return null;
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var segments = new List<(string Duration, Uri Uri, bool Discontinuity)>();
        string? map = null;
        string? pendingDuration = null;
        var pendingDiscontinuity = false;
        var maxDuration = 1.0;
        foreach (var line in lines)
        {
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                var at = line.IndexOf("URI=\"", StringComparison.Ordinal);
                if (at >= 0) map = line[(at + 5)..].Split('"')[0];
            }
            else if (line.StartsWith("#EXT-X-DISCONTINUITY", StringComparison.Ordinal)) pendingDiscontinuity = true;
            else if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                var duration = line[8..].Split(',')[0];
                if (double.TryParse(duration, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds > maxDuration)
                    maxDuration = seconds;
                pendingDuration = duration;
            }
            else if (!line.StartsWith('#'))
            {
                segments.Add((pendingDuration ?? "0", new Uri(playlistUri, line), pendingDiscontinuity));
                pendingDuration = null;
                pendingDiscontinuity = false;
            }
        }
        if (segments.Count == 0) return null;
        Directory.CreateDirectory(segmentDirectory);
        var extension = map is null ? "ts" : "mp4";
        if (map is not null)
        {
            var init = await FetchBytesAsync(new Uri(playlistUri, map), ct).ConfigureAwait(false);
            if (init is null) return null;
            await File.WriteAllBytesAsync(Path.Combine(segmentDirectory, "init.mp4"), init, ct).ConfigureAwait(false);
        }
        long total = map is null ? 0 : new FileInfo(Path.Combine(segmentDirectory, "init.mp4")).Length;
        var units = segments.Count + (map is null ? 0 : 1);
        var finishedUnits = 0;
        if (map is not null) onProgress((double)++finishedUnits / units);
        for (var i = 0; i < segments.Count; i++)
        {
            var data = await FetchBytesAsync(segments[i].Uri, ct).ConfigureAwait(false);
            if (data is null || data.Length == 0) return null;
            await File.WriteAllBytesAsync(Path.Combine(segmentDirectory, $"{i}.{extension}"), data, ct).ConfigureAwait(false);
            total += data.Length;
            finishedUnits++;
            onProgress((double)finishedUnits / units);
        }
        var playlist = new StringBuilder()
            .AppendLine("#EXTM3U")
            .AppendLine("#EXT-X-VERSION:7")
            .Append("#EXT-X-TARGETDURATION:").AppendLine(Math.Ceiling(maxDuration).ToString(
                System.Globalization.CultureInfo.InvariantCulture))
            .AppendLine("#EXT-X-PLAYLIST-TYPE:VOD")
            .AppendLine("#EXT-X-MEDIA-SEQUENCE:0");
        if (map is not null)
            playlist.Append("#EXT-X-MAP:URI=\"").Append(prefix).AppendLine("/init.mp4\"");
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i].Discontinuity) playlist.AppendLine("#EXT-X-DISCONTINUITY");
            playlist.Append("#EXTINF:").Append(segments[i].Duration).AppendLine(",");
            playlist.Append(prefix).Append('/').Append(i).Append('.').Append(extension).AppendLine();
        }
        playlist.AppendLine("#EXT-X-ENDLIST");
        var body = playlist.ToString();
        await File.WriteAllTextAsync(playlistPath, body, ct).ConfigureAwait(false);
        onProgress(1.0);
        return total + body.Length;
    }

    private static async Task<string?> FetchTextAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            using var response = await Loopback.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw HttpFailure(response);
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) { throw new SourceError("TIMEOUT", "媒体请求超时"); }
        catch (HttpRequestException) { throw new SourceError("NETWORK", "媒体请求失败"); }
        catch (IOException) { throw new SourceError("NETWORK", "媒体数据传输中断"); }
    }

    private static async Task<byte[]?> FetchBytesAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            using var response = await Loopback.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw HttpFailure(response);
            return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) { throw new SourceError("TIMEOUT", "媒体请求超时"); }
        catch (HttpRequestException) { throw new SourceError("NETWORK", "媒体请求失败"); }
        catch (IOException) { throw new SourceError("NETWORK", "媒体数据传输中断"); }
    }

    private static SourceError HttpFailure(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        return new SourceError("HTTP", $"媒体请求失败（HTTP {status}）", status: status);
    }

    private static async Task<(string? Directory, JsonObject? State)> ReadTaskAsync(string uid, CancellationToken ct)
    {
        return await AppHost.Instance.Database.ReadAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT dir, json FROM download_tasks WHERE uid=$uid;";
            cmd.Parameters.AddWithValue("$uid", uid);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return (null!, null);
            return (reader.GetString(0), JsonNode.Parse(reader.GetString(1)) as JsonObject);
        }, ct).ConfigureAwait(false);
    }

    private static async Task WriteTaskAsync(string uid, JsonObject state, CancellationToken ct)
    {
        var json = state.ToJsonString();
        await AppHost.Instance.Database.WriteTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE download_tasks SET json=$json WHERE uid=$uid;";
            cmd.Parameters.AddWithValue("$json", json);
            cmd.Parameters.AddWithValue("$uid", uid);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }
}
