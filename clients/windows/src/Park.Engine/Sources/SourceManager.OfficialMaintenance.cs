using System.Net;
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
    private static readonly Regex SourceKeyPattern = new("^[A-Za-z0-9_-]{1,100}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ReleaseVersionPattern = new("^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private sealed record OfficialSourceEntry(string Key, string Version, string MinAppVersion, string Url, string Sha256, int ApiVersion, bool ReverseSearchOnly, bool MetadataOnly);
    private sealed record OfficialSourceOverride(string Version, string Url, string Sha256);

    /// <summary>Checks the default first page of every installed source. It does not claim media download success.</summary>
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
            try
            {
                var page = await FetchFeedAsync(source.Key, ct: ct).ConfigureAwait(false);
                var count = page.Items.Count + page.Sections.Sum(section => section.Items.Count);
                results[index] = new(source.Key, source.Manifest.Name, count > 0 ? "正常" : page.HasNext ? "正常（本页为空，仍有后续）" : "空列表", count, timer.ElapsedMilliseconds);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (SourceError error)
            {
                var status = error.Code switch
                {
                    "LOGIN_REQUIRED" or "CONFIRM_REQUIRED" => "需要登录/验证",
                    "HTTP" or "BLOCKED" or "RATE_LIMITED" => "请求受限",
                    "NOT_FOUND" => "站点或资源不存在",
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
