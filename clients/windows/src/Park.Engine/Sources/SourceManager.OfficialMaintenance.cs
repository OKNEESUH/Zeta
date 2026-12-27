using System.Net;
using System.Net.Http.Headers;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Park.Core;
using Park.Core.Configuration;
using Park.Core.Models;

namespace Park.Engine.Sources;

public sealed record SiteHealthResult(string Key, string Name, string Status, int ItemCount, long ElapsedMs, string? ErrorCode = null, string? Detail = null);
public sealed record OfficialSourceUpdateSummary(int Checked, int Updated, IReadOnlyList<string> Details);

public sealed partial class SourceManager
{
    private const string OfficialSourceBase = "https://raw.githubusercontent.com/OKNEESUH/Zeta";
    private static readonly string[] OfficialSourceChannels = ["sources", "reverse-search", "metadata"];
    private static readonly HttpClient OfficialSourceHttp = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    }) { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly HttpClient PlaybackProbeHttp = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
    }) { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly Regex SourceKeyPattern = new("^[A-Za-z0-9_-]{1,100}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ReleaseVersionPattern = new("^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private sealed record OfficialSourceEntry(string Key, string Version, string MinAppVersion, string Url, string Sha256, int ApiVersion, bool ReverseSearchOnly, bool MetadataOnly);
    private sealed record OfficialSourceOverride(string Version, string Url, string Sha256);

    /// <summary>Checks one complete sample path per installed source: feed, detail, then one actual image/video resource.</summary>
    public async Task<IReadOnlyList<SiteHealthResult>> CheckAllSitesAsync(CancellationToken ct = default)
    {
        var sources = AllSources.ToArray();
        var results = new SiteHealthResult[sources.Length];
        using var semaphore = new SemaphoreSlim(3, 3);
        await Task.WhenAll(sources.Select(async (source, index) =>
        {
            if (!source.Enabled)
            {
                results[index] = new(source.Key, source.Manifest.Name, "停用", 0, 0);
                return;
            }
            if (source.Manifest.Feeds.Count == 0)
            {
                results[index] = new(source.Key, source.Manifest.Name, "不适用", 0, 0);
                return;
            }
            await semaphore.WaitAsync(ct).ConfigureAwait(false);
            var timer = Stopwatch.StartNew();
            using var sourceTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            sourceTimeout.CancelAfter(TimeSpan.FromSeconds(45));
            var sourceCt = sourceTimeout.Token;
            try
            {
                var page = await FetchFeedAsync(source.Key, ct: sourceCt).ConfigureAwait(false);
                var count = page.Items.Count + page.Sections.Sum(section => section.Items.Count);
                var sample = page.Items.Concat(page.Sections.SelectMany(section => section.Items))
                    .FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Id));
                if (sample is null)
                {
                    var status = page.HasNext ? "列表为空（仍有后续页）" : "空列表";
                    results[index] = new(source.Key, source.Manifest.Name, status, count, timer.ElapsedMilliseconds,
                        count == 0 ? "EMPTY_FEED" : "PARSE", "默认列表页没有可用于详情检查的条目");
                    return;
                }

                try
                {
                    string mediaKind;
                    string checkedTitle;
                    try
                    {
                        mediaKind = await ProbeWorkItemAsync(source, sample, sourceCt).ConfigureAwait(false);
                        checkedTitle = sample.Title;
                    }
                    catch (Exception primaryError) when (primaryError is not OperationCanceledException &&
                        (source.Manifest.Capabilities.Search || source.Manifest.Capabilities.MetadataSearch) &&
                        !string.IsNullOrWhiteSpace(sample.Title))
                    {
                        var fallback = await ProbeSearchFallbackAsync(source, sample, primaryError, sourceCt).ConfigureAwait(false);
                        mediaKind = fallback.Kind + "，标题搜索兜底";
                        checkedTitle = fallback.Title;
                    }
                    var status = mediaKind.StartsWith("仅", StringComparison.Ordinal)
                        ? mediaKind
                        : $"资源正常（{mediaKind}）";
                    results[index] = new(source.Key, source.Manifest.Name, status, count,
                        timer.ElapsedMilliseconds, Detail: $"抽样检查：{checkedTitle}");
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    results[index] = new(source.Key, source.Manifest.Name, "检查超时", count, timer.ElapsedMilliseconds,
                        "TIMEOUT", "详情或媒体资源在 45 秒内没有完成响应");
                }
                catch (SourceError error)
                {
                    var status = error.Code switch
                    {
                        "LOGIN_REQUIRED" or "CONFIRM_REQUIRED" => "需要登录/验证",
                        "HTTP" or "BLOCKED" or "RATE_LIMITED" => "资源请求受限",
                        "NOT_FOUND" => "详情或资源不存在",
                        "UNSUPPORTED" => "没有可测图片/视频",
                        _ => "详情或资源失败",
                    };
                    results[index] = new(source.Key, source.Manifest.Name, status, count, timer.ElapsedMilliseconds,
                        error.Code, error.Message);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException)
            {
                results[index] = new(source.Key, source.Manifest.Name, "检查超时", 0, timer.ElapsedMilliseconds,
                    "TIMEOUT", "列表请求在 45 秒内没有完成响应");
            }
            catch (SourceError error)
            {
                var status = error.Code switch
                {
                    "LOGIN_REQUIRED" or "CONFIRM_REQUIRED" => "需要登录/验证",
                    "HTTP" or "BLOCKED" or "RATE_LIMITED" => "资源请求受限",
                    "NOT_FOUND" => "详情或资源不存在",
                    _ => "错误",
                };
                results[index] = new(source.Key, source.Manifest.Name, status, 0, timer.ElapsedMilliseconds, error.Code, error.Message);
            }
            catch (Exception error)
            {
                results[index] = new(source.Key, source.Manifest.Name, "错误", 0, timer.ElapsedMilliseconds, error.GetType().Name, error.Message);
            }
            finally { semaphore.Release(); }
        })).ConfigureAwait(false);
        return results;
    }

    private async Task<string> ProbeWorkItemAsync(InstalledSourceRecord source, WorkItem item, CancellationToken ct)
    {
        var detail = await FetchDetailAsync(source.Key, item.Id, item, ct).ConfigureAwait(false);
        return await ProbeSampleResourceAsync(source, detail, ct).ConfigureAwait(false);
    }

    private async Task<(string Kind, string Title)> ProbeSearchFallbackAsync(
        InstalledSourceRecord source, WorkItem failedItem, Exception primaryError, CancellationToken ct)
    {
        var matches = new List<WorkItem>();
        Exception? searchFailure = null;
        foreach (var query in SearchTitleQueries(failedItem.Title))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var page = await SearchSourceAsync(source.Key, query, page: 1, ct: ct).ConfigureAwait(false);
                foreach (var item in page.Items.Concat(page.Sections.SelectMany(section => section.Items)))
                {
                    if (string.IsNullOrWhiteSpace(item.Id) || !TitleMatches(failedItem.Title, item.Title) ||
                        matches.Any(existing => string.Equals(existing.Id, item.Id, StringComparison.Ordinal))) continue;
                    matches.Add(item);
                    if (matches.Count >= 4) break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is not OperationCanceledException) { searchFailure = error; }
            if (matches.Count >= 4) break;
        }
        if (matches.Count == 0)
        {
            var primaryCode = primaryError is SourceError sourceError ? sourceError.Code : "NETWORK";
            if (searchFailure is not null)
            {
                var searchCode = searchFailure is SourceError sourceSearchError ? sourceSearchError.Code : "NETWORK";
                var searchStatus = searchFailure is SourceError statusError ? statusError.Status : null;
                throw new SourceError(searchCode,
                    $"列表样本失败（{primaryCode}）；完整标题与短关键词搜索均失败：{searchFailure.Message}", status: searchStatus);
            }
            throw new SourceError("NOT_FOUND", $"列表样本失败（{primaryCode}）；按标题“{failedItem.Title}”搜索没有匹配结果");
        }

        Exception? lastError = null;
        foreach (var match in matches)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var kind = await ProbeWorkItemAsync(source, match, ct).ConfigureAwait(false);
                return (kind, match.Title);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is not OperationCanceledException) { lastError = error; }
        }

        var finalError = lastError ?? primaryError;
        var finalCode = finalError is SourceError finalSourceError ? finalSourceError.Code : "NETWORK";
        var finalStatus = finalError is SourceError finalSource ? finalSource.Status : null;
        throw new SourceError(finalCode,
            $"按标题找到匹配内容，但详情或媒体资源仍失败：{finalError.Message}", status: finalStatus);
    }

    private static IReadOnlyList<string> SearchTitleQueries(string title)
    {
        var queries = new List<string> { title.Trim() };
        queries.AddRange(Regex.Split(title, @"[\s\p{P}\p{S}]+")
            .Where(token => token.Length >= 2 && !string.Equals(token, title.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(token => token.Length)
            .Take(2));
        if (queries.Count == 1)
        {
            var runes = title.EnumerateRunes().Select(rune => rune.ToString()).ToArray();
            if (runes.Length > 10)
            {
                queries.Add(string.Concat(runes.Take(8)));
                queries.Add(string.Concat(runes.TakeLast(8)));
            }
        }
        return queries.Where(query => !string.IsNullOrWhiteSpace(query))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
    }

    private static bool TitleMatches(string expected, string actual)
    {
        static string Normalize(string value) => string.Concat(value.Normalize(NormalizationForm.FormKC)
            .Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));

        var left = Normalize(expected);
        var right = Normalize(actual);
        if (left.Length < 2 || right.Length < 2) return false;
        return string.Equals(left, right, StringComparison.Ordinal) ||
            left.Contains(right, StringComparison.Ordinal) || right.Contains(left, StringComparison.Ordinal);
    }

    private async Task<string> ProbeSampleResourceAsync(InstalledSourceRecord source, WorkDetail detail, CancellationToken ct)
    {
        var videoId = detail.Blocks.FirstOrDefault(block =>
            block.Type.Equals("video", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(block.VideoId))?.VideoId;
        var chapters = detail.EffectiveChapters;
        var isVideo = detail.Item.MediaKind.Equals("video", StringComparison.OrdinalIgnoreCase) ||
            detail.Item.MediaKind.Equals("shortvideo", StringComparison.OrdinalIgnoreCase) ||
            detail.Item.MediaKind.Equals("recording", StringComparison.OrdinalIgnoreCase);

        if (isVideo || videoId is not null)
        {
            var episode = videoId ?? chapters.FirstOrDefault()?.Id ?? detail.SingleChapterId;
            if (string.IsNullOrWhiteSpace(episode)) throw new SourceError("UNSUPPORTED", "详情没有可测试的视频章节");
            using var playback = await OpenVideoAsync(source.Key, detail.Item.Id, episode, ct).ConfigureAwait(false);
            if (!playback.Address.IsLoopback) throw new SourceError("BLOCKED", "播放器探测地址不是本机地址");
            using var request = new HttpRequestMessage(HttpMethod.Get, playback.Address);
            request.Headers.Range = new RangeHeaderValue(0, 65_535);
            using var response = await PlaybackProbeHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new SourceError("HTTP", "视频线路返回 HTTP {status}",
                    new Dictionary<string, string> { ["status"] = ((int)response.StatusCode).ToString() }, status: (int)response.StatusCode);
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buffer = new byte[8192];
            var received = 0;
            while (received < 65_536)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, 65_536 - received)), ct).ConfigureAwait(false);
                if (read == 0) break;
                received += read;
            }
            if (received == 0)
                throw new SourceError("NETWORK", "视频线路返回空内容");
            return "视频首段可读";
        }

        // Prefer a full content page over a poster so the check exercises the same chapter resolver used by viewing and downloads.
        Exception? chapterFailure = null;
        if (chapters.Count > 0)
        {
            var chapter = chapters[0];
            try
            {
                var pages = await FetchChapterPagesAsync(source.Key, detail.Item.Id, chapter.Id, ct).ConfigureAwait(false);
                var page = pages.FirstOrDefault();
                if (page is not null)
                {
                    var resolved = await ResolvePageImageAsync(source.Key, detail.Item.Id, chapter.Id, page, ct).ConfigureAwait(false);
                    var bytes = await _images.ProbeImageBytesAsync(source.Manifest, resolved.Url, resolved.Headers, ct).ConfigureAwait(false);
                    if (bytes.Length > 0) return "图片页";
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                chapterFailure = error;
            }
        }

        var articleImage = detail.Blocks.FirstOrDefault(block =>
            block.Type.Equals("image", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(block.Url))?.Url;
        var fallbackImage = articleImage ?? detail.Thumbnails.FirstOrDefault()?.Url ?? detail.Item.Cover;
        if (string.IsNullOrWhiteSpace(fallbackImage))
        {
            if (chapterFailure is SourceError sourceError) throw sourceError;
            if (chapterFailure is not null) throw new SourceError("NETWORK", "图片内容页无法获取");
            throw new SourceError("UNSUPPORTED", "详情没有可测试的图片或视频资源");
        }
        var imageBytes = await _images.ProbeImageBytesAsync(source.Manifest, fallbackImage, ct: ct).ConfigureAwait(false);
        if (imageBytes.Length == 0) throw new SourceError("PARSE", "图片资源返回空内容");
        if (articleImage is not null) return "图片";
        if (detail.Thumbnails.Count > 0) return "仅预览图可用";
        return "仅封面图可用";
    }

    /// <summary>
    /// Pulls official immutable source packages, checks channel/index/schema/hash/API/manifest in a sandbox,
    /// and atomically activates only newer built-in sources. Withdrawn packages never remove local sources.
    /// </summary>
    public async Task<OfficialSourceUpdateSummary> CheckAndUpdateOfficialSourcesAsync(CancellationToken ct = default)
    {
        var entries = new Dictionary<string, OfficialSourceEntry>(StringComparer.Ordinal);
        var checkedCount = 0;
        foreach (var channel in OfficialSourceChannels)
        {
            var indexUrl = $"{OfficialSourceBase}/{channel}/index.json";
            var bytes = await DownloadBoundedAsync(indexUrl, 2 * 1024 * 1024, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(DecodeUtf8(bytes));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("apiVersion", out var api) || api.GetInt32() != PublicContract.ApiVersion ||
                !root.TryGetProperty("sources", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 2000)
                throw new InvalidDataException($"官方 {channel} 索引结构或 API 版本无效");

            foreach (var item in list.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();
                var entry = ParseOfficialEntry(item);
                if (entry.ApiVersion != PublicContract.ApiVersion ||
                    entry.ReverseSearchOnly != (channel == "reverse-search") || entry.MetadataOnly != (channel == "metadata"))
                    throw new InvalidDataException($"{entry.Key} 的官方频道或 API 版本不匹配");
                if (!entries.TryAdd(entry.Key, entry)) throw new InvalidDataException($"官方索引包含重复站点：{entry.Key}");
            }
        }

        checkedCount = entries.Count;
        var candidates = new List<(InstalledSourceRecord Record, OfficialSourceEntry Entry, byte[] Bytes, SourceManifest Manifest, string Hash)>();
        foreach (var pair in entries)
        {
            if (!_records.TryGetValue(pair.Key, out var current) || !current.IsBuiltIn) continue;
            var comparison = CompareReleaseVersions(pair.Value.Version, current.Manifest.Version);
            if (comparison < 0) continue;
            if (comparison == 0)
            {
                if (!string.Equals(pair.Value.Sha256, current.ScriptSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{pair.Key} 官方索引重复使用版本 {pair.Value.Version}，脚本摘要不同");
                continue;
            }

            var scriptBytes = await DownloadBoundedAsync(pair.Value.Url, 8 * 1024 * 1024, ct).ConfigureAwait(false);
            var hash = Convert.ToHexStringLower(SHA256.HashData(scriptBytes));
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Convert.FromHexString(pair.Value.Sha256)))
                throw new InvalidDataException($"{pair.Key} 的官方脚本 SHA-256 不匹配");
            var script = DecodeUtf8(scriptBytes);
            var probe = await _js.ProbeScriptAsync(script, HostWindowHandle, ct).ConfigureAwait(false);
            if (probe.Key != pair.Key || probe.Manifest.Key != pair.Key || probe.Manifest.Version != pair.Value.Version ||
                probe.Manifest.MinAppVersion != pair.Value.MinAppVersion ||
                probe.Manifest.RawManifest["apiVersion"]?.GetValue<int>() != PublicContract.ApiVersion ||
                (probe.Manifest.RawManifest["reverseSearchOnly"]?.GetValue<bool>() == true) != pair.Value.ReverseSearchOnly ||
                (probe.Manifest.RawManifest["metadataOnly"]?.GetValue<bool>() == true) != pair.Value.MetadataOnly)
                throw new InvalidDataException($"{pair.Key} 的沙箱清单与官方索引不一致");
            candidates.Add((current, pair.Value, scriptBytes, probe.Manifest, hash));
        }

        if (candidates.Count == 0)
            return new(checkedCount, 0, ["已检查官方源索引，当前没有比内置版本更新的站点。"]);

        var previousScripts = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        var metadataPath = Path.Combine(AppPaths.DataRoot, "official-source-updates.json");
        byte[]? previousMetadata = File.Exists(metadataPath) ? await File.ReadAllBytesAsync(metadataPath, ct).ConfigureAwait(false) : null;
        JsonObject metadata = await ReadOfficialSourceOverridesJsonAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var candidate in candidates)
            {
                ct.ThrowIfCancellationRequested();
                var path = Path.Combine(AppPaths.InstalledSourcesDir, candidate.Record.Key + ".js");
                previousScripts[candidate.Record.Key] = File.Exists(path) ? await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false) : null;
                await AppPaths.WriteFileAtomicAsync(path, candidate.Bytes, ct).ConfigureAwait(false);
                metadata[candidate.Record.Key] = new JsonObject
                {
                    ["version"] = candidate.Entry.Version,
                    ["url"] = candidate.Entry.Url,
                    ["sha256"] = candidate.Hash,
                };
            }
            await AppPaths.WriteTextAtomicAsync(metadataPath, metadata.ToJsonString(), ct).ConfigureAwait(false);
        }
        catch
        {
            foreach (var (key, previous) in previousScripts)
            {
                var path = Path.Combine(AppPaths.InstalledSourcesDir, key + ".js");
                try
                {
                    if (previous is null) File.Delete(path);
                    else await AppPaths.WriteFileAtomicAsync(path, previous, CancellationToken.None).ConfigureAwait(false);
                }
                catch { /* Preserve startup safety: old metadata will reject mismatched bytes and use the bundled copy. */ }
            }
            if (previousMetadata is null) { try { File.Delete(metadataPath); } catch { } }
            else { try { await AppPaths.WriteFileAtomicAsync(metadataPath, previousMetadata, CancellationToken.None).ConfigureAwait(false); } catch { } }
            throw;
        }

        foreach (var candidate in candidates)
        {
            var source = candidate.Record;
            source.ScriptPath = Path.Combine(AppPaths.InstalledSourcesDir, source.Key + ".js");
            source.ScriptSha256 = candidate.Hash;
            source.Manifest = candidate.Manifest;
            _probeManifests[source.Key] = (candidate.Hash, candidate.Manifest);
            InvalidateFeedCache(source.Key);
            foreach (var cacheKey in _videoEntryCache.Keys.Where(key => key.StartsWith(source.Key + "\u001f", StringComparison.Ordinal)))
                _videoEntryCache.TryRemove(cacheKey, out _);
            await _js.DisposeRuntimeAsync(source.Key).ConfigureAwait(false);
        }
        SourcesChanged?.Invoke();
        return new(checkedCount, candidates.Count, candidates.Select(item => $"{item.Record.Manifest.Name} → v{item.Entry.Version}").ToArray());
    }

    private static OfficialSourceEntry ParseOfficialEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("官方源条目无效");
        var key = RequiredString(item, "key", 100);
        var version = RequiredString(item, "version", 64);
        var minAppVersion = RequiredString(item, "minAppVersion", 64);
        var url = RequiredString(item, "url", 8192);
        var hash = RequiredString(item, "sha256", 64).ToLowerInvariant();
        var apiVersion = item.TryGetProperty("apiVersion", out var api) && api.TryGetInt32(out var number) ? number : 0;
        var reverse = item.TryGetProperty("reverseSearchOnly", out var reverseFlag) && reverseFlag.ValueKind == JsonValueKind.True;
        var metadata = item.TryGetProperty("metadataOnly", out var metadataFlag) && metadataFlag.ValueKind == JsonValueKind.True;
        if (!SourceKeyPattern.IsMatch(key) || !ReleaseVersionPattern.IsMatch(version) || !ReleaseVersionPattern.IsMatch(minAppVersion) ||
            !Regex.IsMatch(hash, "^[a-f0-9]{64}$", RegexOptions.CultureInvariant) || apiVersion < 1 || reverse && metadata ||
            item.TryGetProperty("rankingOnly", out var ranking) && ranking.ValueKind == JsonValueKind.True)
            throw new InvalidDataException($"官方源条目 {key} 字段无效");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "raw.githubusercontent.com" ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !Regex.IsMatch(uri.AbsolutePath, $"^/OKNEESUH/Zeta/[a-f0-9]{{40}}/assets/sources/{Regex.Escape(key)}\\.js$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new InvalidDataException($"{key} 的官方脚本地址不是固定提交的 Zeta 源文件");
        return new(key, version, minAppVersion, uri.AbsoluteUri, hash, apiVersion, reverse, metadata);
    }

    private static string RequiredString(JsonElement item, string key, int maxLength)
    {
        if (!item.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()) || value.GetString()!.Length > maxLength)
            throw new InvalidDataException($"官方源字段 {key} 无效");
        return value.GetString()!;
    }

    private static int CompareReleaseVersions(string left, string right)
    {
        if (!Version.TryParse(left, out var a) || !Version.TryParse(right, out var b)) throw new InvalidDataException("源版本号无效");
        return a.CompareTo(b);
    }

    private static async Task<byte[]> DownloadBoundedAsync(string url, int maxBytes, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Zeta-Official-Source-Checker/1.0");
        using var response = await OfficialSourceHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if ((int)response.StatusCode is >= 300 and < 400)
            throw new HttpRequestException("官方源请求出现重定向，已拒绝", null, response.StatusCode);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length > maxBytes)
            throw new InvalidDataException("官方源文件超过大小限制");
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[32 * 1024];
        while (true)
        {
            var read = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            if (output.Length + read > maxBytes) throw new InvalidDataException("官方源文件超过大小限制");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static string DecodeUtf8(byte[] bytes)
    {
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("官方源文件不是有效 UTF-8", ex); }
    }

    private static async Task<Dictionary<string, OfficialSourceOverride>> ReadOfficialSourceOverridesAsync(CancellationToken ct)
    {
        var parsed = await ReadOfficialSourceOverridesJsonAsync(ct).ConfigureAwait(false);
        var result = new Dictionary<string, OfficialSourceOverride>(StringComparer.Ordinal);
        foreach (var (key, node) in parsed)
        {
            if (!SourceKeyPattern.IsMatch(key) || node is not JsonObject row) continue;
            if (row["version"] is not JsonValue versionNode || !versionNode.TryGetValue<string>(out var version) ||
                row["url"] is not JsonValue urlNode || !urlNode.TryGetValue<string>(out var url) ||
                row["sha256"] is not JsonValue hashNode || !hashNode.TryGetValue<string>(out var hash) ||
                !ReleaseVersionPattern.IsMatch(version) ||
                !Regex.IsMatch(hash, "^[a-fA-F0-9]{64}$", RegexOptions.CultureInvariant) || !IsOfficialSourceAssetUrl(url, key)) continue;
            result[key] = new(version, url, hash.ToLowerInvariant());
        }
        return result;
    }

    private static async Task<JsonObject> ReadOfficialSourceOverridesJsonAsync(CancellationToken ct)
    {
        var path = Path.Combine(AppPaths.DataRoot, "official-source-updates.json");
        if (!File.Exists(path)) return [];
        try { return JsonNode.Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false)) as JsonObject ?? []; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return []; }
    }

    private static bool IsOfficialSourceAssetUrl(string value, string key) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "raw.githubusercontent.com" &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        Regex.IsMatch(uri.AbsolutePath, $"^/OKNEESUH/Zeta/[a-f0-9]{{40}}/assets/sources/{Regex.Escape(key)}\\.js$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool IsVersionNewer(string? candidate, string? current) =>
        candidate is not null && current is not null && CompareReleaseVersions(candidate, current) > 0;
}
