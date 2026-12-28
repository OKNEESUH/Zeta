using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Park.Core;
using Park.Core.Configuration;
using Park.Core.Diagnostics;
using Park.Core.Lifecycle;
using Park.Core.Models;
using Park.Engine.Access;
using Park.Engine.Browser;
using Park.Engine.Images;
using Park.Engine.Network;
using Park.Engine.Runtime;

namespace Park.Engine.Sources;

public sealed class InstalledSourceRecord
{
    public required string Key { get; init; }
    public required string ScriptPath { get; set; }
    public required string ScriptSha256 { get; set; }
    public required SourceManifest Manifest { get; set; }
    public bool Enabled { get; set; } = true;
    public bool IsBuiltIn { get; init; }
    public string ReverseSearchCategory { get; init; } = "general";
    public long? LastLatencyMs { get; set; }

    /// <summary>是否在站点入口显示手动浏览器验证按钮。</summary>
    public bool RequiresVerification { get; set; }
}

public sealed record DetailSectionPage(IReadOnlyList<JsonObject> Items, int Page, bool HasNext, bool Reset, JsonNode? Cursor, JsonArray? Sorts);

public sealed record AlbumPage(IReadOnlyList<JsonObject> Items, int Page, string? Cursor);

/// <summary>
/// Manages bundled & user-installed source plugins, manifest SHA-256 caching (instant cold launch without executing JS),
/// per-source atomic install recovery logs (source_install_&lt;key&gt;.json), latency speed-testing (ephemeral order),
/// and strongly typed invocations (feed, search, detail, chapter, videos, textChapter, reverseSearch).
/// </summary>
public sealed partial class SourceManager
{
    // 下线来源不会从旧索引或缓存重新载入。
    private static readonly string[] RetiredSourceKeys = [
        "chub", "character_tavern", "risu_realm",
        "cool18", "book18", "canovel", "story69", "literotica", "lushstories", "storiesonline", "myfans",
    ];

    private readonly WebViewJsEngine _js;
    private readonly ParkHttpService _http;
    private readonly ImagePipeline _images;
    private readonly SourceCookieStore _cookies;

    private readonly ConcurrentDictionary<string, InstalledSourceRecord> _records = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Hash, SourceManifest Manifest)> _probeManifests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, JsonObject> _sourceSettings = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, JsonObject> _sourceStore = new(StringComparer.Ordinal);
    private static readonly TimeSpan FeedCacheTtl = TimeSpan.FromSeconds(60);
    private readonly ConcurrentDictionary<string, (WorkPage Page, DateTimeOffset At)> _feedCache = new(StringComparer.Ordinal);
    private static readonly TimeSpan VideoEntryCacheTtl = TimeSpan.FromSeconds(60);
    private readonly ConcurrentDictionary<string, ((string Manifest, string Entries) Value, DateTimeOffset At)> _videoEntryCache = new(StringComparer.Ordinal);
    private List<string>? _speedSortedKeys;
    private readonly List<string> _bundledOrder = [];
    private int _orderRevision;

    public nint HostWindowHandle { get; set; }

    public event Action? SourcesChanged;

    public SourceManager(WebViewJsEngine js, ParkHttpService http, ImagePipeline images, SourceCookieStore cookies)
    {
        _js = js;
        _http = http;
        _images = images;
        _http.SiteRequestHeaders = key => _sourceSettings.TryGetValue(key, out var settings)
            ? SiteRequests.Headers(settings) : new Dictionary<string, string>();
        _cookies = cookies;
    }

    public IReadOnlyList<InstalledSourceRecord> AllSources
    {
        get
        {
            var order = (_speedSortedKeys ?? []).Concat(AppSettings.Instance.SourceOrder).Concat(_bundledOrder)
                .Distinct(StringComparer.Ordinal).Select((key, i) => (key, i)).ToDictionary(x => x.key, x => x.i);
            return _records.Values.OrderBy(r => order.GetValueOrDefault(r.Key, int.MaxValue))
                .ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
        }
    }

    public InstalledSourceRecord? GetSource(string key) =>
        _records.TryGetValue(key, out var rec) ? rec : null;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        AppPaths.EnsureDirectories();
        await RecoverPendingInstallLogsAsync(ct).ConfigureAwait(false);
        await RemoveRetiredSourceArtifactsAsync(ct).ConfigureAwait(false);
        await LoadPersistedSourceStatesAsync(ct).ConfigureAwait(false);

        var sourcesDir = Path.Combine(AppPaths.AssetsRoot, "sources");
        var indexPath = Path.Combine(sourcesDir, "index.json");
        if (!File.Exists(indexPath)) return;

        var cachePath = Path.Combine(AppPaths.DataRoot, "source_manifests.json");
        var officialOverrides = await ReadOfficialSourceOverridesAsync(ct).ConfigureAwait(false);
        JsonObject cachedManifests = [];
        var cacheDirty = false;
        if (File.Exists(cachePath))
        {
            try { cachedManifests = JsonNode.Parse(await File.ReadAllTextAsync(cachePath, ct).ConfigureAwait(false)) as JsonObject ?? []; }
            catch { cachedManifests = []; }
        }
        foreach (var retiredKey in RetiredSourceKeys)
        {
            var prefix = retiredKey + ":";
            foreach (var staleKey in cachedManifests.Select(kv => kv.Key)
                         .Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                cachedManifests.Remove(staleKey);
                cacheDirty = true;
            }
        }

        var runtimeHash = await _js.GetRuntimeHashAsync(ct).ConfigureAwait(false);
        using var indexDoc = JsonDocument.Parse(await File.ReadAllTextAsync(indexPath, ct).ConfigureAwait(false));
        var sourcesArr = indexDoc.RootElement.TryGetProperty("sources", out var sEl) && sEl.ValueKind == JsonValueKind.Array
            ? sEl
            : default;

        if (sourcesArr.ValueKind != JsonValueKind.Array) return;

        _bundledOrder.Clear();
        foreach (var entry in sourcesArr.EnumerateArray())
        {
            var key = entry.GetProperty("key").GetString() ?? string.Empty;
            if (string.IsNullOrEmpty(key)) continue;
            var type = entry.TryGetProperty("type", out var typeEl) ? typeEl.GetString() : null;
            var category = entry.TryGetProperty("category", out var categoryEl) ? categoryEl.GetString() : null;
            if (string.Equals(type, "tavern", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "tavern", StringComparison.OrdinalIgnoreCase) ||
                RetiredSourceKeys.Contains(key, StringComparer.Ordinal))
                continue;

            var fileRel = entry.TryGetProperty("file", out var fEl) ? fEl.GetString() : $"{key}.js";
            var scriptPath = Path.Combine(sourcesDir, fileRel ?? $"{key}.js");
            if (!File.Exists(scriptPath)) continue;
            _bundledOrder.Add(key);

            var effectiveScriptPath = scriptPath;
            var scriptBytes = await File.ReadAllBytesAsync(scriptPath, ct).ConfigureAwait(false);
            var sha = Convert.ToHexStringLower(SHA256.HashData(scriptBytes));
            if (officialOverrides.TryGetValue(key, out var officialOverride) &&
                IsVersionNewer(officialOverride.Version, entry.TryGetProperty("version", out var bundledVersion) ? bundledVersion.GetString() : null))
            {
                var overridePath = Path.Combine(AppPaths.InstalledSourcesDir, key + ".js");
                try
                {
                    var overrideBytes = await File.ReadAllBytesAsync(overridePath, ct).ConfigureAwait(false);
                    var overrideHash = Convert.ToHexStringLower(SHA256.HashData(overrideBytes));
                    if (overrideHash == officialOverride.Sha256 && IsOfficialSourceAssetUrl(officialOverride.Url, key))
                    {
                        effectiveScriptPath = overridePath;
                        scriptBytes = overrideBytes;
                        sha = overrideHash;
                    }
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            var cacheKey = $"{key}:{sha}:{runtimeHash}";
            var code = Encoding.UTF8.GetString(scriptBytes);

            SourceManifest manifest;
            if (cachedManifests[cacheKey] is JsonObject hitObj)
            {
                manifest = SourceManifest.FromJson(hitObj);
            }
            else
            {
                if (effectiveScriptPath != scriptPath)
                {
                    var probe = await _js.ProbeScriptAsync(code, HostWindowHandle, ct).ConfigureAwait(false);
                    if (probe.Key != key || probe.Manifest.Key != key || probe.Manifest.Version != officialOverride!.Version ||
                        probe.Manifest.RawManifest["apiVersion"]?.GetValue<int>() != PublicContract.ApiVersion)
                    {
                        effectiveScriptPath = scriptPath;
                        scriptBytes = await File.ReadAllBytesAsync(scriptPath, ct).ConfigureAwait(false);
                        sha = Convert.ToHexStringLower(SHA256.HashData(scriptBytes));
                        code = Encoding.UTF8.GetString(scriptBytes);
                        var bundledCacheKey = $"{key}:{sha}:{runtimeHash}";
                        if (cachedManifests[bundledCacheKey] is JsonObject bundledHit)
                        {
                            manifest = SourceManifest.FromJson(bundledHit);
                            cacheKey = bundledCacheKey;
                        }
                        else
                        {
                            var synthesized = SynthesizeStaticManifestFromIndexAndScript(entry, code);
                            manifest = SourceManifest.FromJson(synthesized);
                            cachedManifests[bundledCacheKey] = synthesized;
                            cacheDirty = true;
                        }
                    }
                    else
                    {
                        manifest = probe.Manifest;
                        cachedManifests[cacheKey] = manifest.RawManifest.DeepClone();
                        cacheDirty = true;
                    }
                }
                else
                {
                    var synthesized = SynthesizeStaticManifestFromIndexAndScript(entry, code);
                    manifest = SourceManifest.FromJson(synthesized);
                    cachedManifests[cacheKey] = synthesized;
                    cacheDirty = true;
                }
            }

            _records[key] = new InstalledSourceRecord
            {
                Key = key,
                ScriptPath = effectiveScriptPath,
                ScriptSha256 = sha,
                Manifest = manifest,
                ReverseSearchCategory = entry.TryGetProperty("reverseSearchCategory", out var group) ? group.GetString() ?? "general" : "general",
                Enabled = GetSavedEnabledState(key),
                IsBuiltIn = true,
                RequiresVerification = string.Equals(key, "av123", StringComparison.Ordinal),
            };
        }

        if (cacheDirty)
        {
            await AppPaths.WriteTextAtomicAsync(cachePath, cachedManifests.ToJsonString(), ct).ConfigureAwait(false);
        }

        SourcesChanged?.Invoke();
    }

    public void SetSourceEnabled(string key, bool enabled)
    {
        if (!_records.TryGetValue(key, out var rec)) return;
        rec.Enabled = enabled;
        var change = new JsonObject { ["__enabled"] = enabled };
        UpdateSettingsCache(key, change);
        _ = SaveSourceFieldsAsync(key, change, null);
        if (!enabled) _ = _js.DisposeRuntimeAsync(key);
        SourcesChanged?.Invoke();
    }

    /// <summary>
    /// Manual single-run latency probe:
    /// Adjusts current session display order of resource sites without rewriting persistent default/manual order.
    /// </summary>
    public async Task RunLatencyTestAsync(CancellationToken ct = default)
    {
        var revision = Interlocked.Increment(ref _orderRevision);
        var candidates = _records.Values
            .Where(r => r.Enabled && !r.Manifest.Capabilities.MetadataOnly && !r.Manifest.Capabilities.RankingOnly && !r.Manifest.Capabilities.ReverseSearch)
            .ToList();

        using var sem = new SemaphoreSlim(6, 6);
        var tasks = candidates.Select(async rec =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var hash = rec.ScriptSha256;
                var manifest = await ReadPluginManifestAsync(rec, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (hash != rec.ScriptSha256 || !Uri.TryCreate(manifest.Homepage, UriKind.Absolute, out var home))
                {
                    return (rec, latency: 9999L);
                }
                var sw = Stopwatch.StartNew();
                using var probeDoc = JsonDocument.Parse(JsonSerializer.Serialize(new { url = home.AbsoluteUri, method = "HEAD", timeout = 6000 }));
                var response = await _http.SendSourceRequestAsync(rec.Key, manifest.Domains, "native", probeDoc.RootElement, ct).ConfigureAwait(false);
                sw.Stop();
                return (rec, latency: response.Status is >= 200 and < 400 ? sw.ElapsedMilliseconds : 9999L);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch
            {
                return (rec, latency: 9999L);
            }
            finally
            {
                sem.Release();
            }
        });

        var measurements = await Task.WhenAll(tasks).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (revision != Volatile.Read(ref _orderRevision)) return;
        foreach (var (rec, latency) in measurements) rec.LastLatencyMs = latency;
        _speedSortedKeys = measurements.OrderBy(m => m.latency).ThenBy(m => m.rec.Key, StringComparer.Ordinal)
            .Select(m => m.rec.Key).ToList();
        SourcesChanged?.Invoke();
    }

    public void ResetLatencyOrder()
    {
        Interlocked.Increment(ref _orderRevision);
        _speedSortedKeys = null;
        foreach (var rec in _records.Values) rec.LastLatencyMs = null;
        SourcesChanged?.Invoke();
    }

    public async Task SaveOrderAsync(IReadOnlyList<string> keys)
    {
        AppSettings.Instance.SourceOrder = keys;
        await AppSettings.Instance.FlushAsync().ConfigureAwait(false);
        ResetLatencyOrder();
    }

    public (InstalledSourceRecord Source, string WorkId)? TryResolveDirectInput(string query)
    {
        var trimmed = query.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        foreach (var rec in AllSources.Where(r => r.Enabled))
        {
            foreach (var pat in rec.Manifest.LinkPatterns)
            {
                try
                {
                    var m = Regex.Match(trimmed, pat, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));
                    if (m.Success && m.Groups.Count > 1 && !string.IsNullOrEmpty(m.Groups[1].Value))
                        return (rec, m.Groups[1].Value);
                }
                catch { /* skip invalid pattern */ }
            }

            if (!string.IsNullOrEmpty(rec.Manifest.IdPattern))
            {
                try
                {
                    var m = Regex.Match(trimmed, rec.Manifest.IdPattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));
                    if (m.Success)
                        return (rec, m.Groups.Count > 1 && !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Value);
                }
                catch { /* skip */ }
            }
        }
        return null;
    }

    public async Task<WorkPage> FetchFeedAsync(
        string sourceKey,
        string? feedKey = null,
        int page = 1,
        string? cursor = null,
        JsonObject? options = null,
        CancellationToken ct = default, ReviewSitePage? review = null)
    {
        var rec = RequireSource(sourceKey);
        var effectiveFeed = feedKey
                            ?? rec.Manifest.DefaultFeed
                            ?? rec.Manifest.Feeds.FirstOrDefault()?.Key
                            ?? "latest";

        // Cache the default first page (Discover shelves + the browse page's default view) briefly so
        // re-entering Discover or navigating back is instant, and duplicate shelves de-dupe their fetch.
        var cacheable = page == 1 && string.IsNullOrEmpty(cursor) && options is null;
        var cacheKey = sourceKey + "\u001f" + effectiveFeed;
        if (cacheable && _feedCache.TryGetValue(cacheKey, out var cached) &&
            DateTimeOffset.UtcNow - cached.At < FeedCacheTtl)
            return cached.Page;

        var req = new JsonObject { ["page"] = page };
        if (!string.IsNullOrEmpty(cursor)) req["cursor"] = cursor;
        if (options is not null) req["options"] = options.DeepClone();

        JsonNode? res = null;
        Exception? failure = null;
        IReadOnlyList<string> capturedUrls = [];
        try
        {
            res = await InvokeRawAsync(rec, "feed", [effectiveFeed, req], ct, review: review,
                requestsCaptured: urls => capturedUrls = urls);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { failure = ex; }

        var pageObj = failure is null ? ParseWorkPage(sourceKey, rec.Manifest.Type, res as JsonObject) : null;
        var emptyFirstPage = pageObj is { Items.Count: 0 } &&
            !pageObj.Sections.Any(section => section.Items.Count > 0) && !pageObj.HasNext &&
            page == 1 && string.IsNullOrEmpty(cursor);
        // Request URLs are attributed to this invocation, so each failed page can use the
        // matching browser fallback without racing another feed or detail request.
        if (emptyFirstPage || (failure is not null && ShouldCrawlAfterFeedFailure(failure)))
        {
            // 插件接口失败或首屏为空时，用真实浏览器爬取同一页面兜底（列表/子分区通用）。
            try
            {
                var crawled = await CrawlFeedAsync(rec, page, ct, capturedUrls).ConfigureAwait(false);
                if (crawled is not null)
                {
                    pageObj = crawled;
                    failure = null;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { }
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        pageObj ??= ParseWorkPage(sourceKey, rec.Manifest.Type, res as JsonObject);
        if (cacheable && (pageObj.Items.Any() || pageObj.Sections.Any(section => section.Items.Count > 0)))
            _feedCache[cacheKey] = (pageObj, DateTimeOffset.UtcNow);
        return pageObj;
    }

    /// <summary>Clear cached feed pages after an account session changes.</summary>
    public void InvalidateFeedCache(string sourceKey, string? feedKey = null)
    {
        if (!string.IsNullOrEmpty(feedKey))
        {
            _feedCache.TryRemove(sourceKey + "\u001f" + feedKey, out _);
            return;
        }

        var prefix = sourceKey + "\u001f";
        foreach (var key in _feedCache.Keys)
            if (key.StartsWith(prefix, StringComparison.Ordinal))
                _feedCache.TryRemove(key, out _);
    }

    /// <summary>哪些 feed 失败值得用浏览器再试一次：登录/配置类错误浏览器也救不了，跳过以免拖慢列表。</summary>
    private static bool ShouldCrawlAfterFeedFailure(Exception failure)
    {
        if (failure is not SourceError error) return true;
        return error.Code is not ("LOGIN_REQUIRED" or "CONFIRM_REQUIRED" or "CONFIG" or "UNSUPPORTED" or "NOT_FOUND" or "CANCELLED");
    }

    /// <summary>
    /// feed 列表的浏览器爬虫兜底：插件接口失败或返回空时，用真实浏览器打开插件本次调用请求过的页面，
    /// 从页面发出的 JSON 响应、页面内嵌 JSON 或渲染后的卡片结构里提取作品条目。
    /// </summary>
    private async Task<WorkPage?> CrawlFeedAsync(InstalledSourceRecord rec, int page, CancellationToken ct, IReadOnlyList<string> urls)
    {
        var candidates = new List<Uri>();
        for (var i = urls.Count - 1; i >= 0 && candidates.Count < 3; i--)
        {
            if (!Uri.TryCreate(urls[i], UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) continue;
            if (IsStaticAssetPath(uri.AbsolutePath)) continue;
            // A fallback GET cannot replay a source's POST body. For later pages, only
            // crawl a captured URL that itself encodes the requested page number.
            if (page > 1 && !UrlExpressesPage(uri, page)) continue;
            if (candidates.Any(existing => existing.AbsoluteUri == uri.AbsoluteUri)) continue;
            candidates.Add(uri);
        }
        if (candidates.Count == 0) return null;

        var relayAvailable = BrowserRelay.FindChrome(null) is not null;
        foreach (var candidate in candidates)
        {
            // 首选真实浏览器爬虫：运行浏览器里页面自身发出的接口响应、内嵌 JSON 与渲染后的卡片。
            if (relayAvailable)
            {
                try
                {
                    var responses = await BrowserRelay.Shared.CrawlAsync(candidate, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                    var items = ExtractCrawledItems(rec.Key, rec.Manifest, candidate, responses);
                    if (items.Count > 0)
                        return new WorkPage(items, [], page, null, null, HasCrawledNextPage(responses, page), null);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception)
                {
                    // 浏览器缺失、被启动策略限制或页面未就绪时，不让同一失败在每个候选地址上重复等待；
                    // 本次立即改用原生 HTTP 爬虫，下一次刷新仍会重新尝试真实浏览器。
                    relayAvailable = false;
                }
            }

            // 浏览器爬虫不可用或没抽到作品时，默认继续用原生 HTTP 爬虫抓同一候选页面。
            try
            {
                var options = JsonSerializer.SerializeToElement(new
                {
                    url = candidate.AbsoluteUri,
                    method = "GET",
                    responseType = "text",
                    timeout = 15_000,
                });
                var response = await _http.SendSourceRequestAsync(rec.Key, rec.Manifest.Domains, "native", options, ct).ConfigureAwait(false);
                if (response.Status is >= 200 and < 300 && !string.IsNullOrWhiteSpace(response.Body))
                {
                    var mime = response.Headers.TryGetValue("Content-Type", out var contentType) ? contentType : string.Empty;
                    var responses = new List<CrawledResponse>
                    {
                        new(response.FinalUrl, mime, response.Body),
                    };
                    var items = ExtractCrawledItems(rec.Key, rec.Manifest, candidate, responses);
                    if (items.Count > 0)
                        return new WorkPage(items, [], page, null, null, HasCrawledNextPage(responses, page), null);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { }
        }
        return null;
    }

    private static bool UrlExpressesPage(Uri uri, int requestedPage)
    {
        foreach (var key in new[] { "page", "paged", "page_no", "pageNo", "pageNum", "page_number", "pg" })
        {
            var value = System.Web.HttpUtility.ParseQueryString(uri.Query)[key];
            if (int.TryParse(value, out var page) && page == requestedPage) return true;
        }

        foreach (Match match in Regex.Matches(uri.AbsolutePath, @"/(?:page|paged|page_no|pageno|pagenum|page_number)/(\d+)(?:/|$)",
                     RegexOptions.IgnoreCase))
            if (int.TryParse(match.Groups[1].Value, out var page) && page == requestedPage) return true;
        return false;
    }

    private static bool HasCrawledNextPage(IReadOnlyList<CrawledResponse> responses, int page)
    {
        foreach (var response in responses)
        {
            var body = response.Body;
            if (string.IsNullOrWhiteSpace(body)) continue;
            if (TryJsonDeclaresNextPage(body, page)) return true;
            if (!body.Contains("<a", StringComparison.OrdinalIgnoreCase) &&
                !body.Contains("<button", StringComparison.OrdinalIgnoreCase) &&
                !body.Contains("<nav", StringComparison.OrdinalIgnoreCase)) continue;

            foreach (Match match in Regex.Matches(body,
                         @"<(?<tag>a|button)\b(?<attrs>[^>]*?)(?:>(?<inner>[\s\S]*?)</\k<tag>\s*>|\s*/?>)",
                         RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                var attrs = match.Groups["attrs"].Value;
                string Attribute(string name)
                {
                    var attribute = Regex.Match(attrs,
                        $@"(?:^|\s){Regex.Escape(name)}\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s>]+))",
                        RegexOptions.IgnoreCase);
                    return attribute.Success ? WebUtility.HtmlDecode(attribute.Groups["value"].Value).Trim() : string.Empty;
                }

                var classes = Attribute("class");
                var disabled = Regex.IsMatch(attrs, @"(?:^|\s)disabled(?:\s|=|/?>)", RegexOptions.IgnoreCase) ||
                    Attribute("aria-disabled").Equals("true", StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(classes, @"(?:^|\s)(?:disabled|is-disabled|off|inactive)(?:\s|$)", RegexOptions.IgnoreCase);
                if (disabled) continue;

                var rel = Attribute("rel");
                var label = WebUtility.HtmlDecode(Regex.Replace(match.Groups["inner"].Value, @"<[^>]*>", " "));
                label = Regex.Replace(label, @"\s+", " ").Trim();
                var accessibleLabel = Attribute("aria-label");
                if (accessibleLabel.Length == 0) accessibleLabel = Attribute("title");
                if (Regex.IsMatch(rel, @"(?:^|\s)next(?:\s|$)", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(classes, @"(?:^|[-_])next(?:$|[-_]|[-_]?(?:page|btn|button))|(?:^|[-_])page[-_]?next(?:$|[-_])",
                        RegexOptions.IgnoreCase) || IsNextPageLabel(accessibleLabel) || IsNextPageLabel(label)) return true;

                var linkedPage = 0;
                if (int.TryParse(Attribute("data-page"), out var dataPage)) linkedPage = dataPage;
                var href = Attribute("href");
                if (Uri.TryCreate(response.Url, UriKind.Absolute, out var responseUri) &&
                    Uri.TryCreate(responseUri, href, out var link) && link.Scheme == Uri.UriSchemeHttps)
                {
                    foreach (var key in new[] { "page", "paged", "page_no", "pageNo", "pageNum", "page_number", "pg" })
                    {
                        if (int.TryParse(System.Web.HttpUtility.ParseQueryString(link.Query)[key], out var queryPage))
                        {
                            linkedPage = Math.Max(linkedPage, queryPage);
                            break;
                        }
                    }
                    var pathPage = Regex.Match(link.AbsolutePath,
                        @"/(?:page|paged|page_no|pageno|pagenum|page_number)/(\d+)(?:/|$)", RegexOptions.IgnoreCase);
                    if (pathPage.Success && int.TryParse(pathPage.Groups[1].Value, out var parsedPage))
                        linkedPage = Math.Max(linkedPage, parsedPage);
                }
                if (linkedPage > page) return true;
            }
        }
        return false;
    }

    private static bool IsNextPageLabel(string value) =>
        Regex.IsMatch(value.Trim(), @"^[›»→>]*\s*(?:next(?:\s+page)?|go\s+to\s+next(?:\s+page)?|下一页|下页|下一頁|下頁)\s*[›»→>]*$",
            RegexOptions.IgnoreCase);

    private static bool TryJsonDeclaresNextPage(string body, int page)
    {
        if (body.Length > 2_097_152 || body.AsSpan().TrimStart().Length == 0 ||
            body.AsSpan().TrimStart()[0] is not ('{' or '[')) return false;
        JsonNode? root;
        try { root = JsonNode.Parse(body); } catch { return false; }
        return JsonDeclaresNextPage(root, page, 0);
    }

    private static bool JsonDeclaresNextPage(JsonNode? node, int page, int depth)
    {
        if (depth > 6 || node is not JsonObject obj) return false;
        foreach (var pair in obj)
        {
            var key = pair.Key.Replace("_", string.Empty, StringComparison.Ordinal)
                .Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
            var value = pair.Value;
            if (key is "hasnext" or "hasnextpage" or "hasmore" or "hasmorepages" or "hasnextcursor" or "hasnextpageflag")
            {
                if (value is JsonValue flag && flag.TryGetValue<bool>(out var more) && more) return true;
            }
            else if (key is "totalpages" or "pagecount" or "totalpage" or "lastpage")
            {
                if (value is JsonValue countValue && countValue.TryGetValue<int>(out var count) && count > page) return true;
            }
            else if (key is "nextpage" or "nextpagenumber")
            {
                if (value is JsonValue nextValue && nextValue.TryGetValue<int>(out var next) && next > page) return true;
            }
            else if (key is "next" or "nextcursor")
            {
                if (value is JsonValue nextFlag && nextFlag.TryGetValue<bool>(out var hasNext) && hasNext) return true;
                if (value is JsonValue nextPageValue && nextPageValue.TryGetValue<int>(out var nextPage) && nextPage > page) return true;
                if (value is JsonValue nextValue && nextValue.TryGetValue<string>(out var cursor) && !string.IsNullOrWhiteSpace(cursor)) return true;
                if (value is JsonObject) return true;
            }
            else if (key is "pagination" or "paging" or "pageinfo" or "meta" or "page")
            {
                if (JsonDeclaresNextPage(value, page, depth + 1)) return true;
            }
        }
        return false;
    }

    private static bool IsStaticAssetPath(string path)
    {
        var lower = path.ToLowerInvariant();
        return lower.EndsWith(".js") || lower.EndsWith(".css") || lower.EndsWith(".png") || lower.EndsWith(".jpg")
               || lower.EndsWith(".jpeg") || lower.EndsWith(".webp") || lower.EndsWith(".gif") || lower.EndsWith(".svg")
               || lower.EndsWith(".ico") || lower.EndsWith(".woff") || lower.EndsWith(".woff2") || lower.EndsWith(".map")
               || lower.EndsWith(".mp4") || lower.EndsWith(".m3u8") || lower.EndsWith(".ts");
    }

    private static List<WorkItem> ExtractCrawledItems(string sourceKey, SourceManifest manifest, Uri pageUri,
        IReadOnlyList<CrawledResponse> responses)
    {
        var fallbackType = manifest.Type;
        // 1) JSON 响应体（XHR 接口或 JSON 文档）。
        var jsonItems = new List<WorkItem>();
        foreach (var resp in responses)
        {
            var trimmed = resp.Body.AsSpan().TrimStart();
            if (trimmed.Length == 0) continue;
            if (trimmed[0] is not ('{' or '[') && !resp.MimeType.Contains("json", StringComparison.OrdinalIgnoreCase)) continue;
            jsonItems = TryExtractJsonItems(sourceKey, fallbackType, resp.Body);
            if (jsonItems.Count > 0) break;
        }
        // 2) 页面内嵌的 JSON 数据块。
        var embeddedItems = new List<WorkItem>();
        foreach (var resp in responses)
        {
            if (!resp.Body.Contains("<script", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (Match match in Regex.Matches(resp.Body,
                         @"<script[^>]+type\s*=\s*[""']application/(?:json|ld\+json)[""'][^>]*>(.*?)</script>",
                         RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                embeddedItems = TryExtractJsonItems(sourceKey, fallbackType, match.Groups[1].Value);
                if (embeddedItems.Count > 0) break;
            }
            if (embeddedItems.Count > 0) break;
        }
        var jsonBest = jsonItems.Count >= embeddedItems.Count ? jsonItems : embeddedItems;
        // 3) 渲染后的 DOM 卡片（同源链接 + 封面图/标题元素）。
        var domItems = new List<WorkItem>();
        foreach (var resp in responses)
        {
            if (!resp.Body.Contains("<a", StringComparison.OrdinalIgnoreCase)) continue;
            domItems = TryExtractHtmlItems(sourceKey, manifest, pageUri, resp.Body);
            if (domItems.Count > 0) break;
        }
        // DOM 卡片通常比页面里的 JSON 配置更完整（广告 JSON 往往只有两三条），数量占优时优先用 DOM。
        if (domItems.Count > 0 && domItems.Count >= jsonBest.Count) return domItems;
        return jsonBest;
    }

    private static List<WorkItem> TryExtractJsonItems(string sourceKey, string fallbackType, string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); } catch { return []; }
        JsonArray? best = null;
        var bestScore = 0;

        void Visit(JsonNode? node, int depth)
        {
            if (depth > 12 || node is null) return;
            if (node is JsonObject obj)
            {
                foreach (var pair in obj) Visit(pair.Value, depth + 1);
            }
            else if (node is JsonArray array)
            {
                var score = 0;
                foreach (var element in array)
                    if (element is JsonObject row && MapCrawledItem(row, out _)) score++;
                if (score > bestScore) { bestScore = score; best = array; }
                foreach (var element in array) Visit(element, depth + 1);
            }
        }
        Visit(root, 0);
        if (best is null || bestScore == 0) return [];
        var items = new List<WorkItem>();
        foreach (var row in best.OfType<JsonObject>())
        {
            if (!MapCrawledItem(row, out var mapped)) continue;
            items.Add(WorkItem.FromJson(sourceKey, mapped, fallbackType));
        }
        return items;
    }

    private static bool MapCrawledItem(JsonObject row, out JsonObject mapped)
    {
        mapped = null!;
        var title = FirstCrawledString(row, "title", "name", "caption", "alt", "vod_name", "video_title", "drama_name", "subject", "en_title");
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200) return false;
        var url = FirstCrawledString(row, "url", "href", "link", "path", "share_url", "play_url", "detail_url");
        var id = FirstCrawledString(row, "id", "vid", "uuid", "guid", "aid", "drama_id", "video_id", "post_id", "rid");
        if (string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(url)) id = CrawledIdFromUrl(url, null);
        if (string.IsNullOrEmpty(id)) return false;
        var cover = FirstCrawledString(row, "cover", "coverUrl", "cover_url", "pic", "picUrl", "pic_url", "poster", "thumb",
            "thumbnail", "thumb_url", "thumbUrl", "image", "img", "imgurl", "vertical_cover", "horizontal_cover", "cover_image");
        mapped = new JsonObject
        {
            ["id"] = id,
            ["title"] = title,
            ["cover"] = cover ?? string.Empty,
        };
        if (!string.IsNullOrEmpty(url)) mapped["url"] = url;
        return true;
    }

    private static string? FirstCrawledString(JsonObject row, params string[] names)
    {
        foreach (var name in names)
        {
            foreach (var pair in row)
            {
                if (!pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                switch (pair.Value)
                {
                    case JsonValue textValue when textValue.TryGetValue<string>(out var text):
                        if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
                        break;
                    case JsonValue numberValue when numberValue.TryGetValue<long>(out var number):
                        return number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    case JsonValue doubleValue when doubleValue.TryGetValue<double>(out var real):
                        return real.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            }
        }
        return null;
    }

    private static string CrawledIdFromUrl(string href, Uri? baseUri)
    {
        var value = href.Trim();
        var hash = value.IndexOf('#');
        if (hash >= 0) value = value[..hash];
        Uri? uri = null;
        if (baseUri is not null && Uri.TryCreate(baseUri, value, out var resolved)) uri = resolved;
        else Uri.TryCreate(value, UriKind.Absolute, out uri);
        var path = (uri is not null ? uri.AbsolutePath : value).Trim('/');
        if (path.Length > 0)
        {
            var ext = Path.GetExtension(path);
            if (ext.Length is > 0 and <= 6) path = path[..^ext.Length];
        }
        if (path.Length > 0) return path;
        var query = uri?.Query;
        if (!string.IsNullOrEmpty(query) && query.Length > 1)
        {
            var match = Regex.Match(query, @"(?:^|[?&])(?:id|vid|aid|tid|pid)=(\d+)", RegexOptions.IgnoreCase);
            if (match.Success) return match.Groups[1].Value;
        }
        return string.Empty;
    }

    private static List<WorkItem> TryExtractHtmlItems(string sourceKey, SourceManifest manifest, Uri pageUri, string html)
    {
        var items = new List<WorkItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(html, @"<a\b[^>]*?\bhref\s*=\s*[""']([^""']+)[""'][^>]*>(.*?)</a>",
                     RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var inner = match.Groups[2].Value;
            if (!Uri.TryCreate(pageUri, WebUtility.HtmlDecode(match.Groups[1].Value).Trim(), out var link)
                || link.Scheme != Uri.UriSchemeHttps || !link.Host.Equals(pageUri.Host, StringComparison.OrdinalIgnoreCase)) continue;
            var cover = ExtractCrawledImage(inner);
            var hasHeading = Regex.IsMatch(inner, @"<h[1-4]\b", RegexOptions.IgnoreCase);
            if (cover is null && !hasHeading) continue;
            var title = ExtractCrawledTitle(inner);
            if (string.IsNullOrWhiteSpace(title) || title.Length < 2) continue;
            var id = CrawledIdFromUrl(link.AbsoluteUri, null);
            // Keep the same article ID for feed deduplication, detail and playback.
            if (manifest.Type == "article" && manifest.LinkPatterns.Count > 0)
            {
                id = string.Empty;
                foreach (var pattern in manifest.LinkPatterns)
                {
                    try
                    {
                        var parsed = Regex.Match(link.AbsoluteUri, pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));
                        if (!parsed.Success || parsed.Groups.Count < 2 || parsed.Groups[1].Length == 0) continue;
                        id = parsed.Groups[1].Value;
                        break;
                    }
                    catch (ArgumentException) { }
                    catch (RegexMatchTimeoutException) { }
                }
            }
            if (id.Length == 0 || !seen.Add(id)) continue;
            var mapped = new JsonObject
            {
                ["id"] = id,
                ["title"] = title,
                ["cover"] = cover ?? string.Empty,
                ["url"] = link.AbsoluteUri,
            };
            items.Add(WorkItem.FromJson(sourceKey, mapped, manifest.Type));
            if (items.Count >= 60) break;
        }
        return items;
    }

    private static string? ExtractCrawledImage(string inner)
    {
        var match = Regex.Match(inner,
            @"<(?:img|div|section|span|figure)\b[^>]*?\b(?:z-image-loader-url|x-image-loader-url|x-bg-loader-url|z-bg-loader-url|data-src|data-original|data-lazy-src|data-lazy|src)\s*=\s*[""']([^""']+)[""']",
            RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var raw = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? raw : null;
    }

    private static string? ExtractCrawledTitle(string inner)
    {
        var titleMatch = Regex.Match(inner, @"<h[1-4]\b[^>]*>(.*?)</h[1-4]>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!titleMatch.Success)
            titleMatch = Regex.Match(inner, @"<[^>]+\bclass\s*=\s*[""'][^""']*\btitle\b[^""']*[""'][^>]*>(.*?)</[^>]+>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (titleMatch.Success)
        {
            var title = CleanCrawledTitle(Regex.Replace(titleMatch.Groups[1].Value, @"<[^>]+>", " "));
            if (title.Length >= 2) return title;
        }
        var alt = Regex.Match(inner, @"\b(?:alt|title)\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase);
        if (alt.Success)
        {
            var title = CleanCrawledTitle(alt.Groups[1].Value);
            if (title.Length >= 2) return title;
        }
        var text = CleanCrawledTitle(Regex.Replace(inner, @"<[^>]+>", " "));
        return text.Length >= 2 ? text : null;
    }

    private static string CleanCrawledTitle(string text) =>
        WebUtility.HtmlDecode(Regex.Replace(text ?? string.Empty, @"\s+", " ")).Trim();

    public async Task<(string Kind, string Source, string Target)> ResolveContentLinkAsync(
        string sourceKey, string address, CancellationToken token, ReviewSitePage? review)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var link) || link.Scheme is not ("http" or "https") || link.UserInfo.Length != 0)
            throw new SourceError("CONFIG", "无法打开原站");

        var sources = AllSources.Where(s => s.Enabled).OrderByDescending(s => s.Key == sourceKey);
        foreach (var record in sources)
        {
            bool Owns(Uri url) => url.Scheme == "https" && url.IsDefaultPort && url.UserInfo.Length == 0 &&
                record.Manifest.Domains.Any(domain => !string.IsNullOrWhiteSpace(domain) &&
                    (url.IdnHost.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                     url.IdnHost.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)));
            if (!Owns(link)) continue;
            if (record.Manifest.Capabilities.ResolveContentLink)
            {
                var result = await InvokeRawAsync(record, "resolveContentLink", [address], token, review: review) as JsonObject;
                if (result is null) continue;
                var type = result["type"]?.ToString();
                if (type == "work" && result["id"]?.ToString() is { Length: > 0 and <= 8192 } id)
                    return ("work", record.Key, id);
                if (Uri.TryCreate(result["url"]?.ToString(), UriKind.Absolute, out var target) && Owns(target))
                {
                    if (type == "search" && record.Manifest.Capabilities.SearchLink) return ("search", record.Key, target.AbsoluteUri);
                    if (type == "external") return ("external", record.Key, target.AbsoluteUri);
                }
            }
            else if (record.Manifest.Capabilities.Detail)
            {
                foreach (var pattern in record.Manifest.LinkPatterns)
                {
                    var match = Regex.Match(address, pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));
                    if (!match.Success) continue;
                    var id = match.Groups.Count > 1 ? match.Groups[1].Value : match.Value;
                    if (id.Length is > 0 and <= 8192) return ("work", record.Key, id);
                }
            }
        }
        return ("external", sourceKey, link.AbsoluteUri);
    }

    public async Task<WorkItem> RandomWorkAsync(string source, CancellationToken ct, ReviewSitePage review)
    {
        var record = RequireSource(source);
        if (!record.Manifest.Capabilities.Random) throw new SourceError("UNSUPPORTED", "此站点不支持此操作");
        var raw = await InvokeRawAsync(record, "random", [new JsonObject()], ct, review: review);
        string Validate(JsonNode? value)
        {
            var text = value is JsonValue v && (v.GetValueKind() is System.Text.Json.JsonValueKind.String or System.Text.Json.JsonValueKind.Number)
                ? v.ToString() : null;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 4096 || text.Any(char.IsControl))
                throw new SourceError("PARSE", "媒体数据无效");
            return text;
        }
        var id = Validate(raw);
        if (record.Manifest.Capabilities.ResolveLink)
            id = Validate(await InvokeRawAsync(record, "resolveLink", [id], ct, review: review));
        return WorkItem.FromJson(source, new JsonObject { ["id"] = id }, record.Manifest.Type);
    }

    public async Task<WorkPage> SearchLinkAsync(string source, string address, int page, string? cursor, CancellationToken ct = default, ReviewSitePage? review = null)
    {
        var record = RequireSource(source);
        var options = new JsonObject { ["page"] = page, ["cursor"] = cursor };
        var response = await InvokeRawAsync(record, "searchLink", [address, options], ct, review: review);
        return ParseWorkPage(source, record.Manifest.Type, response as JsonObject);
    }

    public async Task<WorkPage> SearchSourceAsync(
        string sourceKey,
        string keyword,
        int page = 1,
        string? cursor = null,
        JsonObject? filters = null,
        CancellationToken ct = default, ReviewSitePage? review = null, string? category = null)
    {
        var rec = RequireSource(sourceKey);
        if (rec.Manifest.Capabilities.MetadataSearch && !rec.Manifest.Capabilities.Search)
        {
            object?[] arguments = category == null ? [keyword] : [keyword, new JsonObject { ["category"] = category }];
            var rows = await InvokeRawAsync(rec, "metadataSearch", arguments, ct, review: review) as JsonArray
                       ?? throw new SourceError("PARSE", "作品资料无效");
            var items = rows.Select(row => WorkItem.FromJson(sourceKey,
                row as JsonObject ?? throw new SourceError("PARSE", "作品资料无效"), rec.Manifest.Type)).ToList();
            return new WorkPage(items, [], 1, 1, items.Count, false, null);
        }
        var req = new JsonObject
        {
            ["keyword"] = keyword,
            ["page"] = page,
        };
        if (!string.IsNullOrEmpty(cursor)) req["cursor"] = cursor;
        if (filters is not null) req["filters"] = filters.DeepClone();

        var res = await InvokeRawAsync(rec, "search", [req], ct, review: review);
        return ParseWorkPage(sourceKey, rec.Manifest.Type, res as JsonObject);
    }

    /// <summary>调用插件的动态筛选项接口（filterOptions），返回某个筛选条件下拉框的候选值。</summary>
    public async Task<IReadOnlyList<FeedChoice>> ReadFilterOptionsAsync(
        string sourceKey,
        JsonObject request,
        CancellationToken ct = default)
    {
        var rec = RequireSource(sourceKey);
        var rows = await InvokeRawAsync(rec, "filterOptions", [request], ct) as JsonArray
                   ?? throw new SourceError("PARSE", "动态筛选选项无效");
        var choices = new List<FeedChoice>(rows.Count);
        foreach (var row in rows.OfType<JsonObject>())
        {
            var label = row["label"]?.GetValue<string>() ?? string.Empty;
            if (label.Length == 0) continue;
            choices.Add(new FeedChoice(
                row["value"]?.ToString() ?? string.Empty,
                label,
                row["color"]?.GetValue<string>()));
        }
        return choices;
    }

    public async Task<JsonObject> FetchMetadataAsync(string sourceKey, string workId, CancellationToken ct, ReviewSitePage review)
    {
        var source = RequireSource(sourceKey);
        if (!source.Manifest.Capabilities.MetadataOnly && !source.Manifest.Capabilities.MetadataDetail)
            throw new SourceError("UNSUPPORTED", "站点不支持此功能");
        var result = await InvokeRawAsync(source, "metadataDetail", [workId], ct, review: review) as JsonObject;
        if (result?["id"]?.ToString() != workId || string.IsNullOrWhiteSpace(result["title"]?.ToString()))
            throw new SourceError("PARSE", "作品资料无效");
        return result;
    }

    public async Task<IReadOnlyList<SiteInteraction>> SiteInteractionsAsync(string sourceKey, string workId, JsonObject action, CancellationToken ct)
    {
        var source = RequireSource(sourceKey);
        if (!source.Manifest.Capabilities.Interaction) throw new SourceError("UNSUPPORTED", "本站未提供原站互动");
        var rows = await InvokeRawAsync(source, "interaction", [workId, action], ct) as JsonArray;
        static SourceError Invalid() => new("PARSE", "原站互动数据无效");
        if (rows is null || rows.Count is < 1 or > 3) throw Invalid();
        var results = new List<SiteInteraction>();
        foreach (var node in rows)
        {
            if (node is not JsonObject row || row["type"] is not JsonValue key || !key.TryGetValue<string>(out var type)
                || results.Any(previous => previous.Type == type) || !row.ContainsKey("value")) throw Invalid();
            bool canUnset = true;
            if (row.ContainsKey("canUnset") && (row["canUnset"] is not JsonValue flag || !flag.TryGetValue(out canUnset))) throw Invalid();
            if (type is "like" or "favorite" && row["value"] is JsonValue toggle && toggle.TryGetValue<bool>(out var enabled))
                results.Add(new(type, enabled, null, canUnset));
            else if (type == "rating" && row["value"] is null) results.Add(new(type, null, null, canUnset));
            else if (type == "rating" && row["value"] is JsonValue number && number.TryGetValue<double>(out var rating)
                && rating is >= 0.5 and <= 5 && rating * 2 == Math.Truncate(rating * 2))
                results.Add(new(type, null, rating, canUnset));
            else throw Invalid();
        }
        if (action["type"] is JsonValue changed && changed.TryGetValue<string>(out var target))
        {
            var accepted = results.FirstOrDefault(row => row.Type == target);
            if (accepted is null || !(target == "rating" ? accepted.Rating == action["value"]!.GetValue<double>()
                : accepted.Enabled == action["value"]!.GetValue<bool>())) throw Invalid();
        }
        return results;
    }

    public async Task<WorkDetail> FetchDetailAsync(string sourceKey, string workId, WorkItem? preview = null, CancellationToken ct = default, ReviewSitePage? review = null)
    {
        var rec = RequireSource(sourceKey);
        object? previewArg = preview is not null && preview.Source == sourceKey && preview.Id == workId
            ? preview.RawJson
            : null;

        var capabilities = rec.Manifest.Capabilities;
        JsonObject? res = null;
        try
        {
            res = await InvokeRawAsync(rec, "detail", [workId, previewArg], ct, loaded: manifest => capabilities = manifest.Capabilities, review: review) as JsonObject;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) when (preview is not null)
        {
            // 浏览器爬取来的条目 id 通常是 URL 路径片段（如 "drama/123"），插件 detail 可能只认其中一段：换派生 id 重试。
            foreach (var altId in CrawledIdAlternatives(preview!, workId))
            {
                try
                {
                    res = await InvokeRawAsync(rec, "detail", [altId, previewArg], ct, loaded: manifest => capabilities = manifest.Capabilities, review: review) as JsonObject;
                    if (res is not null) break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception) { }
            }
            if (res is null) throw;
        }
        if (res is null) throw new SourceError("PARSE", "详情数据无效");
        return ParseDetail(sourceKey, workId, rec.Manifest, capabilities, res);
    }

    private static IEnumerable<string> CrawledIdAlternatives(WorkItem preview, string currentId)
    {
        if (preview.RawJson["url"] is not JsonValue value || !value.TryGetValue<string>(out var href) || href.Length == 0)
            yield break;
        var yielded = new HashSet<string>(StringComparer.Ordinal) { currentId };
        var full = CrawledIdFromUrl(href, null);
        if (full.Length > 0 && yielded.Add(full)) yield return full;
        var count = 0;
        foreach (var part in full.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            if (!yielded.Add(part)) continue;
            yield return part;
            if (++count >= 2) yield break;
        }
    }

    public async Task<WorkDetail> FetchSubscriptionPostAsync(string source, string target, string id, CancellationToken ct, ReviewSitePage review)
    {
        var rec = RequireSource(source);
        string? cursor = null;
        var seen = new HashSet<string>();
        do
        {
            var batch = await InvokeRawAsync(rec, "subscription.posts", [target, new JsonObject { ["cursor"] = cursor }], ct, review: review) as JsonObject;
            if (batch?["items"] is not JsonArray items) throw new SourceError("PARSE", "帖子数据无效");
            var post = items.OfType<JsonObject>().FirstOrDefault(item => item["id"]?.ToString() == id);
            if (post is not null)
                return ReadPost(rec.Manifest, post);
            if (batch["hasNext"]?.GetValue<bool>() != true) break;
            cursor = batch["cursor"]?.ToString();
            if (string.IsNullOrEmpty(cursor) || !seen.Add(cursor)) throw new SourceError("PARSE", "帖子分页无效");
        } while (true);
        throw new SourceError("NOT_FOUND", "帖子不存在");
    }

    public static WorkDetail ReadPost(SourceManifest manifest, JsonObject entry)
    {
        var post = (JsonObject)entry.DeepClone();
        var id = post["id"]?.ToString() ?? throw new SourceError("PARSE", "帖子数据无效");
        var blocks = new JsonArray();
        if (post["text"]?.ToString() is { Length: > 0 } text)
            blocks.Add(new JsonObject { ["type"] = "text", ["text"] = text });
        if (post["media"] is JsonArray media)
            foreach (var item in media.OfType<JsonObject>()) blocks.Add(item.DeepClone());
        post["blocks"] = blocks;
        post["mediaKind"] = "article";
        if (string.IsNullOrWhiteSpace(post["title"]?.ToString())) post["title"] = post["text"]?.ToString().Split('\n')[0] ?? id;
        return ParseDetail(manifest.Key, id, manifest, manifest.Capabilities, post);
    }

    public async Task<AlbumPage> FetchAlbumAsync(string sourceKey, JsonObject scope, string? cursor, int page = 1,
        CancellationToken ct = default, ReviewSitePage? review = null)
    {
        var source = RequireSource(sourceKey);
        if (!source.Manifest.Capabilities.Album)
            throw new SourceError("UNSUPPORTED", "此站点不支持相册");
        var request = new JsonObject { ["page"] = Math.Max(1, page), ["cursor"] = cursor };
        var result = await InvokeRawAsync(source, "subscription.media", [scope, request], ct, review: review) as JsonObject
                     ?? throw new SourceError("PARSE", "相册数据无效");
        if (result["items"] is not JsonArray items)
            throw new SourceError("PARSE", "相册数据无效");
        var rows = items.OfType<JsonObject>().Select(item => (JsonObject)item.DeepClone()).ToList();
        string? next = null;
        if (result["hasNext"]?.GetValue<bool>() == true)
        {
            next = result["cursor"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(next) || next == cursor) throw new SourceError("PARSE", "帖子分页无效");
        }
        return new AlbumPage(rows, Math.Max(1, page), next);
    }

    public async Task<byte[]> FetchAlbumPreviewAsync(string sourceKey, JsonObject preview, Park.Engine.Images.ImagePipeline images,
        CancellationToken ct, bool refresh = false)
    {
        var source = RequireSource(sourceKey);
        if (!source.Enabled || !source.Manifest.Capabilities.Album) throw new SourceError("UNSUPPORTED", "此站点不支持相册");
        if (preview["size"] is not JsonValue length || !length.TryGetValue<int>(out var size) || size is < 1 or > 2 * 1024 * 1024 ||
            preview["cacheKey"]?.GetValue<string>() is not { Length: > 0 and <= 512 } name)
            throw new SourceError("PARSE", "相册数据无效");
        var script = source.ScriptSha256;
        var context = SubscriptionContext(sourceKey);
        var identity = JsonSerializer.Serialize(new object[] { "album-preview", context, name, size });
        var bytes = await images.FetchCachedAsync(sourceKey, identity, async () =>
        {
            var result = new byte[size];
            for (var offset = 0; offset < size;)
            {
                ct.ThrowIfCancellationRequested();
                var part = await InvokeRawAsync(source, "subscription.mediaChunk", [preview.DeepClone(), offset], ct, expectedScript: script);
                var count = Math.Min(size - offset, 131072);
                if (part?["base64"]?.GetValue<string>() is not string encoded || encoded.Length != (count + 2) / 3 * 4 ||
                    !Convert.TryFromBase64String(encoded, result.AsSpan(offset, count), out var written) || written != count)
                    throw new SourceError("PARSE", "相册数据无效");
                offset += written;
            }
            if (!Park.Engine.Images.ImagePipeline.IsSupportedImageMagic(result) || SubscriptionContext(sourceKey) != context)
                throw new SourceError("PARSE", "相册数据无效");
            return result;
        }, ct, refresh);
        ct.ThrowIfCancellationRequested();
        if (SubscriptionContext(sourceKey) != context) throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
        return bytes;
    }

    private static WorkDetail ParseDetail(string sourceKey, string workId, SourceManifest manifest, SourceCapabilities capabilities, JsonObject res)
    {
        res["id"] ??= workId;
        var item = WorkItem.FromJson(sourceKey, res, manifest.Type);
        var url = res["url"]?.GetValue<string>() ?? manifest.Homepage;
        var desc = res["description"]?.GetValue<string>() ?? string.Empty;
        var singleChId = res["singleChapterId"]?.GetValue<string>() ?? "_";

        var tagGroups = new List<TagGroup>();
        if (res["tags"] is JsonArray tgArr)
        {
            var flat = new List<TagEntry>();
            foreach (var entry in tgArr)
            {
                if (entry is JsonValue jv && jv.TryGetValue<string>(out var s))
                {
                    if (!string.IsNullOrWhiteSpace(s)) flat.Add(new TagEntry(s, s));
                }
                else if (entry is JsonObject flatObj && flatObj["tags"] is not JsonArray
                    && flatObj["name"] is JsonValue nm && nm.TryGetValue<string>(out var flatName)
                    && !string.IsNullOrWhiteSpace(flatName))
                {
                    var flatKeyword = flatObj["keyword"]?.GetValue<string>() ?? flatName;
                    int? flatCount = flatObj["count"] is JsonValue fcv && fcv.TryGetValue<int>(out var fci) ? fci : null;
                    flat.Add(new TagEntry(flatName, flatKeyword, flatCount, flatObj["filters"]?.DeepClone() as JsonObject));
                }
            }
            if (flat.Count > 0) tagGroups.Add(new TagGroup("", "标签", flat));
            foreach (var g in tgArr.OfType<JsonObject>().Where(o => o["tags"] is JsonArray))
            {
                var entries = new List<TagEntry>();
                if (g["tags"] is JsonArray inner)
                {
                    foreach (var t in inner.OfType<JsonObject>())
                    {
                        var tName = t["name"]?.GetValue<string>() ?? string.Empty;
                        var tKw = t["keyword"]?.GetValue<string>() ?? tName;
                        int? tCnt = t["count"] is JsonValue cv && cv.TryGetValue<int>(out var ci) ? ci : null;
                        if (!string.IsNullOrEmpty(tName)) entries.Add(new TagEntry(tName, tKw, tCnt, t["filters"]?.DeepClone() as JsonObject));
                    }
                }
                if (entries.Count > 0)
                {
                    tagGroups.Add(new TagGroup(
                        g["namespace"]?.GetValue<string>() ?? "",
                        g["label"]?.GetValue<string>() ?? "标签",
                        entries));
                }
            }
        }

        var chapters = ChapterInfo.ReadDirectory(res);

        var thumbs = ParseThumbnails(res["thumbnails"] as JsonArray);

        var related = new List<WorkItem>();
        if (res["related"] is JsonArray relArr)
        {
            foreach (var r in relArr.OfType<JsonObject>())
                related.Add(WorkItem.FromJson(sourceKey, r, manifest.Type));
        }

        var variants = new List<WorkItem>();
        if (res["variants"] is JsonArray varArr)
        {
            foreach (var v in varArr.OfType<JsonObject>())
                variants.Add(WorkItem.FromJson(sourceKey, v, manifest.Type));
        }

        var blocks = new List<ArticleBlock>();
        if (res["blocks"] is JsonArray blkArr)
        {
            foreach (var b in blkArr.OfType<JsonObject>())
            {
                var bType = b["type"]?.GetValue<string>() ?? "text";
                blocks.Add(new ArticleBlock(
                    bType,
                    b["text"]?.GetValue<string>(),
                    b["url"]?.GetValue<string>(),
                    b["id"]?.ToString(),
                    b["preview"]?.GetValue<string>()));
            }
        }

        var closed = res["commentsAvailable"] is JsonValue flag && flag.TryGetValue<bool>(out var allowed) && !allowed;
        return new WorkDetail(item, url, desc, tagGroups, chapters, singleChId, thumbs, related, variants, blocks,
            capabilities.Comments && !closed, capabilities.Related, capabilities.Thumbnails,
            res["thumbnailsTotal"] is JsonValue total && total.TryGetValue<int>(out var count) && count >= 0 ? count : null,
            capabilities.SubscriptionUpdates);
    }

    private static IReadOnlyList<PageThumbnail> ParseThumbnails(JsonArray? previews)
    {
        var pages = new List<PageThumbnail>();
        if (previews is null) return pages;
        foreach (var node in previews)
        {
            var row = node as JsonObject;
            var address = row?["url"]?.ToString() ?? (node as JsonValue)?.ToString();
            if (string.IsNullOrWhiteSpace(address)) continue;
            int? Number(string key) => row?[key] is JsonValue value && value.TryGetValue<int>(out var n) && n >= 0 ? n : null;
            pages.Add(new PageThumbnail(Number("index"), address, Number("offsetX") ?? 0, Number("offsetY") ?? 0,
                Number("width") ?? 0, Number("height") ?? 0));
        }
        return pages;
    }

    public async Task<(IReadOnlyList<PageThumbnail> Items, bool HasNext)> ReadThumbnailPageAsync(
        WorkDetail detail, int page, CancellationToken token, ReviewSitePage review)
    {
        var source = RequireSource(detail.Item.Source);
        var result = await InvokeRawAsync(source, "thumbnails", [detail.Item.Id, page], token, review: review) as JsonObject;
        if (result?["thumbnails"] is not JsonArray items) throw new SourceError("PARSE", "站点返回的数据无效");
        return (ParseThumbnails(items), (bool?)result["hasNext"] == true);
    }

    public async Task<DetailSectionPage> ReadDetailSectionAsync(WorkDetail work, bool comments, int page, JsonNode? cursor,
        CancellationToken ct, ReviewSitePage review, string sort = "default", string? parentId = null)
    {
        var source = RequireSource(work.Item.Source);
        if (!(comments ? work.HasComments : work.HasRelated)) throw new SourceError("UNSUPPORTED", "站点不支持此功能");
        var request = new JsonObject { ["page"] = page };
        if (cursor is not null) request["cursor"] = cursor.DeepClone();
        if (comments)
        {
            request["sort"] = sort;
            if (parentId is not null) request["parentId"] = parentId;
            if (!string.IsNullOrEmpty(work.Url)) request["context"] = new JsonObject { ["url"] = work.Url };
        }
        var result = await InvokeRawAsync(source, comments ? "comments" : "related", [work.Item.Id, request], ct, review: review) as JsonObject;
        if (result?["items"] is not JsonArray items) throw new SourceError("PARSE", "详情数据无效");
        var rows = items.Select(item => item is JsonObject row && !string.IsNullOrWhiteSpace(row["id"]?.ToString())
            ? row : throw new SourceError("PARSE", "详情数据无效")).ToList();
        var next = result["cursor"];
        return new DetailSectionPage(rows, (int?)result["page"] ?? page,
            (bool?)result["hasNext"] == true && (next is null || !JsonNode.DeepEquals(next, cursor)),
            (bool?)result["reset"] == true, next, result["sorts"] as JsonArray);
    }

    public async Task<IReadOnlyList<ChapterPage>> FetchChapterPagesAsync(string sourceKey, string workId, string chapterId, CancellationToken ct = default)
    {
        var rec = RequireSource(sourceKey);
        JsonObject? res = null;
        Exception? failure = null;
        try
        {
            res = await InvokeRawAsync(rec, "chapter", [workId, chapterId], ct) as JsonObject;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ex;
        }

        if (failure is not null)
        {
            // 引擎级兜底：章节接口失败时，用真实浏览器打开作品页嗅探图片资源。
            var sniffed = await SniffChapterImagesAsync(rec, workId, ct).ConfigureAwait(false);
            if (sniffed is { Count: > 0 }) return sniffed;
            throw failure;
        }
        if (res is null)
            throw new SourceError("PARSE", "章节数据无效");

        var pages = new List<ChapterPage>();
        if (res["pages"] is JsonArray arr)
        {
            var index = 0;
            foreach (var p in arr.OfType<JsonObject>())
            {
                Dictionary<string, string>? headers = null;
                if (p["headers"] is JsonObject hObj)
                {
                    headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kv in hObj) if (kv.Value is not null) headers[kv.Key] = kv.Value.ToString();
                }

                var fallbacks = new List<string>();
                if (p["fallbacks"] is JsonArray fbArr)
                {
                    foreach (var f in fbArr)
                        if (f is JsonValue fv && fv.TryGetValue<string>(out var fs) && !string.IsNullOrEmpty(fs))
                            fallbacks.Add(fs);
                }

                PageTransform? transform = null;
                if (p["transform"] is JsonObject trObj)
                {
                    var tType = trObj["type"]?.GetValue<string>() ?? string.Empty;
                    var segs = trObj["segments"] is JsonValue sv && sv.TryGetValue<int>(out var si) ? si : 1;
                    if (!string.IsNullOrEmpty(tType) && segs > 1)
                        transform = new PageTransform(tType, segs);
                }

                pages.Add(new ChapterPage(
                    index++,
                    p["url"]?.GetValue<string>(),
                    p["token"]?.ToString(),
                    headers,
                    fallbacks,
                    p["width"] is JsonValue wv && wv.TryGetValue<int>(out var wi) ? wi : null,
                    p["height"] is JsonValue hv && hv.TryGetValue<int>(out var hi) ? hi : null,
                    transform));
            }
        }
        if (pages.Count == 0)
        {
            // 引擎级兜底：章节接口没有返回图片时，同样尝试浏览器嗅探。
            var sniffed = await SniffChapterImagesAsync(rec, workId, ct).ConfigureAwait(false);
            if (sniffed is { Count: > 0 }) return sniffed;
        }
        return pages;
    }

    /// <summary>
    /// 将章节页解析为可下载的图片地址。直接 URL 的页原样返回；
    /// 仅返回 <c>token</c> 的延迟解析页（如 e-hentai）调用插件 <c>resolveImage</c>，失败时递增 retry 换服务器重试。
    /// </summary>
    public async Task<(string Url, IReadOnlyDictionary<string, string> Headers)> ResolvePageImageAsync(
        string sourceKey, string workId, string chapterId, ChapterPage page, CancellationToken ct, int firstRetry = 0)
    {
        if (!string.IsNullOrWhiteSpace(page.Url))
            return (page.Url, page.Headers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(page.Token))
            throw new SourceError("PARSE", "图片地址无效");

        var rec = RequireSource(sourceKey);
        Exception? failure = null;
        var retryFrom = Math.Max(0, firstRetry);
        for (var retry = retryFrom; retry < retryFrom + 3; retry++)
        {
            try
            {
                var request = new JsonObject
                {
                    ["id"] = workId,
                    ["chapterId"] = chapterId,
                    ["index"] = page.Index,
                    ["token"] = page.Token,
                    ["retry"] = retry,
                };
                var res = await InvokeRawAsync(rec, "resolveImage", [request], ct) as JsonObject
                          ?? throw new SourceError("PARSE", "图片解析失败");
                var url = res["url"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(url))
                    throw new SourceError("PARSE", "图片解析失败");

                var headers = page.Headers is { Count: > 0 } h
                    ? new Dictionary<string, string>(h, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (res["headers"] is JsonObject hObj)
                {
                    foreach (var kv in hObj)
                        if (kv.Value is not null)
                            headers[kv.Key] = kv.Value.ToString();
                }

                return (url, headers);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failure = ex;
            }
        }

        throw failure ?? new SourceError("PARSE", "图片解析失败");
    }

    public async Task<TextChapterData> FetchNovelChapterAsync(string sourceKey, string workId, string chapterId, CancellationToken ct = default)
    {
        var rec = RequireSource(sourceKey);
        var res = await InvokeRawAsync(rec, "textChapter", [workId, chapterId], ct) as JsonObject
                  ?? throw new SourceError("PARSE", "小说正文无效");

        var title = res["title"]?.GetValue<string>() ?? string.Empty;
        if (res["paragraphs"] is not JsonArray lines)
            throw new SourceError("PARSE", "小说正文格式无效");

        var paragraphs = new List<string>(lines.Count);
        foreach (var line in lines)
        {
            if (line is not JsonValue value || !value.TryGetValue<string>(out var raw))
                throw new SourceError("PARSE", "小说正文格式无效");
            var paragraph = raw.Trim();
            if (paragraph.Length > 0) paragraphs.Add(paragraph);
        }
        if (paragraphs.Count == 0) throw new SourceError("PARSE", "小说正文为空或受限");
        return new TextChapterData(title, paragraphs);
    }

    /// <summary>
    /// 读取目录型音声源（<c>voiceRoot.type == "directory"</c>）某一层目录的内容。
    /// 条目沿用 <see cref="WorkPage"/>：目录项 <c>voiceNodeType == "directory"</c>，
    /// 文件项可直接用 <see cref="VideoEntriesAsync"/> 交给播放器或下载。
    /// </summary>
    public async Task<WorkPage> VoiceDirectoryAsync(
        string sourceKey, string workId, string directory, int page, CancellationToken ct = default)
    {
        var rec = RequireSource(sourceKey);
        var raw = await InvokeRawAsync(rec, "voiceDirectory",
                [workId, directory, new JsonObject { ["page"] = Math.Max(1, page) }], ct) as JsonObject
                  ?? throw new SourceError("PARSE", "音声目录数据无效");
        // 各异声源返回的目录条目字段不统一：目录型源常用 {id, name, type, subtitleIds}，
        // 而模型层读取 title / voiceNodeType。这里补齐，避免行标题为空或目录项被当成普通文件。
        if (raw["items"] is JsonArray items)
        {
            foreach (var entry in items.OfType<JsonObject>())
            {
                var title = entry["title"] is JsonValue titleValue && titleValue.TryGetValue<string>(out var tv) ? tv : null;
                if (string.IsNullOrEmpty(title)
                    && entry["name"] is JsonValue nameValue && nameValue.TryGetValue<string>(out var name) && name.Length > 0)
                    entry["title"] = name;
                if (entry["voiceNodeType"] is null
                    && entry["type"] is JsonValue typeValue && typeValue.TryGetValue<string>(out var kind) && kind.Length > 0)
                    entry["voiceNodeType"] = kind;
            }
        }
        return ParseWorkPage(sourceKey, "voice", raw);
    }

    private async Task<(string Manifest, string Entries)> VideoEntriesAsync(string source, string work, string episode, CancellationToken ct)
    {
        // Short-lived cache so re-opening the same episode (e.g. returning from a player error or
        // flipping between episodes) does not re-run the plugin's videos() JS + native line fetch.
        var cacheKey = source + "\u001f" + work + "\u001f" + episode;
        if (_videoEntryCache.TryGetValue(cacheKey, out var cached) && DateTimeOffset.UtcNow - cached.At < VideoEntryCacheTtl)
            return cached.Value;

        SourceManifest? manifest = null;
        var rec = RequireSource(source);
        JsonArray? lines = null;
        Exception? failure = null;
        try
        {
            lines = await InvokeRawAsync(rec, "videos", [work, episode], ct, loaded => manifest = loaded) as JsonArray;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ex;
        }
        manifest ??= rec.Manifest;
        if (lines is null || lines.Count == 0)
        {
            // 引擎级兜底：插件 videos() 失败或没有返回线路（接口改版、被拦、空结果）时，
            // 用真实浏览器打开作品页嗅探媒体请求，对所有视频类分区生效，不依赖插件实现。
            lines = await SniffVideoLinesAsync(rec, work, ct).ConfigureAwait(false);
            if (lines is null || lines.Count == 0)
            {
                if (failure is not null) throw failure;
                throw new SourceError("PARSE", "未返回可用视频线路");
            }
        }
        return StoreVideoEntries(cacheKey, manifest, lines);
    }

    private (string Manifest, string Entries) StoreVideoEntries(string cacheKey, SourceManifest manifest, JsonArray lines)
    {
        // 原生播放链路要求清单里声明 domains；站点未声明时补上框架已推导的域名。
        var raw = (JsonObject)manifest.RawManifest.DeepClone();
        // 播放 origin、referrerDomains 以及线路 headers 里的 Referer/Origin 主机都必须落在 domains 内，
        // 否则原生 from_plugin 会直接 Unavailable（黑料网等用动态镜像 origin 的源就会整条视频失败）。
        var domainSet = new List<string>();
        if (raw["domains"] is JsonArray domains)
            foreach (var d in domains)
                if (d is JsonValue dv && dv.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                    domainSet.Add(s);
        foreach (var d in manifest.Domains)
            if (!string.IsNullOrWhiteSpace(d)) domainSet.Add(d);
        void AddHost(Uri? uri)
        {
            if (uri is not null && !string.IsNullOrEmpty(uri.Host)) domainSet.Add(uri.Host);
        }
        if (raw["media"] is JsonObject media)
        {
            if (media["origin"] is JsonValue ov && ov.TryGetValue<string>(out var originText) && Uri.TryCreate(originText, UriKind.Absolute, out var originUri))
                AddHost(originUri);
            if (media["referrerDomains"] is JsonArray referrers)
                foreach (var d in referrers)
                    if (d is JsonValue dv && dv.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                        domainSet.Add(s);
        }
        foreach (var line in lines.OfType<JsonObject>())
        {
            if (line["headers"] is JsonObject headers)
                foreach (var header in headers)
                {
                    if (!header.Key.Equals("Referer", StringComparison.OrdinalIgnoreCase)
                        && !header.Key.Equals("Origin", StringComparison.OrdinalIgnoreCase)) continue;
                    if (header.Value is JsonValue hv && hv.TryGetValue<string>(out var headerText) && Uri.TryCreate(headerText, UriKind.Absolute, out var headerUri))
                        AddHost(headerUri);
                }
        }
        var uniqueDomains = domainSet
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(d => d.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (uniqueDomains.Length > 0)
            raw["domains"] = new JsonArray(uniqueDomains.Select(d => (JsonNode)JsonValue.Create(d)).ToArray());
        var value = (raw.ToJsonString(), lines.ToJsonString());
        _videoEntryCache[cacheKey] = (value, DateTimeOffset.UtcNow);
        return value;
    }

    /// <summary>
    /// 引擎级浏览器兜底：用真实浏览器打开作品的详情页，监听网络响应，提取 HLS 清单与直链视频作为播放线路。
    /// 详情页地址来自插件 detail().url；失败时返回 null，由调用方回退到原始错误。
    /// </summary>
    private async Task<JsonArray?> SniffVideoLinesAsync(InstalledSourceRecord rec, string work, CancellationToken ct)
    {
        if (BrowserRelay.FindChrome(null) is null)
        {
            RecordVideoRelay(rec, "missing", 0, "BrowserUnavailable");
            return null;
        }
        var pageUrl = await TryGetDetailUrlAsync(rec, work, ct).ConfigureAwait(false);
        if (pageUrl is null || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri))
        {
            RecordVideoRelay(rec, "missing", 0, "DetailUrlUnavailable");
            return null;
        }

        IReadOnlyList<SniffedResource> resources;
        try
        {
            resources = await BrowserRelay.Shared.SniffAsync(pageUri, IsVideoResource, TimeSpan.FromSeconds(9), ct, probeManifests: true).ConfigureAwait(false);
            RecordVideoRelay(rec, resources.Count > 0 ? "ready" : "missing", resources.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            RecordVideoRelay(rec, "failure", 0, ex.GetType().Name);
            return null;
        }
        // The browser can satisfy an age gate before it exposes media. Import its same-origin
        // cookies into the source partition before returning, even when the page delays its media
        // request until the user presses the play control.
        try
        {
            var cookies = await BrowserRelay.Shared.HarvestCookiesAsync(pageUri, ct).ConfigureAwait(false);
            if (cookies.Count > 0) await _cookies.ImportCookiesAsync(rec.Key, pageUri, cookies).ConfigureAwait(false);
            RecordVideoRelay(rec, cookies.Count > 0 ? "success" : "missing", cookies.Count, stage: "credentials");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordVideoRelay(rec, "failure", 0, ex.GetType().Name, "credentials"); }

        if (resources.Count == 0) return null;

        var origin = pageUri.GetLeftPart(UriPartial.Authority);
        var lines = new JsonArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in resources)
        {
            if (!seen.Add(item.Url)) continue;
            var hls = IsHlsResource(item.Url, item.MimeType);
            var direct = item.MimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) || IsDirectVideoUrl(item.Url);
            if (!hls && !direct) continue;
            lines.Add(new JsonObject
            {
                ["quality"] = 0,
                ["label"] = hls ? "浏览器嗅探 HLS" : "浏览器嗅探视频",
                ["url"] = item.Url,
                ["headers"] = new JsonObject { ["Referer"] = pageUrl, ["Origin"] = origin },
                ["preferred"] = lines.Count == 0,
                ["format"] = hls ? "hls" : "mp4",
            });
            if (lines.Count >= 12) break;
        }
        return lines.Count > 0 ? lines : null;
    }

    private static void RecordVideoRelay(InstalledSourceRecord source, string outcome, int items,
        string? type = null, string stage = "page")
    {
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["event"] = "browser",
            ["host"] = source.Manifest.Homepage is { } homepage && Uri.TryCreate(homepage, UriKind.Absolute, out var uri)
                ? uri.IdnHost : source.Key,
            ["stage"] = stage,
            ["outcome"] = outcome,
            ["items"] = Math.Max(0, items),
        };
        if (type is not null) fields["type"] = type;
        AppLog.Instance.Record(fields);
    }

    /// <summary>
    /// 引擎级浏览器兜底：用真实浏览器打开作品详情页，嗅探图片资源（章节接口没有返回图片时使用）。
    /// </summary>
    private async Task<IReadOnlyList<ChapterPage>?> SniffChapterImagesAsync(InstalledSourceRecord rec, string work, CancellationToken ct)
    {
        if (BrowserRelay.FindChrome(null) is null) return null;
        var pageUrl = await TryGetDetailUrlAsync(rec, work, ct).ConfigureAwait(false);
        if (pageUrl is null || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri)) return null;

        IReadOnlyList<SniffedResource> resources;
        try
        {
            resources = await BrowserRelay.Shared.SniffAsync(pageUri, IsImageResource, TimeSpan.FromSeconds(8), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return null; }

        var pages = new List<ChapterPage>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Referer"] = pageUrl };
        foreach (var item in resources)
        {
            if (!seen.Add(item.Url)) continue;
            pages.Add(new ChapterPage(pages.Count, item.Url, null, headers, [], null, null, null));
            if (pages.Count >= 500) break;
        }
        return pages.Count > 0 ? pages : null;
    }

    private async Task<string?> TryGetDetailUrlAsync(InstalledSourceRecord rec, string work, CancellationToken ct)
    {
        try
        {
            var detail = await FetchDetailAsync(rec.Key, work, null, ct).ConfigureAwait(false);
            if (Uri.TryCreate(detail.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                return uri.AbsoluteUri;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
        return null;
    }

    private static bool IsVideoResource(SniffedResource item)
    {
        if (item.Status is < 200 or >= 300) return false;
        return IsHlsResource(item.Url, item.MimeType)
               || item.MimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
               || IsDirectVideoUrl(item.Url);
    }

    private static bool IsHlsResource(string url, string mime) =>
        url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase)
        || mime.Contains("mpegurl", StringComparison.OrdinalIgnoreCase);

    private static bool IsDirectVideoUrl(string url)
    {
        var path = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : url;
        return path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".flv", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".mov", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".m4v", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsImageResource(SniffedResource item)
    {
        if (item.Status is < 200 or >= 300) return false;
        if (item.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return true;
        var path = Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : item.Url;
        return path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith(".avif", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<Park.Native.VideoPlayback> OpenVideoAsync(string source, string work, string episode, CancellationToken ct)
    {
        var result = await VideoEntriesAsync(source, work, episode, ct).ConfigureAwait(false);
        try
        {
            return await Park.Native.VideoPlayback.OpenAsync(source, result.Manifest, result.Entries,
                AppPaths.CacheDir, AppSettings.Instance.Proxy, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !ct.IsCancellationRequested)
        {
            AppLog.Instance.Error(ex, site: source, action: "playback_open");
            // 先让浏览器处理页面门禁并回灌 Cookie，再用插件原线路重试。
            // 播放器可能要等用户点击才请求媒体，所以嗅探不到媒体地址不代表没有取得门禁 Cookie。
            var rec = RequireSource(source);
            var sniffed = await SniffVideoLinesAsync(rec, work, ct).ConfigureAwait(false);
            try
            {
                return await Park.Native.VideoPlayback.OpenAsync(source, result.Manifest, result.Entries,
                    AppPaths.CacheDir, AppSettings.Instance.Proxy, ct).ConfigureAwait(false);
            }
            catch (Exception retryError) when (!ct.IsCancellationRequested)
            {
                AppLog.Instance.Error(retryError, site: source, action: "playback_retry");
                if (sniffed is null || sniffed.Count == 0) throw;
            }
            var retry = StoreVideoEntries(source + "\u001f" + work + "\u001f" + episode, rec.Manifest, sniffed);
            return await Park.Native.VideoPlayback.OpenAsync(source, retry.Manifest, retry.Entries,
                AppPaths.CacheDir, AppSettings.Instance.Proxy, ct).ConfigureAwait(false);
        }
    }

    public async Task<Park.Native.Bindings.VideoLines> DownloadLinesAsync(WorkItem work, ChapterInfo episode, CancellationToken ct)
    {
        var result = await VideoEntriesAsync(work.Source, work.Id, episode.Id, ct).ConfigureAwait(false);
        async Task<Park.Native.Bindings.VideoLines> OpenLinesAsync((string Manifest, string Entries) entries)
        {
            return await Task.Run(() =>
            {
                using var request = new Park.Native.Bindings.Request();
                using var registration = ct.Register(request.Cancel);
                ct.ThrowIfCancellationRequested();
                return Park.Native.Bindings.ParkFfiMethods.HostEpisodeLines(new(work.Source, work.Id, episode.Id),
                    entries.Manifest, entries.Entries, AppPaths.CacheDir, AppSettings.Instance.Proxy, Park.Native.WindowsTrust.Roots(), request);
            }, ct).ConfigureAwait(false);
        }

        try
        {
            return await OpenLinesAsync(result).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !ct.IsCancellationRequested)
        {
            // 插件线路在原生下载线路初始化时失效时，用实际浏览器请求中的线路再试一次。
            var rec = RequireSource(work.Source);
            var sniffed = await SniffVideoLinesAsync(rec, work.Id, ct).ConfigureAwait(false);
            if (sniffed is null || sniffed.Count == 0) throw;
            var retry = StoreVideoEntries(work.Source + "\u001f" + work.Id + "\u001f" + episode.Id, rec.Manifest, sniffed);
            return await OpenLinesAsync(retry).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// PimpBunny can reject a native media request even though its own player can read the
    /// same MP4. Retry the selected quality through a same-origin browser media request.
    /// </summary>
    public async Task<long?> DownloadPimpBunnyVideoAsync(WorkItem work, ChapterInfo episode,
        string label, int ordinal, string filePath, Action<double, long, long?> onProgress, CancellationToken ct)
    {
        if (!string.Equals(work.Source, "pimpbunny", StringComparison.OrdinalIgnoreCase)) return null;

        var result = await VideoEntriesAsync(work.Source, work.Id, episode.Id, ct).ConfigureAwait(false);
        if (JsonNode.Parse(result.Entries) is not JsonArray entries) return null;
        var matches = entries.OfType<JsonObject>()
            .Where(line => string.Equals(line["label"]?.GetValue<string>(), label, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (ordinal < 0 || ordinal >= matches.Length) return null;
        var selected = matches[ordinal];
        if (!Uri.TryCreate(selected["url"]?.GetValue<string>(), UriKind.Absolute, out var mediaUri) ||
            mediaUri.Scheme != Uri.UriSchemeHttps || !string.Equals(mediaUri.Host, "pimpbunny.com", StringComparison.OrdinalIgnoreCase))
            return null;

        var refererText = selected["headers"] is JsonObject headers
            ? headers.FirstOrDefault(pair => string.Equals(pair.Key, "Referer", StringComparison.OrdinalIgnoreCase)).Value?.GetValue<string>()
            : null;
        if (!Uri.TryCreate(refererText, UriKind.Absolute, out var pageUri) ||
            pageUri.Scheme != Uri.UriSchemeHttps || !string.Equals(pageUri.Host, mediaUri.Host, StringComparison.OrdinalIgnoreCase))
        {
            var currentPage = await TryGetDetailUrlAsync(RequireSource(work.Source), work.Id, ct).ConfigureAwait(false);
            if (!Uri.TryCreate(currentPage, UriKind.Absolute, out pageUri) ||
                pageUri.Scheme != Uri.UriSchemeHttps || !string.Equals(pageUri.Host, mediaUri.Host, StringComparison.OrdinalIgnoreCase))
                return null;
        }

        return await BrowserRelay.Shared.DownloadMediaToFileAsync(pageUri, mediaUri, label, filePath, onProgress, ct)
            .ConfigureAwait(false);
    }

    public async Task<Park.Native.Bindings.ReverseCandidates> ReverseImageAsync(string key, byte[] png, CancellationToken ct)
    {
        var rec = RequireSource(key);
        if (!rec.Enabled || !rec.Manifest.Capabilities.ReverseSearch)
            throw new SourceError("UNSUPPORTED", "本站不支持反搜");
        if (png.Length > 1_800_000 || !png.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            throw new SourceError("CONFIG", "图片无法处理");
        var result = await InvokeRawAsync(rec, "reverseSearch", [new { mimeType = "image/png", base64 = Convert.ToBase64String(png) }], ct);
        ct.ThrowIfCancellationRequested();
        if (result is JsonObject obj && obj.ContainsKey("browser"))
            throw new SourceError("BROWSER_REQUIRED", "此反搜服务需要在应用内打开浏览器");
        return Park.Native.Bindings.ReverseCandidates.Parse(result?.ToJsonString() ?? "null");
    }

    public async Task<JsonArray> AllReverseMatchesAsync(string key, Park.Native.Bindings.ReverseCandidates candidates, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (candidates.ContinuationJson() is not string continuation)
            return JsonNode.Parse(candidates.CachedRows())!.AsArray();
        var rec = RequireSource(key);
        if (!rec.Enabled) throw new SourceError("UNSUPPORTED", "本站不支持反搜");
        var result = await InvokeRawAsync(rec, "reverseSearchMore", [JsonNode.Parse(continuation)], ct);
        ct.ThrowIfCancellationRequested();
        using var all = Park.Native.Bindings.ReverseCandidates.Parse(result?.ToJsonString() ?? "null");
        return JsonNode.Parse(all.CachedRows())!.AsArray();
    }

    public Task HandleRuntimePersistAsync(string sourceKey, JsonObject storeData, bool flush)
    {
        var store = (JsonObject)storeData.DeepClone();
        _sourceStore[sourceKey] = store;
        return SaveSourceFieldsAsync(sourceKey, null, store);
    }

    public async Task<SourceManifest> ReadPluginManifestAsync(InstalledSourceRecord source, CancellationToken ct)
    {
        var hash = source.ScriptSha256;
        if (_probeManifests.TryGetValue(source.Key, out var cached) && cached.Hash == hash) return cached.Manifest;
        var script = await File.ReadAllTextAsync(source.ScriptPath, ct).ConfigureAwait(false);
        var probe = await _js.ProbeScriptAsync(script, HostWindowHandle, ct).ConfigureAwait(false);
        if (probe.Key != source.Key || hash != source.ScriptSha256)
            throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
        source.Manifest = probe.Manifest;
        _probeManifests[source.Key] = (hash, probe.Manifest);
        return probe.Manifest;
    }

    public JsonObject PluginSettings(string key) =>
        _sourceSettings.TryGetValue(key, out var settings) ? (JsonObject)settings.DeepClone() : new JsonObject();

    public async Task<JsonObject> AccountStatusAsync(InstalledSourceRecord source, string hash, CancellationToken ct)
    {
        if (!ReferenceEquals(GetSource(source.Key),source) || !source.Enabled)
            throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
        var result = await InvokeRawAsync(source, "account.status", [], ct, expectedScript: hash);
        if (result is not JsonObject status || status["loggedIn"] is not JsonValue flag || !flag.TryGetValue<bool>(out _))
            throw new SourceError("PARSE", "账号状态无效");
        return status;
    }

    public async Task<JsonObject> ChangeAccountAsync(InstalledSourceRecord source, string hash, JsonObject? fields, CancellationToken ct)
    {
        var manifest = await ReadPluginManifestAsync(source, ct);
        if (!ReferenceEquals(GetSource(source.Key),source) || !source.Enabled || source.ScriptSha256 != hash)
            throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
        if (manifest.RawManifest["account"] is not JsonObject account)
            throw new SourceError("UNSUPPORTED", "本站不支持此操作");
        if (fields is not null)
        {
            var allowed = (account["fields"] as JsonArray)?.OfType<JsonObject>().Select(f => f["key"]?.ToString()).ToHashSet();
            if (allowed is null || fields.Count == 0 || fields.Any(f => !allowed.Contains(f.Key)))
                throw new SourceError("CONFIG", "账号状态无效");
        }
        await InvokeRawAsync(source, fields is null ? "account.logout" : "account.login",
            fields is null ? [] : [fields], ct, expectedScript: hash);
        await WaitForWritesAsync();
        InvalidateFeedCache(source.Key);
        return await AccountStatusAsync(source, hash, ct);
    }

    public Task ImportSiteCookiesAsync(string sourceKey, Uri uri, IReadOnlyDictionary<string, string> values, CancellationToken ct = default)
    {
        if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return Task.CompletedTask;
        return _cookies.ImportCookiesAsync(sourceKey, uri, values);
    }

    /// <summary>
    /// 交互验证：拉起可见浏览器让用户通过 Cloudflare 挑战/年龄确认，成功后把浏览器 Cookie 回灌到源分区。
    /// 返回 true 表示验证通过（Cookie 已导入）；false 表示未通过（浏览器不可用、WAF、超时或取消）。
    /// </summary>
    public async Task<bool> VerifySiteAsync(InstalledSourceRecord source, CancellationToken ct)
    {
        if (GetSource(source.Key) is null)
            throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
        var manifest = await ReadPluginManifestAsync(source, ct).ConfigureAwait(false);
        var network = manifest.RawManifest["network"] as JsonObject;
        var target = ResolveVerifyTarget(manifest, network)
            ?? throw new SourceError("CONFIG", "站点配置无效");
        var rule = AccessChallengeEngine.ParseConfirmation(network);
        RelayGate? gate = rule is null
            ? null
            : new RelayGate(rule.Selector, rule.ClickSelector, rule.ReadySelector, rule.RequiredCookies);
        var cookies = await BrowserRelay.VerifyInteractiveAsync(target, gate, TimeSpan.FromMinutes(5), ct,
            AppSettings.Instance.BrowserIncognito).ConfigureAwait(false);
        if (cookies is null) return false;
        await ImportSiteCookiesAsync(source.Key, target, cookies, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>验证目标：优先 network.origin，其次主页，最后 domains 首位；必须是 https 且属于该源域名。</summary>
    private static Uri? ResolveVerifyTarget(SourceManifest manifest, JsonObject? network)
    {
        var candidates = new List<string?> { network?["origin"]?.GetValue<string>(), manifest.Homepage };
        candidates.AddRange(manifest.Domains.Select(domain => "https://" + domain + "/"));
        foreach (var candidate in candidates)
        {
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
                uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                PublicAddressValidator.HostInDomains(uri.Host, manifest.Domains))
                return uri;
        }
        return null;
    }

    /// <summary>网页登录结束：导入 Cookie/本地存储并调用插件 account.login，随后返回账号状态。</summary>
    public async Task<JsonObject> CompleteWebLoginAsync(InstalledSourceRecord source, string hash,
        IReadOnlyDictionary<string, string> cookies, JsonObject? localStorage, CancellationToken ct)
    {
        var manifest = await ReadPluginManifestAsync(source, ct);
        if (!ReferenceEquals(GetSource(source.Key), source) || !source.Enabled || source.ScriptSha256 != hash)
            throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
        if (manifest.RawManifest["account"] is not JsonObject account ||
            account["loginUrl"]?.GetValue<string>() is not { Length: > 0 })
            throw new SourceError("UNSUPPORTED", "本站不支持网页登录");
        var cookieUrl = account["cookieUrl"]?.GetValue<string>() is { Length: > 0 } raw ? raw : account["loginUrl"]!.GetValue<string>();
        var cookieUri = Uri.TryCreate(cookieUrl, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
            uri.IsDefaultPort && uri.UserInfo.Length == 0 && PublicAddressValidator.HostInDomains(uri.Host, manifest.Domains)
            ? uri
            : throw new SourceError("CONFIG", "站点配置无效");
        var valid = new Dictionary<string, string>();
        foreach (var (name, value) in cookies)
            if (!string.IsNullOrEmpty(name) && value.Length > 0) valid[name] = value;
        await _cookies.ImportCookiesAsync(source.Key, cookieUri, valid);
        var payload = localStorage is null ? new JsonObject() : (JsonObject)localStorage.DeepClone();
        // 浏览器登录拿到的是 Cookie 键值对，插件的 account.login 同时支持按名称读取及旧版整段 Cookie 字段。
        foreach (var (name, value) in valid) payload[name] = value;
        var header = _cookies.BuildCookieHeader(source.Key, cookieUri);
        if (header.Length > 0 &&
            account["fields"] is JsonArray fields && fields.OfType<JsonObject>().Any(f => f["key"]?.ToString() == "cookie"))
            payload["cookie"] = header;
        await InvokeRawAsync(source, "account.login", [payload], ct, expectedScript: hash);
        await WaitForWritesAsync();
        InvalidateFeedCache(source.Key);
        return await AccountStatusAsync(source, hash, ct);
    }

    public async Task SavePluginSettingsAsync(InstalledSourceRecord source, string hash, JsonObject changes)
    {
        if (hash != source.ScriptSha256 || !_probeManifests.TryGetValue(source.Key, out var probe) ||
            probe.Hash != hash || changes.Any(p => p.Key.StartsWith("__", StringComparison.Ordinal) ||
                p.Key == "managedAccount" && probe.Manifest.RawManifest["account"]?["managedAccount"]?.GetValue<bool>() == true ||
                !probe.Manifest.Settings.Any(option => option.Key == p.Key)))
            throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
        var settings = PluginSettings(source.Key);
        foreach (var (key, value) in changes) settings[key] = value?.DeepClone();
        SiteRequests.Headers(settings);
        if (changes["siteCookieImport"] is JsonValue raw && raw.GetValue<string>() is { Length: > 0 } cookie)
        {
            var origins = new[] { probe.Manifest.Homepage, probe.Manifest.RawManifest["media"]?["origin"]?.GetValue<string>() };
            var homepage = origins.Select(raw => Uri.TryCreate(raw, UriKind.Absolute, out var uri) ? uri : null)
                .FirstOrDefault(uri => uri?.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                    PublicAddressValidator.HostInDomains(uri.Host, probe.Manifest.Domains))
                ?? throw new SourceError("CONFIG", "站点设置无效");
            var values = SiteRequests.Cookies(cookie);
            await _cookies.ImportCookiesAsync(source.Key, homepage, values);
        }
        var saved = (JsonObject)changes.DeepClone();
        saved.Remove("siteCookieImport");
        if (saved.Count > 0) await SaveSourceFieldsAsync(source.Key, saved, null, updateCache: true);
    }

    private void UpdateSettingsCache(string key, JsonObject changes)
    {
        _sourceSettings.AddOrUpdate(key, _ => (JsonObject)changes.DeepClone(), (_, old) =>
        {
            var next = (JsonObject)old.DeepClone();
            foreach (var (name, value) in changes) next[name] = value?.DeepClone();
            return next;
        });
    }

    private readonly SerialExecutor stateWrites = new();
    public Task WaitForWritesAsync() => stateWrites.Settled;

    public string BackupRegistry()
    {
        var registry=new JsonObject();
        var order=0;
        foreach(var source in AllSources)
            registry[source.Key]=new JsonObject {
                ["key"]=source.Key,["enabled"]=source.Enabled,["order"]=order++,["origin"]=source.IsBuiltIn?"official":"file",
                ["domains"]=JsonSerializer.SerializeToNode(source.Manifest.Domains)
            };
        return registry.ToJsonString();
    }

    public async Task ReloadStateAsync()
    {
        foreach(var key in _records.Keys) await _js.DisposeRuntimeAsync(key);
        _sourceSettings.Clear();
        _sourceStore.Clear();
        await LoadPersistedSourceStatesAsync(CancellationToken.None);
        foreach(var record in _records.Values) record.Enabled=GetSavedEnabledState(record.Key);
        SourcesChanged?.Invoke();
    }

    private InstalledSourceRecord RequireSource(string key) =>
        _records.TryGetValue(key, out var rec) ? rec : throw new SourceError("CONFIG", "站点未安装");

    public async Task<string> NormalizeSubscriptionAsync(string key, string dimension, string input, CancellationToken ct)
    {
        var source = RequireSource(key);
        if (!source.Enabled) throw new SourceError("CONFIG", "站点未启用");
        var normalized = await InvokeRawAsync(source, "updateSubscriptions.normalize", [dimension, input], ct) as JsonObject;
        return normalized?["id"]?.GetValue<string>() is { Length: > 0 } id ? id : throw new SourceError("PARSE", "订阅目标无效");
    }

    public string SubscriptionContext(string key)
    {
        var source = RequireSource(key);
        if (!source.Enabled) return "";
        var cookieNames = source.Manifest.RawManifest["account"]?["requiredCookies"] as JsonArray;
        var required = cookieNames?.Select(name => name?.ToString()).ToHashSet(StringComparer.Ordinal);
        var cookies = _cookies.GetCookies(key, new Uri(source.Manifest.Homepage))
            .Where(kv => required?.Contains(kv.Key) == true).OrderBy(kv => kv.Key, StringComparer.Ordinal);
        _sourceSettings.TryGetValue(key, out var settings);
        _sourceStore.TryGetValue(key, out var data);
        var account = (data ?? new JsonObject()).Where(kv => new[] {"account", "user", "credential", "session"}
            .Any(prefix => kv.Key.Contains(prefix, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new {key=kv.Key, identity=AccountIdentity(kv.Value)});
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new {source.ScriptSha256, settings = settings ?? new JsonObject(), cookies, account, AppSettings.Instance.Proxy});
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static JsonNode? AccountIdentity(JsonNode? value)
    {
        if (value is JsonArray items) return new JsonArray(items.Select(AccountIdentity).ToArray());
        if (value is not JsonObject fields) return value?.DeepClone();
        var identity = new JsonObject();
        foreach (var (key, item) in fields.OrderBy(field => field.Key, StringComparer.Ordinal))
        {
            if (key.Replace("_","").ToLowerInvariant() is "token" or "accesstoken" or "refreshtoken" or
                "expires" or "expiresat" or "expiry" or "retryat" or "failures" or "ratelimited" or "name" or "updatedat")
                continue;
            identity[key] = AccountIdentity(item);
        }
        return identity;
    }

    public async Task<string> SubscriptionPageAsync(string key, string dimension, string target, string? cursor, CancellationToken ct)
    {
        try
        {
            var result = await InvokeRawAsync(RequireSource(key), "updateSubscriptions.check",
                [new { dimension, target }, new { cursor }], ct);
            return JsonSerializer.Serialize(new {ok = true, value = result});
        }
        catch (SourceError error) { return JsonSerializer.Serialize(new {ok = false, error = new { code = error.Code }}); }
    }

    private async Task<JsonNode?> InvokeRawAsync(InstalledSourceRecord rec, string method, object?[] args, CancellationToken ct, Action<SourceManifest>? loaded = null, ReviewSitePage? review = null, string? expectedScript = null, Action<IReadOnlyList<string>>? requestsCaptured = null)
    {
        if (HostWindowHandle == 0)
            throw new SourceError("CONFIG", "浏览器宿主窗口尚未就绪");

        string code;
        if (expectedScript is null) code = await File.ReadAllTextAsync(rec.ScriptPath, Encoding.UTF8, ct);
        else
        {
            var bytes = await File.ReadAllBytesAsync(rec.ScriptPath, ct);
            if (!rec.Enabled || rec.ScriptSha256 != expectedScript || Convert.ToHexStringLower(SHA256.HashData(bytes)) != expectedScript)
                throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
            code = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        }
        var pluginOptions = PluginSettings(rec.Key);
        pluginOptions.Remove("siteRequestHeaders");
        pluginOptions.Remove("siteUserAgent");
        var state = new JsonObject
        {
            ["settings"] = pluginOptions,
            ["data"] = _sourceStore.TryGetValue(rec.Key, out var st) ? st.DeepClone() : new JsonObject(),
        };

        try
        {
            return await _js.InvokeAsync(rec.Key, code, state, method, args, HostWindowHandle, ct, manifest =>
            {
                rec.Manifest = manifest;
                loaded?.Invoke(manifest);
            }, review, expectedScript is not null, requestsCaptured);
        }
        catch (Exception ex)
        {
            AppLog.Instance.Error(ex, site: rec.Key, action: method);
            throw;
        }
    }

    private static WorkPage ParseWorkPage(string sourceKey, string fallbackType, JsonObject? obj)
    {
        if (obj is null) return new WorkPage([], [], 1, null, null, false, null);

        var items = new List<WorkItem>();
        if (obj["items"] is JsonArray arr)
        {
            foreach (var el in arr.OfType<JsonObject>())
                items.Add(WorkItem.FromJson(sourceKey, el, fallbackType));
        }

        var sections = new List<WorkSection>();
        if (obj["sections"] is JsonArray secArr)
        {
            foreach (var sec in secArr.OfType<JsonObject>())
            {
                var secItems = new List<WorkItem>();
                if (sec["items"] is JsonArray sItems)
                {
                    foreach (var si in sItems.OfType<JsonObject>())
                        secItems.Add(WorkItem.FromJson(sourceKey, si, fallbackType));
                }
                sections.Add(new WorkSection(sec["title"]?.GetValue<string>() ?? string.Empty, secItems));
            }
        }

        var page = obj["page"] is JsonValue pv && pv.TryGetValue<int>(out var pi) ? pi : 1;
        int? totalPages = obj["totalPages"] is JsonValue tpv && tpv.TryGetValue<int>(out var tpi) ? tpi : null;
        int? total = obj["total"] is JsonValue tv && tv.TryGetValue<int>(out var ti) ? ti : null;
        var cursor = obj["cursor"]?.ToString();
        // Some source APIs provide a next cursor or total page count but omit
        // hasNext. Preserve an explicit boolean when present, and only infer
        // continuation from the other pagination fields when it is absent.
        bool hasNext;
        if (obj["hasNext"] is JsonValue hasNextValue && hasNextValue.TryGetValue<bool>(out var declaredHasNext))
            hasNext = declaredHasNext;
        else
            hasNext = (totalPages is int knownTotalPages && page < knownTotalPages) ||
                      !string.IsNullOrWhiteSpace(cursor);
        return new WorkPage(items, sections, page, totalPages, total, hasNext, cursor);
    }

    private static JsonObject SynthesizeStaticManifestFromIndexAndScript(JsonElement indexEntry, string script)
    {
        string ExtractProp(string prop, string fallback = "")
        {
            var m = Regex.Match(script, $@"\b{prop}\s*:\s*['""]([^'""]+)['""]");
            return m.Success ? m.Groups[1].Value : fallback;
        }

        bool HasMethod(string method) =>
            Regex.IsMatch(script, $@"\b(?:async\s+)?{method}\s*\(") ||
            Regex.IsMatch(script, $@"\b{method}\s*:\s*(?:async\s+)?function");

        var key = indexEntry.GetProperty("key").GetString() ?? string.Empty;
        var name = indexEntry.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? key : key;
        var version = indexEntry.TryGetProperty("version", out var vEl) ? vEl.GetString() ?? "0.0.1" : "0.0.1";
        var minApp = indexEntry.TryGetProperty("minAppVersion", out var mEl) ? mEl.GetString() ?? "0.9.0" : "0.9.0";
        var desc = indexEntry.TryGetProperty("description", out var dEl) ? dEl.GetString() ?? string.Empty : string.Empty;

        var type = indexEntry.TryGetProperty("type", out var tEl) ? tEl.GetString()! : ExtractProp("type", "comic");
        var category = indexEntry.TryGetProperty("category", out var cEl) ? cEl.GetString()! : ExtractProp("category", "doujin");
        var color = ExtractProp("color", "#C96442");
        var homepage = ExtractProp("homepage", string.Empty);
        var defaultFeed = ExtractProp("defaultFeed", string.Empty);

        var caps = new JsonObject
        {
            ["feed"] = HasMethod("feed"),
            ["search"] = HasMethod("search"),
            ["detail"] = HasMethod("detail"),
            ["chapter"] = HasMethod("chapter"),
            ["videos"] = HasMethod("videos"),
            ["webVideo"] = HasMethod("webVideo"),
            ["textChapter"] = HasMethod("textChapter"),
            ["reverseSearch"] = HasMethod("reverseSearch"),
            ["metadataSearch"] = HasMethod("metadataSearch"),
            ["metadataDetail"] = HasMethod("metadataDetail"),
            ["rankings"] = HasMethod("ranking") || script.Contains("rankings:", StringComparison.Ordinal),
            ["onlineGame"] = HasMethod("onlineGame"),
            ["gameResources"] = HasMethod("gameResources"),
            ["resolveGameResource"] = HasMethod("resolveGameResource"),
            ["comments"] = HasMethod("comments"),
            ["subscription"] = script.Contains("subscription:", StringComparison.Ordinal),
        };

        var obj = new JsonObject
        {
            ["key"] = key,
            ["name"] = name,
            ["version"] = version,
            ["minAppVersion"] = minApp,
            ["description"] = desc,
            ["type"] = type,
            ["category"] = category,
            ["color"] = color,
            ["homepage"] = homepage,
            ["defaultFeed"] = string.IsNullOrEmpty(defaultFeed) ? null : defaultFeed,
            ["metadataOnly"] = script.Contains("metadataOnly: true", StringComparison.Ordinal),
            ["rankingOnly"] = script.Contains("rankingOnly: true", StringComparison.Ordinal),
            ["capabilities"] = caps,
        };

        // 合成清单缺少图片相关字段会导致封面在「未先 invoke 源」的路径（如启动恢复、跨源推荐）下
        // 拿不到 imageHeaders / imageDecrypt / imageNetwork，进而封面解密失败或走不了浏览器旁路。
        // 这里按脚本字面量做尽力提取，补齐封面加载所需字段。
        foreach (var (fieldName, fieldValue) in ExtractImageManifestFields(script))
            obj[fieldName] = fieldValue;

        if (indexEntry.TryGetProperty("i18n", out var i18nEl) && i18nEl.ValueKind == JsonValueKind.Object)
        {
            obj["i18n"] = JsonNode.Parse(i18nEl.GetRawText());
        }

        return obj;
    }

    /// <summary>
    /// 从源脚本字面量尽力提取封面加载所需的图片字段（imageHeaders / imageDecrypt / imageNetwork）。
    /// 仅处理简单字面量（键值均为字符串）；计算值、嵌套对象等按缺省处理，与旧行为一致（不提取）。
    /// </summary>
    private static IEnumerable<KeyValuePair<string, JsonNode>> ExtractImageManifestFields(string script)
    {
        // imageDecrypt: { type: 'aes-cbc', key: '…', iv: '…' }
        var dec = Regex.Match(script, @"imageDecrypt\s*:\s*\{([^}]*)\}");
        if (dec.Success)
        {
            var body = dec.Groups[1].Value;
            var type = Regex.Match(body, @"type\s*:\s*['""]([^'""]+)['""]").Groups[1].Value;
            var key = Regex.Match(body, @"key\s*:\s*['""]([^'""]+)['""]").Groups[1].Value;
            var iv = Regex.Match(body, @"iv\s*:\s*['""]([^'""]+)['""]").Groups[1].Value;
            if (!string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(key))
            {
                yield return new("imageDecrypt", new JsonObject { ["type"] = type, ["key"] = key, ["iv"] = iv });
            }
        }

        // imageNetwork: { mode: 'browser', origin: 'https://…', domains: ['…'] }
        var net = Regex.Match(script, @"imageNetwork\s*:\s*\{([^}]*)\}");
        if (net.Success)
        {
            var body = net.Groups[1].Value;
            var mode = Regex.Match(body, @"mode\s*:\s*['""]([^'""]+)['""]").Groups[1].Value;
            if (!string.IsNullOrEmpty(mode))
            {
                var origin = Regex.Match(body, @"origin\s*:\s*['""]([^'""]+)['""]").Groups[1].Value;
                var netObj = new JsonObject { ["mode"] = mode };
                if (!string.IsNullOrEmpty(origin)) netObj["origin"] = origin;
                yield return new("imageNetwork", netObj);
            }
        }

        // imageHeaders: { Referer: 'https://…', 'User-Agent': '…' }；值可能是简单 const 字符串常量。
        var hdr = Regex.Match(script, @"imageHeaders\s*:\s*\{([^}]*)\}");
        if (hdr.Success)
        {
            var body = hdr.Groups[1].Value;
            var headers = new JsonObject();
            foreach (Match m in Regex.Matches(body, @"(['""]?[A-Za-z][A-Za-z-]*['""]?)\s*:\s*([^,}]+)"))
            {
                var name = m.Groups[1].Value.Trim('\'', '"');
                if (name.Length == 0) continue;
                var val = m.Groups[2].Value.Trim();
                if (val.Length >= 2 && ((val[0] == '\'' && val[^1] == '\'') || (val[0] == '"' && val[^1] == '"')))
                {
                    headers[name] = val[1..^1];
                }
                else if (val.Length > 0 && char.IsLetter(val[0]))
                {
                    // 简单 const 字符串常量引用（如 const DAN_UA = '…'）
                    var refMatch = Regex.Match(script, $@"\b{Regex.Escape(val)}\s*=\s*['""]([^'""]+)['""]");
                    if (refMatch.Success) headers[name] = refMatch.Groups[1].Value;
                }
            }
            if (headers.Count > 0) yield return new("imageHeaders", headers);
        }
    }

    private bool GetSavedEnabledState(string key) =>
        !_sourceSettings.TryGetValue(key, out var cfg) || cfg["__enabled"]?.GetValue<bool>() != false;

    private async Task LoadPersistedSourceStatesAsync(CancellationToken ct)
    {
        foreach (var file in Directory.EnumerateFiles(AppPaths.SourceStateDir, "*.json"))
        {
            var fname = Path.GetFileName(file);
            if (fname.StartsWith("source_install_", StringComparison.Ordinal)) continue;
            var key = Path.GetFileNameWithoutExtension(fname);
            try
            {
                var root = JsonNode.Parse(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)) as JsonObject;
                if (root?["settings"] is JsonObject st) _sourceSettings[key] = st;
                if (root?["store"] is JsonObject sr) _sourceStore[key] = sr;
            }
            catch { /* ignore damaged local state */ }
        }
    }

    private async Task RemoveRetiredSourceArtifactsAsync(CancellationToken ct)
    {
        foreach (var key in RetiredSourceKeys)
        {
            ct.ThrowIfCancellationRequested();
            try { File.Delete(Path.Combine(AppPaths.InstalledSourcesDir, key + ".js")); }
            catch { /* Retired source files must not prevent the app from starting. */ }
            try { File.Delete(Path.Combine(AppPaths.SourceStateDir, key + ".json")); }
            catch { /* Retired source state must not prevent the app from starting. */ }
            try { await _cookies.ClearAsync(key, ct: ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { /* Retired source cookies must not prevent the app from starting. */ }
        }

        var sourceOrder = AppSettings.Instance.SourceOrder;
        var cleanOrder = sourceOrder.Where(key => !RetiredSourceKeys.Contains(key, StringComparer.Ordinal)).ToList();
        if (cleanOrder.Count != sourceOrder.Count)
        {
            AppSettings.Instance.SourceOrder = cleanOrder;
            await AppSettings.Instance.FlushAsync().ConfigureAwait(false);
        }

        var updateMetadata = await ReadOfficialSourceOverridesJsonAsync(ct).ConfigureAwait(false);
        var metadataChanged = false;
        foreach (var key in RetiredSourceKeys) metadataChanged |= updateMetadata.Remove(key);
        if (metadataChanged)
            await AppPaths.WriteTextAtomicAsync(Path.Combine(AppPaths.DataRoot, "official-source-updates.json"), updateMetadata.ToJsonString(), ct).ConfigureAwait(false);
    }

    private Task SaveSourceFieldsAsync(string key, JsonObject? changes, JsonObject? store, bool updateCache = false)
    {
        var path = Path.Combine(AppPaths.SourceStateDir, $"{key}.json");
        return stateWrites.RunAsync(async () => {
            var saved = File.Exists(path) ? JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject() : new JsonObject();
            saved["settings"] ??= new JsonObject();
            saved["store"] ??= new JsonObject();
            if (changes != null)
                foreach (var (name, value) in changes) saved["settings"]![name] = value?.DeepClone();
            if (store != null) saved["store"] = store.DeepClone();
            await AppPaths.WriteTextAtomicAsync(path, saved.ToJsonString());
            if (updateCache && changes != null) UpdateSettingsCache(key, changes);
        });
    }

    private static Task RecoverPendingInstallLogsAsync(CancellationToken ct)
    {
        foreach (var logFile in Directory.EnumerateFiles(AppPaths.SourceStateDir, "source_install_*.json"))
        {
            try { File.Delete(logFile); } catch { /* ignore */ }
        }
        return Task.CompletedTask;
    }
}
