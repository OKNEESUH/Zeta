using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Park.Core.Configuration;
using Park.Core.Diagnostics;

namespace Park.Engine.Browser;

/// <summary>一次经由真实浏览器发出的请求。</summary>
public sealed record RelayRequest(
    Uri Uri,
    string Method = "GET",
    IReadOnlyDictionary<string, string>? Headers = null,
    byte[]? Body = null);

/// <summary>浏览器返回的原始响应（未做字符集解码）。</summary>
public sealed record RelayResponse(
    int Status,
    string Reason,
    Dictionary<string, string> Headers,
    byte[] Body,
    Uri FinalUri)
{
    public string Text => Encoding.UTF8.GetString(Body);
}

/// <summary>站点门禁：年龄确认、Cloudflare 挑战等需要在真实浏览器里完成的交互。</summary>
public sealed record RelayGate(
    string? GateSelector = null,
    string? ClickSelector = null,
    string? ReadySelector = null,
    IReadOnlyList<string>? RequiredCookies = null,
    TimeSpan? Timeout = null);

public sealed record RelayOptions
{
    /// <summary>Chrome 可执行文件路径；为空时按常见位置自动探测。</summary>
    public string? ChromePath { get; init; }

    /// <summary>独立 profile 目录（每个安装只用一个，保持挑战通过后的 Cookie）。</summary>
    public string? ProfileDirectory { get; init; }

    /// <summary>使用新版 headless；关闭后以离屏有头模式运行（Cloudflare 挑战默认需要有头模式）。</summary>
    public bool Headless { get; init; } = false;

    /// <summary>单个 CDP 命令 / 页面操作的上限。</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>导航与门禁整体上限（Cloudflare 挑战实测约 40s，需留足余量）。</summary>
    public TimeSpan NavigateTimeout { get; init; } = TimeSpan.FromSeconds(75);

    /// <summary>缓存的真实响应存活时间。</summary>
    public TimeSpan CacheLifetime { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>同时保持的页面数（按 origin 复用）。</summary>
    public int MaxPages { get; init; } = 3;

    /// <summary>响应体上限，超出视为不可用。</summary>
    public int MaxBodyBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>
    /// 用 cmd 把 Chrome 的 stdio 重定向到文件后再启动，而不是由本进程直接接管管道。
    /// 某些受限宿主（Job Object 不允许 breakaway、EDR 注入）下 Chrome 的 crashpad
    /// 处理器无法建立命名管道，浏览器会启动即退出；该模式下可稳定拉起。
    /// </summary>
    public bool PreferShellRedirection { get; init; }

    /// <summary>
    /// 以可见窗口启动（用于登录等需要用户手动交互的场景）。默认关闭：离屏 + 最小化，
    /// 让后台抓取不打扰用户。
    /// </summary>
    public bool Visible { get; init; }

    /// <summary>
    /// 以无痕模式启动交互浏览器：不为本次会话保存浏览历史与缓存。
    /// 仅用于用户可见的登录/验证；默认关闭，后台旁路仍使用持久化 Cookie 的独立 profile。
    /// </summary>
    public bool Incognito { get; init; }
}

/// <summary>浏览器网络嗅探到的一条资源响应。</summary>
public sealed record SniffedResource(string Url, string MimeType, string ResourceType, int Status);

/// <summary>浏览器爬取到的一份页面数据（JSON/XHR 响应体或渲染后的 HTML）。</summary>
public sealed record CrawledResponse(string Url, string MimeType, string Body);

/// <summary>
/// 用独立 profile 的 Chrome 通过 CDP 代为执行站点请求。
/// 浏览器自己完成 Cloudflare / 年龄确认等交互后才发出真实 XHR，因此响应带完整 Cookie 与真实指纹。
/// </summary>
public sealed class BrowserRelay : IAsyncDisposable
{
    // 注意：静态字段按声明顺序初始化。Shared 的初始化器会调用构造函数（构造函数里会
    // 读写 Instances），所以 Instances 必须声明在 Shared 之前，否则类型初始化会因
    // Instances 仍为 null 而抛 TypeInitializationException，导致所有浏览器旁路功能失效。
    private static readonly ConcurrentDictionary<BrowserRelay, byte> Instances = new();

    /// <summary>
    /// 进程内共享实例：所有源共用一个 Chrome 会话，Cloudflare 挑战与年龄确认的
    /// Cookie 状态跨源保留，避免每个源都拉起一个浏览器进程。
    /// </summary>
    public static BrowserRelay Shared { get; } = new();

    private static readonly SemaphoreSlim VerifyGate = new(1, 1);

    /// <summary>登录回退用的 WebView2 profile 目录，退出时一并清理缓存和浏览历史（保留 Cookie）。</summary>
    private static readonly ConcurrentDictionary<string, byte> InteractiveWebViewProfiles = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] ChromeCandidates =
    [
        // 默认优先 Brave：用户指定以 Brave 作为爬虫/旁路浏览器。其后依次回退 Chrome、Edge。
        @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe",
        @"C:\Program Files (x86)\BraveSoftware\Brave-Browser\Application\brave.exe",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"BraveSoftware\Brave-Browser\Application\brave.exe"),
        @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    ];

    private readonly RelayOptions _options;
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private readonly SemaphoreSlim _pageGate = new(1, 1);
    private readonly ConcurrentDictionary<string, CachedResponse> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CdpPage> _pages = new(StringComparer.Ordinal);
    private readonly Queue<string> _processLog = new();

    private Process? _process;
    private CdpConnection? _connection;
    private string _profileDirectory = "";
    private int _disposed;

    public BrowserRelay(RelayOptions? options = null)
    {
        _options = options ?? new RelayOptions();
        // 宿主退出时同步收掉 Chrome：relay 用的独立 profile 不受应用生命周期管理，
        // 进程退出不清理会留下持有 profile 锁的孤儿浏览器，导致下次启动即失败。
        var self = this;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { if (self._process is { HasExited: false } process) process.Kill(entireProcessTree: true); } catch { }
        };
        Instances.TryAdd(this, 0);
    }

    public bool IsRunning => _connection is { IsOpen: true };

    /// <summary>说明当前状态，便于界面与日志展示失败原因。</summary>
    public string StatusText { get; private set; } = "未启动";

    private sealed record CachedResponse(RelayResponse Response, DateTimeOffset Expires);

    public static string? FindChrome(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath)) return explicitPath;
        var env = Environment.GetEnvironmentVariable("PARK_CHROME_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        return ChromeCandidates.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// 用真实浏览器打开页面并监听网络响应，收集符合 <paramref name="predicate"/> 的资源地址。
    /// 插件抓取失败（视频线路/章节图片）时由引擎调用，作为所有分区通用的浏览器兜底。
    /// 使用独立标签页，不影响按 origin 复用的页面池；失败时返回已收集到的部分。
    /// </summary>
    public async Task<IReadOnlyList<SniffedResource>> SniffAsync(
        Uri pageUri, Func<SniffedResource, bool> predicate, TimeSpan window, CancellationToken ct, bool probeManifests = false)
    {
        if (Volatile.Read(ref _disposed) != 0) return [];
        if (FindChrome(_options.ChromePath) is null) return [];

        var results = new List<SniffedResource>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sync = new Lock();
        var candidates = new ConcurrentDictionary<string, SniffedResource>(StringComparer.Ordinal);

        await _pageGate.WaitAsync(ct).ConfigureAwait(false);
        CdpConnection? connection;
        CdpPage page;
        try
        {
            await EnsureBrowserAsync(ct).ConfigureAwait(false);
            connection = _connection;
            if (connection is not { IsOpen: true }) return [];
            page = await connection.CreatePageAsync(ct).ConfigureAwait(false);
        }
        finally { _pageGate.Release(); }

        var sessionId = page.SessionId;
        void Add(SniffedResource item)
        {
            lock (sync)
            {
                if (seen.Add(item.Url)) results.Add(item);
            }
        }

        async Task ProbeManifestAsync(SniffedResource candidate, string requestId)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var body = await connection.SendAsync(sessionId, "Network.getResponseBody",
                    new JsonObject { ["requestId"] = requestId }, timeout.Token).ConfigureAwait(false);
                var text = body?["body"]?.GetValue<string>() ?? string.Empty;
                if (body?["base64Encoded"]?.GetValue<bool>() == true && text.Length > 0)
                {
                    try { text = Encoding.UTF8.GetString(Convert.FromBase64String(text)); } catch { }
                }
                if (text.Contains("#EXTM3U", StringComparison.Ordinal))
                    Add(new SniffedResource(candidate.Url, "application/vnd.apple.mpegurl", candidate.ResourceType, candidate.Status));
            }
            catch { }
        }

        static bool IsManifestCandidate(SniffedResource item)
        {
            if (item.Status is < 200 or >= 300) return false;
            if (item.ResourceType is not ("XHR" or "Fetch" or "Other")) return false;
            var mime = item.MimeType.ToLowerInvariant();
            if (mime.StartsWith("video/") || mime.StartsWith("audio/") || mime.StartsWith("image/")
                || mime.Contains("javascript") || mime.Contains("css") || mime.Contains("json") || mime.Contains("html"))
                return false;
            return mime.Length == 0 || mime.StartsWith("text/") || mime.Contains("octet-stream") || mime.Contains("mpegurl");
        }

        void OnEvent(string? sid, string method, JsonObject? parameters)
        {
            if (!string.Equals(sid, sessionId, StringComparison.Ordinal)) return;
            if (method == "Network.loadingFinished")
            {
                var doneId = parameters?["requestId"]?.GetValue<string>();
                if (doneId is { Length: > 0 } && candidates.TryRemove(doneId, out var candidate))
                    _ = Task.Run(() => ProbeManifestAsync(candidate, doneId));
                return;
            }
            if (method != "Network.responseReceived" || parameters?["response"] is not JsonObject response) return;
            var url = response["url"]?.GetValue<string>();
            if (string.IsNullOrEmpty(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
            var mime = response["mimeType"]?.GetValue<string>() ?? string.Empty;
            var type = parameters["type"]?.GetValue<string>() ?? string.Empty;
            var status = response["status"] is JsonValue sv && sv.TryGetValue<int>(out var s) ? s : 0;
            var item = new SniffedResource(url, mime, type, status);
            bool wanted;
            try { wanted = predicate(item); } catch { wanted = false; }
            if (wanted)
            {
                Add(item);
                return;
            }
            // 有些站点用无扩展名的 XHR 返回 #EXTM3U 清单（mime 为 text/plain），
            // 响应体在 loadingFinished 后可读，读到清单头就当作 HLS 资源。
            if (probeManifests && IsManifestCandidate(item)
                && parameters["requestId"]?.GetValue<string>() is { Length: > 0 } requestId)
            {
                candidates[requestId] = item;
            }
        }

        async Task WaitAndScrollAsync()
        {
            var deadline = DateTimeOffset.UtcNow + window;
            var step = 0;
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                // 触发懒加载图片/自动播放媒体：分段滚动整页。
                try
                {
                    await page.EvaluateAsync(
                        "(function(){var b=document.body;if(!b)return 0;var h=b.scrollHeight;window.scrollTo(0,Math.floor(h*" + ((step % 5) + 1) + "/5));return h;})()",
                        false, ct).ConfigureAwait(false);
                }
                catch { }
                step++;
                await Task.Delay(700, ct).ConfigureAwait(false);
            }
        }

        connection.Event += OnEvent;
        try
        {
            await page.PrepareAsync(pageUri.AbsoluteUri, null,
                TimeSpan.FromSeconds(Math.Min(30, Math.Max(8, _options.NavigateTimeout.TotalSeconds))), ct).ConfigureAwait(false);
            await WaitAndScrollAsync().ConfigureAwait(false);
            if (results.Count == 0)
            {
                // 详情页通常只是入口，真正播放在「播放」页：找同源播放链接后再嗅探一次。
                try
                {
                    var link = await page.EvaluateAsync(
                        @"(function(){var as=document.querySelectorAll('a[href]');for(var i=0;i<as.length;i++){var a=as[i];var t=((a.textContent||'')+' '+(a.className||'')+' '+(a.getAttribute('aria-label')||''));if(/播放|play|watch|观看|正片|立刻看/i.test(t)){var h=a.href;if(h&&h.indexOf('javascript:')!==0&&h!==location.href)return h;}}return '';})()",
                        true, ct).ConfigureAwait(false);
                    if (link is { Length: > 0 } && Uri.TryCreate(link, UriKind.Absolute, out var playUri)
                        && playUri.Scheme == Uri.UriSchemeHttps
                        && string.Equals(playUri.Host, pageUri.Host, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(playUri.AbsoluteUri, pageUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
                    {
                        await page.PrepareAsync(playUri.AbsoluteUri, null,
                            TimeSpan.FromSeconds(Math.Min(30, Math.Max(8, _options.NavigateTimeout.TotalSeconds))), ct).ConfigureAwait(false);
                        await WaitAndScrollAsync().ConfigureAwait(false);
                    }
                }
                catch { }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LogDiag("页面资源嗅探失败：" + ex.Message); }
        finally
        {
            connection.Event -= OnEvent;
            try { await page.CloseAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
        }
        return results;
    }

    /// <summary>
    /// 通用网页爬虫兜底：用真实浏览器打开页面，收集页面发出的 JSON/XHR 响应体以及渲染后的内容。
    /// 插件 feed 列表接口失败或返回空时由引擎调用，从浏览器实际拿到的数据里提取作品条目。
    /// </summary>
    public async Task<IReadOnlyList<CrawledResponse>> CrawlAsync(Uri pageUri, TimeSpan window, CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0) return [];
        if (FindChrome(_options.ChromePath) is null) return [];

        var results = new List<CrawledResponse>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sync = new Lock();
        var candidates = new ConcurrentDictionary<string, SniffedResource>(StringComparer.Ordinal);
        var pendingProbes = new ConcurrentBag<Task>();

        await _pageGate.WaitAsync(ct).ConfigureAwait(false);
        CdpConnection? connection;
        CdpPage page;
        try
        {
            await EnsureBrowserAsync(ct).ConfigureAwait(false);
            connection = _connection;
            if (connection is not { IsOpen: true }) return [];
            page = await connection.CreatePageAsync(ct).ConfigureAwait(false);
        }
        finally { _pageGate.Release(); }

        var sessionId = page.SessionId;
        void Add(string url, string mime, string body)
        {
            if (string.IsNullOrEmpty(body)) return;
            if (body.Length > 3_000_000) body = body[..3_000_000];
            lock (sync)
            {
                if (seen.Add(url)) results.Add(new CrawledResponse(url, mime, body));
            }
        }

        async Task ProbeBodyAsync(SniffedResource candidate, string requestId)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var body = await connection.SendAsync(sessionId, "Network.getResponseBody",
                    new JsonObject { ["requestId"] = requestId }, timeout.Token).ConfigureAwait(false);
                var text = body?["body"]?.GetValue<string>() ?? string.Empty;
                if (body?["base64Encoded"]?.GetValue<bool>() == true && text.Length > 0)
                {
                    try { text = Encoding.UTF8.GetString(Convert.FromBase64String(text)); } catch { return; }
                }
                Add(candidate.Url, candidate.MimeType, text);
            }
            catch { }
        }

        void OnEvent(string? sid, string method, JsonObject? parameters)
        {
            if (!string.Equals(sid, sessionId, StringComparison.Ordinal)) return;
            if (method == "Network.loadingFinished")
            {
                var doneId = parameters?["requestId"]?.GetValue<string>();
                if (doneId is { Length: > 0 } && candidates.TryRemove(doneId, out var candidate))
                    pendingProbes.Add(Task.Run(() => ProbeBodyAsync(candidate, doneId)));
                return;
            }
            if (method != "Network.responseReceived" || parameters?["response"] is not JsonObject response) return;
            var url = response["url"]?.GetValue<string>();
            if (string.IsNullOrEmpty(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
            var mime = response["mimeType"]?.GetValue<string>() ?? string.Empty;
            var type = parameters["type"]?.GetValue<string>() ?? string.Empty;
            var status = response["status"] is JsonValue sv && sv.TryGetValue<int>(out var s) ? s : 0;
            if (status is < 200 or >= 300) return;
            if (type is not ("XHR" or "Fetch")) return;
            // 仅收 JSON 类接口；HTML 文档在等待结束后统一取渲染结果。
            var isJson = mime.Contains("json", StringComparison.OrdinalIgnoreCase)
                         || url.Contains(".json", StringComparison.OrdinalIgnoreCase);
            if (!isJson) return;
            if (parameters["requestId"]?.GetValue<string>() is { Length: > 0 } requestId && candidates.Count < 40)
                candidates[requestId] = new SniffedResource(url, mime, type, status);
        }

        connection.Event += OnEvent;
        try
        {
            await page.PrepareAsync(pageUri.AbsoluteUri, null,
                TimeSpan.FromSeconds(Math.Min(30, Math.Max(8, _options.NavigateTimeout.TotalSeconds))), ct).ConfigureAwait(false);
            try { await Task.Delay(window, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            try
            {
                var content = await page.EvaluateAsync(
                    "(function(){var ct=document.contentType||'';if(ct.indexOf('json')>=0){return document.body?document.body.innerText:(document.documentElement?document.documentElement.textContent:'');}return document.documentElement?document.documentElement.outerHTML:'';})()",
                    false, ct).ConfigureAwait(false);
                Add(pageUri.AbsoluteUri, "text/html", content ?? string.Empty);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
            try { await Task.WhenAll(pendingProbes.ToArray()).WaitAsync(TimeSpan.FromSeconds(6), ct).ConfigureAwait(false); }
            catch { }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LogDiag("页面爬取失败：" + ex.Message); }
        finally
        {
            connection.Event -= OnEvent;
            try { await page.CloseAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
        }
        lock (sync) return results.ToList();
    }

    /// <summary>预热指定 origin：导航、通过门禁并写入 Cookie。失败返回 false 而不抛异常。</summary>
    public async Task<bool> PrimeAsync(Uri origin, RelayGate? gate, CancellationToken ct)
    {
        try
        {
            var page = await GetPageAsync(origin.GetLeftPart(UriPartial.Authority), gate, ct);
            return page.Ready;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            StatusText = "预热失败：" + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Download a same-origin MP4 through Chromium's real video-element request. Some hosts
    /// allow this media request while rejecting equivalent native HTTP and attachment requests.
    /// </summary>
    public async Task<long?> DownloadMediaToFileAsync(Uri pageUri, Uri mediaUri, string qualityLabel, string filePath,
        Action<double, long, long?>? onProgress, CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0 || pageUri.Scheme != Uri.UriSchemeHttps ||
            mediaUri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(pageUri.Host, mediaUri.Host, StringComparison.OrdinalIgnoreCase) ||
            !mediaUri.AbsolutePath.StartsWith("/get_video/", StringComparison.Ordinal) ||
            !mediaUri.AbsolutePath.EndsWith(".mp4/", StringComparison.OrdinalIgnoreCase))
            return null;

        var finalPath = Path.GetFullPath(filePath);
        var parent = Path.GetDirectoryName(finalPath);
        if (string.IsNullOrEmpty(parent)) return null;
        Directory.CreateDirectory(parent);
        if (File.Exists(finalPath)) throw new IOException("Browser download target already exists.");
        var partialPath = finalPath + ".browser-part";
        if (File.Exists(partialPath)) throw new IOException("Browser download partial target already exists.");

        await _pageGate.WaitAsync(ct).ConfigureAwait(false);
        CdpConnection? connection;
        CdpPage page;
        try
        {
            await EnsureBrowserAsync(ct).ConfigureAwait(false);
            connection = _connection;
            if (connection is not { IsOpen: true }) return null;
            page = await connection.CreatePageAsync(ct).ConfigureAwait(false);
        }
        finally { _pageGate.Release(); }

        var sessionId = page.SessionId;
        var responseArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestFailed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeGate = new object();
        var pendingChunks = new Queue<byte[]>();
        var streamReady = false;
        var selectedRequestId = string.Empty;
        var captureMediaRequests = 0;
        var selectedResponseHandled = 0;
        var expectedBytes = 0L;
        var bytesWritten = 0L;
        var observedVideoResponses = 0;
        var observedTargetRequests = 0;
        var stage = "page navigation";
        var selectedMediaPath = mediaUri.AbsolutePath;
        FileStream? output = null;

        void ReportProgress()
        {
            var fraction = expectedBytes > 0 ? Math.Clamp((double)bytesWritten / expectedBytes, 0, 1) : 0;
            try { onProgress?.Invoke(fraction, bytesWritten, expectedBytes > 0 ? expectedBytes : null); }
            catch { }
        }

        void WriteChunk(byte[] bytes)
        {
            if (bytes.Length == 0 || output is null) return;
            output.Write(bytes, 0, bytes.Length);
            bytesWritten += bytes.Length;
            ReportProgress();
            if (expectedBytes > 0 && bytesWritten >= expectedBytes)
                requestFinished.TrySetResult();
        }

        async Task StartStreamingAsync(string requestId)
        {
            try
            {
                var stream = await connection.SendAsync(sessionId, "Network.streamResourceContent",
                    new JsonObject { ["requestId"] = requestId }, ct).ConfigureAwait(false);
                var buffered = stream?["bufferedData"]?.GetValue<string>() ?? string.Empty;
                var initial = buffered.Length == 0 ? [] : Convert.FromBase64String(buffered);
                lock (writeGate)
                {
                    WriteChunk(initial);
                    while (pendingChunks.TryDequeue(out var chunk)) WriteChunk(chunk);
                    streamReady = true;
                }
                streamStarted.TrySetResult();
            }
            catch (Exception ex)
            {
                var error = new IOException("The browser could not stream the media response.", ex);
                requestFailed.TrySetResult(error);
                streamStarted.TrySetException(error);
            }
        }

        void OnEvent(string? sid, string method, JsonObject? parameters)
        {
            if (!string.Equals(sid, sessionId, StringComparison.Ordinal) || parameters is null) return;
            var requestId = parameters["requestId"]?.GetValue<string>() ?? string.Empty;
            if (Volatile.Read(ref captureMediaRequests) != 0 && method == "Network.requestWillBeSent" && parameters["request"] is JsonObject request &&
                Uri.TryCreate(request["url"]?.GetValue<string>(), UriKind.Absolute, out var requestedMedia) &&
                string.Equals(requestedMedia.Scheme, mediaUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(requestedMedia.Host, mediaUri.Host, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(requestedMedia.AbsolutePath, Volatile.Read(ref selectedMediaPath), StringComparison.Ordinal))
            {
                Interlocked.Increment(ref observedTargetRequests);
                Interlocked.CompareExchange(ref selectedRequestId, requestId, string.Empty);
                return;
            }
            if (method == "Network.responseReceived" && parameters["response"] is JsonObject observed)
            {
                var observedMime = observed["mimeType"]?.GetValue<string>() ?? string.Empty;
                if (observedMime.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
                    Interlocked.Increment(ref observedVideoResponses);
            }
            if (method == "Network.responseReceived" && requestId.Length > 0 &&
                string.Equals(requestId, Volatile.Read(ref selectedRequestId), StringComparison.Ordinal) &&
                parameters["response"] is JsonObject response)
            {
                if (Interlocked.Exchange(ref selectedResponseHandled, 1) != 0) return;
                var status = int.TryParse(response["status"]?.ToString(), out var parsedStatus) ? parsedStatus : 0;
                if (status is not (200 or 206))
                {
                    requestFailed.TrySetResult(new IOException($"The browser media request returned HTTP {status}."));
                    return;
                }
                var mime = response["mimeType"]?.GetValue<string>() ?? string.Empty;
                if (!mime.StartsWith("video/mp4", StringComparison.OrdinalIgnoreCase))
                {
                    requestFailed.TrySetResult(new IOException("The browser media response was not MP4."));
                    return;
                }
                var headers = response["headers"] as JsonObject;
                var contentRange = HeaderValue(headers, "content-range");
                var contentLength = HeaderValue(headers, "content-length");
                if (status == 206)
                {
                    if (!TryGetFullRangeLength(contentRange, out expectedBytes))
                    {
                        requestFailed.TrySetResult(new IOException("The browser returned only a partial media range."));
                        return;
                    }
                }
                else if (long.TryParse(contentLength, out var length) && length > 0)
                {
                    expectedBytes = length;
                }
                responseArrived.TrySetResult();
                _ = Task.Run(() => StartStreamingAsync(requestId));
                return;
            }

            if (requestId.Length == 0 || !string.Equals(requestId, Volatile.Read(ref selectedRequestId), StringComparison.Ordinal)) return;
            if (method == "Network.dataReceived" && parameters["data"]?.GetValue<string>() is { Length: > 0 } encoded)
            {
                try
                {
                    var chunk = Convert.FromBase64String(encoded);
                    lock (writeGate)
                    {
                        if (streamReady) WriteChunk(chunk);
                        else pendingChunks.Enqueue(chunk);
                    }
                }
                catch (Exception ex) { requestFailed.TrySetResult(new IOException("The browser returned an invalid media chunk.", ex)); }
            }
            else if (method == "Network.loadingFinished") requestFinished.TrySetResult();
            else if (method == "Network.loadingFailed")
            {
                var error = parameters["errorText"]?.GetValue<string>() ?? "unknown network error";
                var blockedReason = parameters["blockedReason"]?.GetValue<string>();
                requestFailed.TrySetResult(new IOException(blockedReason is { Length: > 0 }
                    ? $"The browser media request failed ({error}; {blockedReason})."
                    : $"The browser media request failed ({error})."));
            }
        }

        static string HeaderValue(JsonObject? headers, string name)
        {
            if (headers is null) return string.Empty;
            foreach (var pair in headers)
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)) return pair.Value?.ToString() ?? string.Empty;
            return string.Empty;
        }

        static bool TryGetFullRangeLength(string value, out long length)
        {
            length = 0;
            if (!value.StartsWith("bytes ", StringComparison.OrdinalIgnoreCase)) return false;
            var slash = value.IndexOf('/', 6);
            var dash = value.IndexOf('-', 6);
            if (dash < 0 || slash <= dash ||
                !long.TryParse(value.AsSpan(6, dash - 6), out var start) ||
                !long.TryParse(value.AsSpan(dash + 1, slash - dash - 1), out var end) ||
                !long.TryParse(value.AsSpan(slash + 1), out length)) return false;
            return start == 0 && length > 0 && end == length - 1;
        }

        connection.Event += OnEvent;
        try
        {
            // The source page can contain many preview players. Block its media URLs while
            // loading and selecting the requested quality, then enable only the chosen player.
            await connection.SendAsync(sessionId, "Network.enable", null, ct).ConfigureAwait(false);
            await connection.SendAsync(sessionId, "Network.setCacheDisabled",
                new JsonObject { ["cacheDisabled"] = true }, ct).ConfigureAwait(false);
            await connection.SendAsync(sessionId, "Network.setBlockedURLs",
                new JsonObject
                {
                    ["urlPatterns"] = new JsonArray(
                        new JsonObject
                        {
                            ["urlPattern"] = $"*://{mediaUri.Host}{mediaUri.AbsolutePath}*",
                            ["block"] = false
                        },
                        new JsonObject
                        {
                            ["urlPattern"] = $"*://{mediaUri.Host}/get_video/*",
                            ["block"] = true
                        })
                }, ct).ConfigureAwait(false);
            await using (output = new FileStream(partialPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                             1024 * 1024, useAsync: false))
            {
                await page.PrepareAsync(pageUri.AbsoluteUri, null, _options.NavigateTimeout, ct).ConfigureAwait(false);
                var script = "(() => { const wanted=" + JsonSerializer.Serialize(mediaUri.AbsolutePath) + "; " +
                    "const wantedQuality=" + JsonSerializer.Serialize(qualityLabel) + "; " +
                    "const un=v=>Array.isArray(v)&&v.length===2&&(v[0]===0||v[0]===1)?v[1]:v; const urls=[]; " +
                    "const qualityOf=(u,label='')=>{const match=/(?:^|[^0-9])(\\d{3,4})p(?=$|[^0-9])/i.exec(u.pathname+' '+label);return match?Number(match[1]):0;}; " +
                    "const add=(v,label='',primary=false)=>{if(typeof v!=='string'||!v)return;try{const u=new URL(v,location.href);if(u.protocol==='https:'&&u.host===location.host&&/^\\/get_video\\/[^?#]+\\.mp4\\/?$/i.test(u.pathname))urls.push({url:u,quality:qualityOf(u,label),primary,exact:u.pathname===wanted});}catch{}}; " +
                    "const p=document.querySelector('video#videoplayer'); if(p){add(p.getAttribute('src'),' ',true);add(p.getAttribute('data-src'),' ',true);for(const s of p.querySelectorAll('source[src],source[data-src]'))add(s.getAttribute('src')||s.getAttribute('data-src'),' ',true);add(p.currentSrc,' ',true);} " +
                    "for(const element of document.querySelectorAll('[data-preview-url]'))add(element.getAttribute('data-preview-url')); " +
                    "for(const island of document.querySelectorAll('[props]')){const raw=island.getAttribute('props')||'';if(!/(?:initialSource|sources)/.test(raw))continue;try{const props=JSON.parse(raw);const primary=Object.prototype.hasOwnProperty.call(props,'initialSource');const initial=un(props.initialSource);if(typeof initial==='string')add(initial,'',primary);else if(Array.isArray(initial))for(const value of initial)if(typeof value==='string')add(value,'',primary);const sources=un(props.sources);if(Array.isArray(sources))for(const item of sources){const row=un(item);if(row&&typeof row==='object')add(un(row.src),String(un(row.name)||''),primary);}}catch{}} " +
                    "const unique=rows=>{const byPath=new Map();for(const row of rows)if(!byPath.has(row.url.pathname))byPath.set(row.url.pathname,row);return byPath.size===1?[...byPath.values()][0]:null;}; " +
                    "const exact=urls.find(row=>row.exact); const quality=/(\\d{3,4})p/i.exec(wanted+' '+wantedQuality); const target=quality?Number(quality[1]):0; " +
                    "const same=target?urls.filter(row=>row.quality===target):[]; const chosen=exact||unique(same.filter(row=>row.primary))||unique(same); const url=chosen?.url.href||''; " +
                    "if(!url)return '';for(const other of document.querySelectorAll('video')){other.pause();other.removeAttribute('src');for(const s of other.querySelectorAll('source'))s.remove();other.load();other.remove();} " +
                    "return url; })()";
                var freshMediaUrl = await page.EvaluateAsync(script, false, ct).ConfigureAwait(false);
                if (!Uri.TryCreate(freshMediaUrl, UriKind.Absolute, out var freshMedia) ||
                    !string.Equals(freshMedia.Host, mediaUri.Host, StringComparison.OrdinalIgnoreCase) ||
                    !freshMedia.AbsolutePath.StartsWith("/get_video/", StringComparison.Ordinal) ||
                    !freshMedia.AbsolutePath.EndsWith(".mp4/", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The browser page did not expose the selected MP4 quality.");

                // Signed media paths can rotate between fetching the source list and opening the browser page.
                // Allow and capture the fresh URL for the same selected quality instead of requiring its old path.
                Volatile.Write(ref selectedMediaPath, freshMedia.AbsolutePath);
                await connection.SendAsync(sessionId, "Network.setBlockedURLs",
                    new JsonObject
                    {
                        ["urlPatterns"] = new JsonArray(
                            new JsonObject
                            {
                                ["urlPattern"] = $"*://{mediaUri.Host}{freshMedia.AbsolutePath}*",
                                ["block"] = false
                            },
                            new JsonObject
                            {
                                ["urlPattern"] = $"*://{mediaUri.Host}/get_video/*",
                                ["block"] = true
                            })
                    }, ct).ConfigureAwait(false);

                Interlocked.Exchange(ref captureMediaRequests, 1);
                var startScript = "(() => {const v=document.createElement('video');v.id='park-download-video'; " +
                    "v.muted=true;v.preload='auto';v.playsInline=true;v.style.cssText='position:fixed;left:-10000px;top:0;width:1px;height:1px;opacity:0;pointer-events:none'; " +
                    "document.body.appendChild(v);v.src=" + JsonSerializer.Serialize(freshMedia.AbsoluteUri) +
                    ";v.load();v.play().catch(()=>{});return true;})()";
                await page.EvaluateAsync(startScript, false, ct).ConfigureAwait(false);

                stage = "media response";
                var responseTask = responseArrived.Task;
                var failureTask = requestFailed.Task;
                var initial = await Task.WhenAny(responseTask, failureTask).WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                if (initial == failureTask) throw await requestFailed.Task.ConfigureAwait(false);
                stage = "media transfer";
                var completion = await Task.WhenAny(requestFinished.Task, failureTask).WaitAsync(TimeSpan.FromMinutes(20), ct).ConfigureAwait(false);
                if (completion == failureTask) throw await requestFailed.Task.ConfigureAwait(false);
                await streamStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                lock (writeGate)
                {
                    while (pendingChunks.TryDequeue(out var chunk)) WriteChunk(chunk);
                    output.Flush(flushToDisk: true);
                }
                if (bytesWritten <= 0 || (expectedBytes > 0 && bytesWritten != expectedBytes))
                    throw new IOException("The browser media response was incomplete.");
                output.Position = 0;
                var header = new byte[12];
                if (await output.ReadAsync(header, ct).ConfigureAwait(false) != header.Length ||
                    !header.AsSpan(4, 4).SequenceEqual("ftyp"u8))
                    throw new IOException("The browser media response did not contain a valid MP4 file.");
            }

            File.Move(partialPath, finalPath);
            onProgress?.Invoke(1, bytesWritten, expectedBytes > 0 ? expectedBytes : null);
            return bytesWritten;
        }
        catch (TimeoutException ex)
        {
            throw new IOException($"The browser {stage} timed out after observing {observedVideoResponses} video responses and {observedTargetRequests} selected-path requests.", ex);
        }
        finally
        {
            connection.Event -= OnEvent;
            try { await page.CloseAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            try { output?.Dispose(); } catch { }
            if (File.Exists(partialPath))
            {
                try { File.Delete(partialPath); } catch { }
            }
        }
    }

    /// <summary>
    /// 在浏览器中执行请求。返回 null 表示 relay 不可用（未安装 Chrome、启动失败等），
    /// 调用方应回退到原有 WebView2 路径。
    /// </summary>
    public async Task<RelayResponse?> FetchAsync(RelayRequest request, RelayGate? gate, CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0) return null;
        var cacheKey = BuildCacheKey(request);
        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            if (cached.Expires > DateTimeOffset.UtcNow) return cached.Response;
            _cache.TryRemove(cacheKey, out _);
        }

        var authority = PageAuthorityFor(request);
        CdpPage page;
        try
        {
            LogDiag($"请求 {request.Method} {request.Uri.AbsoluteUri}（页面 {authority}，gate={(gate is null ? "无" : "有")}）");
            page = await GetPageAsync(authority, gate, ct);
            if (!page.Ready) return null;
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidOperationException ex) when (ex.Message.Contains("WAF", StringComparison.OrdinalIgnoreCase))
        {
            // 站点被 WAF/CloudFront 按 IP 拦截：必须把异常抛回引擎，让引擎走 BLOCKED 快速失败；
            // 若在此吞掉并返回 null，引擎会回退 WebView2，而 WebView2 打 WAF 页面会挂死整个请求。
            StatusText = "站点被 WAF 拦截";
            LogDiag("WAF 拦截（抛回引擎）：" + ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            StatusText = "浏览器不可用：" + ex.Message;
            LogDiag("浏览器不可用：" + ex);
            return null;
        }

        var response = await SendAsync(page, request, ct);
        if (response is null) return null;
        if (response.Body.Length > _options.MaxBodyBytes) return null;
        _cache[cacheKey] = new CachedResponse(response, DateTimeOffset.UtcNow + _options.CacheLifetime);
        TrimCache();
        return response;
    }

    private static string BuildCacheKey(RelayRequest request)
    {
        var sb = new StringBuilder(request.Method).Append(' ').Append(request.Uri.AbsoluteUri);
        if (request.Body is { Length: > 0 })
        {
            sb.Append(" #").Append(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(request.Body)), 0, 16);
        }
        return sb.ToString();
    }

    /// <summary>
    /// 收集真实浏览器当前持有的 Cookie（完成年龄确认等门禁后站内会种下关键 Cookie），
    /// 供引擎回灌到源 Cookie 分区，让插件侧依赖 cookie 的门禁判断（如 spankbang）通过。
    /// </summary>
    public async Task<Dictionary<string, string>> HarvestCookiesAsync(Uri pageUri, CancellationToken ct)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (Volatile.Read(ref _disposed) != 0) return dict;
            var page = await GetPageAsync(pageUri.GetLeftPart(UriPartial.Authority), null, ct).ConfigureAwait(false);
            if (page is null) return dict;
            var result = await page.RawCookiesAsync(pageUri.AbsoluteUri, ct).ConfigureAwait(false);
            if (result is null) return dict;
            foreach (var cookie in result)
            {
                if (cookie?["name"]?.GetValue<string>() is { Length: > 0 } name &&
                    cookie?["value"]?.GetValue<string>() is { } value) dict[name] = value;
            }
            LogDiag($"回灌 Cookie：{pageUri.Authority}（{dict.Count} 项）");
        }
        catch (Exception ex)
        {
            LogDiag("回灌 Cookie 失败：" + ex.Message);
        }
        return dict;
    }

    /// <summary>
    /// 登录旁路：拉起一个可见的 Chrome 独立会话，导航到 loginUri，等用户在浏览器里
    /// 手动完成登录后轮询 Cookie，直至 requiredCookies 全部出现（或超时），返回抓取到的 Cookie。
    /// 用独立实例 + 独立 profile，不影响后台抓取用的共享实例。返回 null 表示浏览器不可用。
    /// </summary>
    public static async Task<Dictionary<string, string>?> LoginHarvestAsync(
        Uri loginUri, IReadOnlyList<string>? requiredCookies, TimeSpan waitTimeout, CancellationToken ct, bool incognito = false)
    {
        var relay = new BrowserRelay(new RelayOptions
        {
            Visible = true,
            Incognito = incognito,
            ProfileDirectory = Path.Combine(DefaultProfileDirectory(), "login"),
        });
        try
        {
            if (!await relay.PrimeAsync(loginUri, null, ct).ConfigureAwait(false))
                return null;
            var deadline = DateTime.UtcNow + waitTimeout;
            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                var cookies = await relay.HarvestCookiesAsync(loginUri, ct).ConfigureAwait(false);
                if (requiredCookies is null || requiredCookies.Count == 0 ||
                    requiredCookies.All(c => cookies.ContainsKey(c)))
                    return cookies;
                await Task.Delay(2000, ct).ConfigureAwait(false);
            }
            return await relay.HarvestCookiesAsync(loginUri, ct).ConfigureAwait(false);
        }
        finally
        {
            await relay.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 交互验证：拉起可见的 Chrome（复用默认 profile），导航站点首页并等待门禁/挑战通过。
    /// 用户点源旁的「去验证」时调用：Cloudflare 挑战、年龄确认等都在真实窗口里完成，
    /// 通过后返回浏览器当前持有的 Cookie，供调用方回灌到源分区。
    /// 返回 null 表示未通过（浏览器不可用、WAF 拦截、超时或取消）。
    /// </summary>
    public static async Task<Dictionary<string, string>?> VerifyInteractiveAsync(
        Uri target, RelayGate? gate, TimeSpan waitTimeout, CancellationToken ct, bool incognito = false)
    {
        await VerifyGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 共享实例默认占用 relay-profile；可见验证复用同一 profile（验证后的 Cookie 直接留给后台抓取），
            // 先关闭共享实例释放 profile 锁，验证结束由下一个请求按需重启。
            try { await Shared.ShutdownAsync().ConfigureAwait(false); } catch { }
            var relay = new BrowserRelay(new RelayOptions { Visible = true, Incognito = incognito });
            try
            {
                var effective = gate is null
                    ? new RelayGate(Timeout: waitTimeout)
                    : gate with { Timeout = waitTimeout };
                if (!await relay.PrimeAsync(target, effective, ct).ConfigureAwait(false))
                    return null;
                if (!await relay.IsGateClearedAsync(target, effective, ct).ConfigureAwait(false))
                    return null;
                // 让页面把门禁通过后的 Cookie 写稳，再回读。
                await Task.Delay(300, ct).ConfigureAwait(false);
                return await relay.HarvestCookiesAsync(target, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                relay.LogDiag("交互验证失败：" + ex.Message);
                return null;
            }
            finally
            {
                await relay.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            VerifyGate.Release();
        }
    }

    private async Task<bool> IsGateClearedAsync(Uri target, RelayGate? gate, CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0 || !IsRunning) return false;
        if (!_pages.TryGetValue(target.GetLeftPart(UriPartial.Authority), out var page) || !page.Ready) return false;
        try { return await page.IsGateClearedAsync(gate, ct).ConfigureAwait(false); }
        catch { return false; }
    }

    /// <summary>
    /// 页面所在 origin：优先取请求自带的 Origin / Referer（站点 SPA 所在的域名），
    /// 这样跨域 API 请求（如 DMM 的 api.video.dmm.co.jp）从真实站点页面内发出时，
    /// 浏览器自动携带正确的 Origin，服务器按正常 CORS 放行。
    /// </summary>
    private static string PageAuthorityFor(RelayRequest request)
    {
        var fallback = request.Uri.GetLeftPart(UriPartial.Authority);
        if (request.Headers is null) return fallback;
        foreach (var key in new[] { "Origin", "Referer" })
        {
            if (request.Headers.TryGetValue(key, out var value) &&
                !string.IsNullOrWhiteSpace(value) &&
                Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
                parsed.Scheme is "http" or "https")
            {
                return parsed.GetLeftPart(UriPartial.Authority);
            }
        }
        return fallback;
    }

    private void TrimCache()
    {
        if (_cache.Count <= 256) return;
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in _cache)
        {
            if (pair.Value.Expires <= now) _cache.TryRemove(pair.Key, out _);
        }
        // 仍然过多时按到期时间淘汰最旧的若干项。
        if (_cache.Count <= 256) return;
        foreach (var key in _cache.OrderBy(p => p.Value.Expires).Take(_cache.Count - 256).Select(p => p.Key).ToArray())
        {
            _cache.TryRemove(key, out _);
        }
    }

    // ── 请求执行 ────────────────────────────────────────────────────────────────

    private async Task<RelayResponse?> SendAsync(CdpPage page, RelayRequest request, CancellationToken ct)
    {
        var spec = JsonSerializer.Serialize(new
        {
            url = request.Uri.AbsoluteUri,
            method = request.Method,
            headers = request.Headers,
            body = request.Body is { Length: > 0 } ? Convert.ToBase64String(request.Body) : null,
        });
        var script = """
            (async () => {
              const spec = %SPEC%;
              const init = { method: spec.method, credentials: 'include', cache: 'no-store', redirect: 'follow' };
              if (spec.headers) init.headers = spec.headers;
              if (spec.body) {
                const bin = Uint8Array.from(atob(spec.body), c => c.charCodeAt(0));
                init.body = bin;
              }
              try {
                const r = await fetch(spec.url, init);
                const buf = new Uint8Array(await r.arrayBuffer());
                let s = '';
                for (let i = 0; i < buf.length; i += 0x8000) s += String.fromCharCode.apply(null, buf.subarray(i, i + 0x8000));
                return JSON.stringify({ ok: true, status: r.status, url: r.url, headers: [...r.headers], body: btoa(s) });
              } catch (e) {
                return JSON.stringify({ ok: false, error: String(e && e.message || e) });
              }
            })()
            """.Replace("%SPEC%", spec);

        string raw;
        try { raw = await page.EvaluateAsync(script, true, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            StatusText = "请求失败：" + ex.Message;
            return null;
        }

        if (!TryParseEnvelope(raw, out var ok, out var status, out var url, out var headers, out var body, out var error)) return null;
        if (ok)
        {
            LogDiag($"请求完成 → HTTP {status}（{body.Length} 字节）");
            var response = new RelayResponse(status, "", headers, body, new Uri(url.Length > 0 ? url : request.Uri.AbsoluteUri));
            // Cloudflare 有时只挑战页面内 fetch（403/503 挑战页），而同一 URL 的顶层导航能正常通过（例如 91porn）；
            // GET 无 body 且拿到挑战页时改用顶层导航取正文。
            if (request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
                request.Body is not { Length: > 0 } &&
                IsChallengeResponse(response))
            {
                LogDiag("页面内请求被挑战页拦截，改用顶层导航重试");
                var navigated = await NavigateFetchAsync(page, request, ct);
                if (navigated is not null && !IsChallengeResponse(navigated)) return navigated;
            }
            return response;
        }

        // 页面内 fetch 受 CORS 限制；GET 请求改用顶层导航再读文本，可完全绕开 CORS。
        if (request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase) && error.Contains("fetch", StringComparison.OrdinalIgnoreCase))
        {
            return await NavigateFetchAsync(page, request, ct);
        }
        StatusText = "页面内请求被拒绝：" + error;
        LogDiag("页面内请求被拒绝：" + error);
        return null;
    }

    private async Task<RelayResponse?> NavigateFetchAsync(CdpPage page, RelayRequest request, CancellationToken ct)
    {
        await page.NavigateAsync(request.Uri.AbsoluteUri, _options.NavigateTimeout, ct);
        var html = await page.EvaluateAsync(
            "document.documentElement ? document.documentElement.outerHTML : (document.body ? document.body.innerHTML : '')", false, ct);
        var response = new RelayResponse(200, "", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["content-type"] = "text/html; charset=utf-8",
        }, Encoding.UTF8.GetBytes(html), request.Uri);
        return response;
    }

    private static readonly System.Text.RegularExpressions.Regex ChallengeHtmlPattern = new(
        @"(?:window\.)?_cf_chl_opt\s*=|<form\b[^>]*\bid=[""']challenge-form[""']|<title>\s*(?:Just a moment|Attention Required)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static bool IsChallengeResponse(RelayResponse response)
    {
        if (response.Headers.TryGetValue("cf-mitigated", out var mitigated) &&
            mitigated.Contains("challenge", StringComparison.OrdinalIgnoreCase)) return true;
        if (response.Status is not (200 or 403 or 429 or 503)) return false;
        if (response.Headers.TryGetValue("content-type", out var contentType) &&
            contentType.IndexOf("html", StringComparison.OrdinalIgnoreCase) < 0) return false;
        var length = Math.Min(response.Body.Length, 65536);
        if (length == 0) return false;
        var prefix = Encoding.UTF8.GetString(response.Body, 0, length);
        return ChallengeHtmlPattern.IsMatch(prefix);
    }

    private static bool TryParseEnvelope(string raw, out bool ok, out int status, out string url,
        out Dictionary<string, string> headers, out byte[] body, out string error)
    {
        ok = false; status = 0; url = ""; error = ""; body = []; headers = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            var node = JsonNode.Parse(raw) as JsonObject;
            if (node is null) return false;
            ok = node["ok"]?.GetValue<bool>() ?? false;
            error = node["error"]?.GetValue<string>() ?? "";
            if (!ok) return true;
            status = node["status"]?.GetValue<int>() ?? 0;
            url = node["url"]?.GetValue<string>() ?? "";
            body = Convert.FromBase64String(node["body"]?.GetValue<string>() ?? "");
            if (node["headers"] is JsonArray pairs)
            {
                foreach (var pair in pairs)
                {
                    if (pair is JsonArray { Count: 2 } kv)
                    {
                        var name = kv[0]?.GetValue<string>() ?? "";
                        var value = kv[1]?.GetValue<string>() ?? "";
                        if (name.Length > 0) headers[name] = headers.TryGetValue(name, out var existing) ? existing + ", " + value : value;
                    }
                }
            }
            return true;
        }
        catch (JsonException) { return false; }
        catch (FormatException) { return false; }
    }

    // ── 页面与门禁 ──────────────────────────────────────────────────────────────

    private async Task<CdpPage> GetPageAsync(string authority, RelayGate? gate, CancellationToken ct)
    {
        if (_pages.TryGetValue(authority, out var existing) && existing.Ready && existing.MatchesGate(gate)) return existing;

        await _pageGate.WaitAsync(ct);
        try
        {
            if (_pages.TryGetValue(authority, out existing) && existing.Ready && existing.MatchesGate(gate)) return existing;

            await EnsureBrowserAsync(ct);
            if (_pages.Count >= _options.MaxPages)
            {
                // 关闭最久未使用的页面。
                var stale = _pages.OrderBy(p => p.Value.LastUsedUtc).First();
                _pages.TryRemove(stale.Key, out _);
                await stale.Value.CloseAsync(CancellationToken.None);
            }

            var page = await _connection!.CreatePageAsync(ct);
            _pages[authority] = page;
            await page.PrepareAsync(authority + "/", gate, gate?.Timeout ?? TimeSpan.FromSeconds(30), ct,
                waitForManualAgeGate: _options.Visible);
            LogDiag("页面就绪：" + authority);
            return page;
        }
        finally { _pageGate.Release(); }
    }

    private async Task EnsureBrowserAsync(CancellationToken ct)
    {
        if (IsRunning) return;
        await _startGate.WaitAsync(ct);
        try
        {
            if (IsRunning) return;

            // 旧 Chrome 进程还活着但 CDP 连接已断开（或上次启动残留）：先整树结束。否则新 Chrome
            // 会因 profile 被占用而触发单例交接（exit=0）后立即退出，WaitForEndpointAsync 随即报
            // "Chrome 启动后立即退出"，导致浏览器旁路周期性不可用。
            if (_process is { HasExited: false }) KillQuietly(_process);
            _process = null;
            _connection = null;

            var chrome = FindChrome(_options.ChromePath)
                ?? throw new InvalidOperationException("未找到 Brave / Chrome / Edge，无法使用浏览器旁路");

            _profileDirectory = string.IsNullOrWhiteSpace(_options.ProfileDirectory)
                ? DefaultProfileDirectory()
                : _options.ProfileDirectory;
            _diagProfileOverride = _profileDirectory;
            Directory.CreateDirectory(_profileDirectory);
            EnsureProfileMarker(_profileDirectory);
            KillStaleChrome(_profileDirectory);
            // 后台旁路与正常交互窗口保留独立 profile 的 Cookie 和运行期间的历史，退出时由
            // ClearProfileCache 统一清理缓存和历史。只有明确选择无痕的交互窗口才在启动前清掉
            // 该 profile 可能遗留的历史并以 --incognito 启动，避免暴露上一次正常会话的记录。
            if (_options.Incognito) DeleteHistoryFiles(_profileDirectory);

            // Brave（Chromium 159）不再写 DevToolsActivePort 文件，改用显式随机空闲端口，
            // 之后轮询 /json/version 拿 webSocketDebuggerUrl；Chrome / Edge 同样兼容。
            var debugPort = GetFreePort();

            var arguments = new List<string>
            {
                "--remote-debugging-port=" + debugPort,
                "--user-data-dir=" + _profileDirectory,
                "--no-first-run",
                "--no-default-browser-check",
                "--disable-blink-features=AutomationControlled",
                "--disable-features=Translate,MediaRouter,OptimizationHints",
                "--disable-background-timer-throttling",
                "--disable-renderer-backgrounding",
                "--disable-backgrounding-occluded-windows",
                "--disable-crash-reporter",
                "--disable-breakpad",
                "--disable-gpu",
                "--mute-audio",
                "--lang=zh-CN",
                "--window-size=1280,900",
            };
            if (_options.Incognito) arguments.Add("--incognito");
            if (_options.Headless) arguments.Add("--headless=new");
            else if (_options.Visible) { /* 登录等交互场景：保留默认位置，窗口可见 */ }
            else
            {
                arguments.Add("--window-position=-32000,-32000");
                arguments.Add("--start-minimized");
            }
            arguments.Add("about:blank");

            // Chrome 的 crashpad 处理器以 CREATEPROCESS_BREAKAWAY_FROM_JOB 启动；宿主进程若被放在
            // 不允许 breakaway 的 Job Object 里，且 stdio 是匿名管道时，处理器创建会失败，Chrome 随即
            // 退出。某些启动器下只返回 exit=1 而没有 stderr，不能只凭 crashpad 文案判断。
            // 因此直接启动若在探测窗口内退出，无论是否拿到日志，都改用 cmd + 文件重定向重启。
            if (_options.PreferShellRedirection)
            {
                _process = StartChromeViaCommandLine(chrome, arguments, _profileDirectory);
                StatusText = "已用兼容模式启动";
            }
            else
            {
                _process = StartChrome(chrome, arguments);
                AttachLog(_process);
                if (await ExitsQuicklyAsync(_process, TimeSpan.FromSeconds(2.5)))
                {
                    LogDiag("直接用匿名管道启动 Chrome 后退出，改用文件重定向重试：" + RecentProcessLog());
                    KillQuietly(_process);
                    lock (_processLog) _processLog.Clear();
                    _process = StartChromeViaCommandLine(chrome, arguments, _profileDirectory);
                    StatusText = "已用兼容模式启动";
                }
            }
            WriteChromePidMarker(_profileDirectory, _process);
            var endpoint = await WaitForEndpointAsync(debugPort, ct);
            _connection = await ConnectWithRetryAsync(endpoint, ct);
            StatusText = "已启动";
            LogDiag("浏览器已启动并连接 CDP：" + endpoint);
        }
        finally { _startGate.Release(); }
    }

    private static Process StartChrome(string chrome, List<string> arguments)
    {
        var direct = new ProcessStartInfo(chrome)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var argument in arguments) direct.ArgumentList.Add(argument);
        return Process.Start(direct) ?? throw new InvalidOperationException("无法启动 Chrome");
    }

    /// <summary>
    /// 兜底路径：由 cmd 执行 Chrome，并把 stdout/stderr 重定向到 profile 目录里的日志文件。
    /// 返回的是 cmd 进程；<see cref="ShutdownAsync"/> 用整棵进程树结束 Chrome。
    /// </summary>
    private static Process StartChromeViaCommandLine(string chrome, List<string> arguments, string profileDirectory)
    {
        var logPath = Path.Combine(profileDirectory, "chrome-relay.log");
        // cmd /s /c 会把首尾引号成对剥掉，所以整条命令要再包一层引号；重定向必须写在同一条命令行里。
        // Quote paths even when they contain no spaces. CMD expands percent signs
        // inside quotes, so reject them in this compatibility mode.
        var inner = QuoteArgument(chrome) + " " + string.Join(' ', arguments.Select(QuoteArgument))
            + " 1>" + QuoteArgument(logPath) + " 2>&1";
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            Arguments = "/d /s /c \"" + inner + "\"",
        };
        return Process.Start(info) ?? throw new InvalidOperationException("无法启动 Chrome（兼容模式）");
    }

    private static string QuoteArgument(string argument)
    {
        if (argument.Contains('"') || argument.Contains('%'))
            throw new InvalidOperationException("浏览器路径包含兼容启动模式不支持的字符");
        var trailingSlashes = argument.Length - argument.TrimEnd('\\').Length;
        return "\"" + argument + new string('\\', trailingSlashes) + "\"";
    }

    /// <summary>
    /// 诊断日志：在 profile 目录放置 relay-debug.flag 后，把启动、门禁与请求的关键节点
    /// 追加写入 relay-diag.log，用于离线定位 relay 失败原因（生产环境不放置 flag 即无开销）。
    /// </summary>
    private void LogDiag(string message) => LogDiagTo(_profileDirectory, message);

    private static string _diagProfileOverride = "";

    internal static void LogDiagTo(string profile, string message)
    {
        try
        {
            var dir = string.IsNullOrEmpty(profile) ? _diagProfileOverride : profile;
            if (dir.Length == 0) return;
            if (!File.Exists(Path.Combine(dir, "relay-debug.flag"))) return;
            File.AppendAllText(Path.Combine(dir, "relay-diag.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch { }
    }

    private static void RecordBrowserGateOutcome(string host, string outcome)
    {
        if (string.IsNullOrEmpty(host)) return;
        AppLog.Instance.Record(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["event"] = "browser",
            ["host"] = host,
            ["stage"] = "verify",
            ["outcome"] = outcome,
        });
    }

    private static async Task<bool> ExitsQuicklyAsync(Process process, TimeSpan window)
    {
        try
        {
            using var cts = new CancellationTokenSource(window);
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) { return false; }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void KillQuietly(Process? process)
    {
        try { if (process is { HasExited: false }) process.Kill(entireProcessTree: true); } catch { }
    }

    /// <summary>
    /// 从 Chrome 118 起，若 profile 目录里带 Google API 登录信息且不是默认目录，会在首次运行弹窗；
    /// 写入 Local State 可避免交互提示。
    /// </summary>
    private static void EnsureProfileMarker(string directory)
    {
        var localState = Path.Combine(directory, "Local State");
        if (File.Exists(localState)) return;
        try
        {
            File.WriteAllText(localState, """{"user_experience_metrics":{"reporting_enabled":false},"browser":{"has_seen_welcome_page":true}}""");
        }
        catch { }
    }

    /// <summary>
    /// 应用被强杀时 relay 的 Chrome 会残留（孤儿进程仍占着 profile 锁），下次启动新 Chrome 会触发
    /// 单例交接（exit=0）后立即退出，旁路随即失效。这里用 pid 标记文件 + 启动时间校验，精确清掉
    /// 上一次残留的 relay Chrome / cmd 包装进程（整棵进程树），避免误伤用户的日常 Chrome。
    /// </summary>
    private static void KillStaleChrome(string profileDirectory)
    {
        var marker = Path.Combine(profileDirectory, "relay-chrome.pid");
        try
        {
            if (!File.Exists(marker)) return;
            var parts = (File.ReadAllText(marker) ?? "").Trim().Split('|');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var pid) || !long.TryParse(parts[1], out var ticks))
                return;
            using var p = Process.GetProcessById(pid);
            var name = p.ProcessName;
            if (!name.Equals("chrome", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("msedge", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("brave", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("cmd", StringComparison.OrdinalIgnoreCase))
                return;
            if (p.StartTime.Ticks != ticks) return;
            p.Kill(entireProcessTree: true);
            try { p.WaitForExit(3000); } catch { }
        }
        catch { }
        finally { TryDelete(marker); }
    }

    private static void WriteChromePidMarker(string profileDirectory, Process process)
    {
        try
        {
            File.WriteAllText(Path.Combine(profileDirectory, "relay-chrome.pid"),
                process.Id + "|" + process.StartTime.Ticks);
        }
        catch { }
    }

    /// <summary>
    /// 随应用数据目录独立存放，避免便携版与安装版争用同一个 Chrome profile；应用数据目录
    /// 默认落在 %LOCALAPPDATA%，避开 OneDrive 同步目录与非 ASCII 路径。
    /// </summary>
    private static string DefaultProfileDirectory()
    {
        return Path.Combine(AppPaths.DataRoot, "relay-profile");
    }

    private async Task<string> WaitForEndpointAsync(int port, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_process is { HasExited: true })
            {
                throw new InvalidOperationException(
                    $"浏览器启动后立即退出（exit={_process.ExitCode}；日志={RecentProcessLog()}）");
            }
            try
            {
                var json = await http.GetStringAsync($"http://127.0.0.1:{port}/json/version", ct);
                using var doc = JsonDocument.Parse(json);
                var ws = doc.RootElement.GetProperty("webSocketDebuggerUrl").GetString();
                if (!string.IsNullOrWhiteSpace(ws)) return ws;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException) { }
            await Task.Delay(100, ct);
        }
        throw new TimeoutException($"浏览器未在 30 秒内开放调试端口（日志={RecentProcessLog()}）");
    }

    /// <summary>取一个本机回环空闲 TCP 端口，供 --remote-debugging-port 显式绑定。</summary>
    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    /// <summary>
    /// Chrome 会先写 DevToolsActivePort 再完成监听，直接连会撞上竞态；这里带退避重试，
    /// 同时盯着子进程，一旦退出立刻带着它的 stderr 说明原因。
    /// </summary>
    private async Task<CdpConnection> ConnectWithRetryAsync(string endpoint, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        Exception? last = null;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_process is { HasExited: true })
            {
                throw new InvalidOperationException(
                    $"Chrome 已退出（exit={_process.ExitCode}；日志={RecentProcessLog()}）", last);
            }
            try { return await CdpConnection.ConnectAsync(endpoint, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { last = ex; }
            await Task.Delay(300, ct);
        }
        throw new TimeoutException($"CDP 端点 {endpoint} 在 20 秒内不可连接：{last?.Message}", last);
    }

    private void AttachLog(Process process)
    {
        if (process.StartInfo.RedirectStandardError) DrainOutput(process.StandardError, "stderr");
        if (process.StartInfo.RedirectStandardOutput) DrainOutput(process.StandardOutput, "stdout");
    }

    private void DrainOutput(StreamReader reader, string channel)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    lock (_processLog)
                    {
                        _processLog.Enqueue(channel + ": " + line);
                        while (_processLog.Count > 40) _processLog.Dequeue();
                    }
                }
            }
            catch { }
        });
    }

    private string RecentProcessLog()
    {
        lock (_processLog) return _processLog.Count == 0 ? "(无输出)" : string.Join(" | ", _processLog.TakeLast(6));
    }

    public async Task ShutdownAsync()
    {
        foreach (var page in _pages.Values) await page.CloseAsync(CancellationToken.None);
        _pages.Clear();
        _cache.Clear();
        if (_connection is not null) { await _connection.DisposeAsync(); _connection = null; }
        if (_process is { HasExited: false })
        {
            try { _process.Kill(entireProcessTree: true); } catch { }
            try { await _process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token); } catch { }
        }
        _process?.Dispose();
        _process = null;
        StatusText = "已停止";
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await ShutdownAsync();
        Instances.TryRemove(this, out _);
        _startGate.Dispose();
        _pageGate.Dispose();
    }

    /// <summary>关闭本进程创建的全部浏览器旁路实例（应用退出时调用）。单个实例失败不影响其他实例。</summary>
    public static async Task ShutdownAllAsync()
    {
        foreach (var relay in Instances.Keys.ToArray())
        {
            try { await relay.ShutdownAsync(); }
            catch { }
        }
    }

    /// <summary>登记登录回退的 WebView2 profile，供退出时清理缓存和浏览历史。</summary>
    public static void RegisterInteractiveWebViewProfile(string? profileDirectory)
    {
        if (string.IsNullOrWhiteSpace(profileDirectory)) return;
        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profileDirectory));
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppPaths.WebViewProfilesDir)) + Path.DirectorySeparatorChar;
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                InteractiveWebViewProfiles.TryAdd(full, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    private static IEnumerable<string> ProfileDataDirectories(string profileDirectory)
    {
        yield return profileDirectory;
        yield return Path.Combine(profileDirectory, "Default");
    }

    private static bool TryDeleteProfileEntry(string path)
    {
        // 浏览器退出后，历史数据库和缓存目录可能还被后台子进程或安全软件短暂占用。
        // 缺失视为已清理；占用时稍等重试，最终仍无法移除则返回失败，不能假报清理完成。
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
                return true;
            }
            catch (DirectoryNotFoundException) { return true; }
            catch (FileNotFoundException) { return true; }
            catch (IOException) when (attempt < 9) { }
            catch (UnauthorizedAccessException) when (attempt < 9) { }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            Thread.Sleep(150);
        }
        return false;
    }

    private static int DeleteHistoryFiles(string profileDirectory)
    {
        string[] historyEntries =
        [
            "History", "History-journal", "History-wal", "History-shm", "History Provider Cache",
            "Visited Links", "Visited Links-journal", "Top Sites", "Top Sites-journal",
            "Current Session", "Current Tabs", "Last Session", "Last Tabs", "Sessions",
            "Sessions_Encrypted", "EdgeSessions", "Session Storage",
            "Shortcuts", "Shortcuts-journal", "Shortcuts-wal", "Shortcuts-shm",
            "Favicons", "Favicons-journal", "Favicons-wal", "Favicons-shm",
            "Network Action Predictor", "Network Action Predictor-journal",
            "JumpListIconsMostVisited", "JumpListIconsRecentClosed",
        ];
        var failures = 0;
        foreach (var directory in ProfileDataDirectories(profileDirectory))
            foreach (var name in historyEntries)
                if (!TryDeleteProfileEntry(Path.Combine(directory, name))) failures++;
        return failures;
    }

    /// <summary>
    /// 清除旁路浏览器与登录回退 WebView2 的磁盘缓存和浏览历史；保留 Cookie、Local Storage
    /// 等登录态，下次启动重新缓存。
    /// </summary>
    /// <returns>仍然无法移除的历史项或缓存目录数量；0 表示清理完成。</returns>
    public static int ClearProfileCache()
    {
        return ClearProfileCacheCore(DefaultProfileDirectory(), InteractiveWebViewProfiles.Keys, DiscoverOwnedWebViewProfiles());
    }

    private static int ClearProfileCacheCore(string root, IEnumerable<string> interactiveProfiles)
    {
        return ClearProfileCacheCore(root, interactiveProfiles, DiscoverOwnedWebViewProfiles());
    }

    /// <summary>
    /// 列出应用自有 WebView2 数据目录中需要清理的档案。共享环境根目录连同其 Default 档案
    /// 由 ProfileDataDirectories 一并覆盖；登录/验证使用的具名档案在上次运行后仍可能留有历史，
    /// 因此除本进程登记表外还要扫描磁盘。只清理历史、缓存和会话，不动 Cookie、Local Storage 等登录态。
    /// </summary>
    private static List<string> DiscoverOwnedWebViewProfiles()
    {
        var profiles = new List<string>();
        string environmentRoot;
        try { environmentRoot = Path.Combine(Path.GetFullPath(AppPaths.WebViewProfilesDir), "EBWebView"); }
        catch { return profiles; }
        if (!Directory.Exists(environmentRoot)) return profiles;

        profiles.Add(environmentRoot);
        string[] children;
        try { children = Directory.GetDirectories(environmentRoot); }
        catch { return profiles; }
        foreach (var child in children)
        {
            var name = Path.GetFileName(child);
            if (name.StartsWith("WV2Profile_login_", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("WV2Profile_review_", StringComparison.OrdinalIgnoreCase))
                profiles.Add(child);
        }
        return profiles;
    }

    private static int ClearProfileCacheCore(string root, IEnumerable<string> interactiveProfiles, IEnumerable<string> ownedWebViewProfiles)
    {
        string[] cacheDirectories =
        [
            "Cache", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache",
            "Service Worker", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache",
            "GraphiteDawnCache", "GPUPersistentCache",
            "Shared Dictionary", "adblock_cache", "AutofillAiModelCache",
            "optimization_guide_hint_cache_store", "Media Cache",
        ];
        var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root, Path.Combine(root, "login") };
        foreach (var tracked in interactiveProfiles) profiles.Add(tracked);
        foreach (var owned in ownedWebViewProfiles) profiles.Add(owned);
        var failures = 0;
        foreach (var profile in profiles)
        {
            failures += DeleteHistoryFiles(profile);
            foreach (var directory in ProfileDataDirectories(profile))
            foreach (var name in cacheDirectories)
            {
                if (!TryDeleteProfileEntry(Path.Combine(directory, name))) failures++;
            }
        }
        return failures;
    }

    // ── 单个页面 ────────────────────────────────────────────────────────────────

    internal sealed class CdpPage
    {
        private readonly CdpConnection _connection;
        private readonly string _sessionId;
        private readonly string _targetId;
        private RelayGate? _appliedGate;
        private bool _gateVerified;

        public CdpPage(CdpConnection connection, string sessionId, string targetId)
        {
            _connection = connection;
            _sessionId = sessionId;
            _targetId = targetId;
        }

        public DateTimeOffset LastUsedUtc { get; private set; } = DateTimeOffset.UtcNow;
        public bool Ready { get; private set; }
        public string SessionId => _sessionId;

        public bool MatchesGate(RelayGate? gate)
        {
            if (!_gateVerified) return false;
            if (gate is null) return true;
            if (_appliedGate is null) return false;
            return _appliedGate.ClickSelector == gate.ClickSelector &&
                   _appliedGate.ReadySelector == gate.ReadySelector &&
                   string.Join('\u0001', _appliedGate.RequiredCookies ?? []) == string.Join('\u0001', gate.RequiredCookies ?? []);
        }

        public async Task PrepareAsync(string url, RelayGate? gate, TimeSpan timeout, CancellationToken ct,
            bool waitForManualAgeGate = false)
        {
            Ready = false;
            _gateVerified = false;
            _appliedGate = null;
            await _connection.SendAsync(_sessionId, "Page.enable", null, CancellationToken.None).ConfigureAwait(false);
            await _connection.SendAsync(_sessionId, "Network.enable", null, CancellationToken.None).ConfigureAwait(false);
            await NavigateAsync(url, timeout, ct);
            Uri.TryCreate(url, UriKind.Absolute, out var pageUri);
            await PassGateAsync(gate, timeout, ct, waitForManualAgeGate, pageUri?.IdnHost ?? string.Empty);
            _appliedGate = gate;
            _gateVerified = true;
            Ready = true;
            LastUsedUtc = DateTimeOffset.UtcNow;
        }

        public async Task NavigateAsync(string url, TimeSpan timeout, CancellationToken ct)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            await _connection.SendAsync(_sessionId, "Page.navigate", new JsonObject { ["url"] = url }, cts.Token).ConfigureAwait(false);
            // 等文档可交互，再给脚本留出重定向时间。
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                cts.Token.ThrowIfCancellationRequested();
                var state = await EvaluateAsync("document.readyState", false, cts.Token).ConfigureAwait(false);
                if (state == "complete") return;
                await Task.Delay(120, cts.Token).ConfigureAwait(false);
            }
        }

        private async Task PassGateAsync(RelayGate? gate, TimeSpan timeout, CancellationToken ct,
            bool waitForManualAgeGate, string host)
        {
            var deadline = DateTime.UtcNow + (gate?.Timeout ?? timeout);
            var iteration = 0;
            var ageGateObserved = false;
            var automaticAgeClicks = 0;
            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                iteration++;
                var hasDeclarativeGate = gate is not null &&
                    (gate.GateSelector is { Length: > 0 } || gate.ClickSelector is { Length: > 0 } ||
                     gate.ReadySelector is { Length: > 0 } || gate.RequiredCookies is { Count: > 0 });
                if (!hasDeclarativeGate)
                {
                    var ageGate = await DetectGenericAgeGateAsync(ct).ConfigureAwait(false);
                    if (ageGate.Present)
                    {
                        if (!ageGateObserved) RecordBrowserGateOutcome(host, "hit");
                        ageGateObserved = true;
                        if (AppSettings.Instance.AdultConfirmed && automaticAgeClicks < 2 && ageGate.ClickSelector is { Length: > 0 })
                        {
                            if (ageGate.CheckSelector is { Length: > 0 } checkSelector)
                            {
                                var checkedState = await EvaluateAsync(
                                    $"(() => {{ const el = document.querySelector({JsonSerializer.Serialize(checkSelector)}); return el ? String(!!el.checked) : 'missing'; }})()",
                                    false, ct).ConfigureAwait(false);
                                if (checkedState == "false") await ClickGateAsync(checkSelector, ct).ConfigureAwait(false);
                            }
                            await ClickGateAsync(ageGate.ClickSelector, ct).ConfigureAwait(false);
                            automaticAgeClicks++;
                            RecordBrowserGateOutcome(host, "started");
                            await Task.Delay(400, ct).ConfigureAwait(false);
                            continue;
                        }
                        if (!waitForManualAgeGate) return;
                        RecordBrowserGateOutcome(host, "waiting");
                        await Task.Delay(400, ct).ConfigureAwait(false);
                        continue;
                    }
                    if (ageGateObserved)
                    {
                        RecordBrowserGateOutcome(host, "success");
                        return;
                    }
                }
                var gateShown = gate?.GateSelector is { Length: > 0 } gateSelector &&
                                await EvaluateAsync(
                                    $"!!document.querySelector({JsonSerializer.Serialize(gateSelector)})", false, ct).ConfigureAwait(false) == "true";
                var challenge = await ChallengeStateAsync(ct).ConfigureAwait(false);
                // 静态 WAF/CloudFront 拦截页不会被任何点击解除：立即失败，不要空等门禁超时。
                if (challenge == 2) throw new InvalidOperationException("站点已被防护系统拦截（WAF/CloudFront）");
                if (challenge == 1 || gateShown)
                {
                    // Cloudflare 托管挑战可能自动放行，也可能需要点击验证框。
                    if (gate?.ClickSelector is { Length: > 0 })
                        await ClickGateAsync(gate.ClickSelector, ct).ConfigureAwait(false);
                    await Task.Delay(400, ct).ConfigureAwait(false);
                    continue;
                }

                if (gate is not null)
                {
                    var ready = gate.ReadySelector is { Length: > 0 };
                    var readyPresent = !ready || await EvaluateAsync(
                        $"!!document.querySelector({JsonSerializer.Serialize(gate.ReadySelector)})", false, ct).ConfigureAwait(false) == "true";
                    if (gate.RequiredCookies is { Count: > 0 } required)
                    {
                        var cookies = await CookieNamesAsync(ct).ConfigureAwait(false);
                        if (!required.All(cookies.Contains))
                        {
                            // 门禁已消失且页面主体已就绪时，不再为确认 Cookie 空等（年龄确认仅在首次访问显示）。
                            if (ready && readyPresent) return;
                            // 每轮都重新点击：部分年龄确认需要多次点击或稍晚才渲染按钮。
                            if (gate.ClickSelector is { Length: > 0 })
                                await ClickGateAsync(gate.ClickSelector, ct).ConfigureAwait(false);
                            if (iteration % 10 == 1)
                                LogDiagTo("", $"门禁等待中（第 {iteration} 轮，缺 cookie：{string.Join(",", required.Where(c => !cookies.Contains(c)))}）");
                            await Task.Delay(350, ct).ConfigureAwait(false);
                            continue;
                        }
                    }
                    if (ready && !readyPresent)
                    {
                        if (gate.ClickSelector is { Length: > 0 })
                            await ClickGateAsync(gate.ClickSelector, ct).ConfigureAwait(false);
                        await Task.Delay(350, ct).ConfigureAwait(false);
                        continue;
                    }
                }
                return;
            }
            if (ageGateObserved && waitForManualAgeGate)
            {
                RecordBrowserGateOutcome(host, "failure");
                throw new TimeoutException("年龄门禁操作超时");
            }
            // 门禁等待超时：不再抛错放弃，改为直接尝试请求——多数站点的年龄确认是前端模态，
            // 页面本身可能已经可用；真正被拦截的站点由请求结果兜底。
            LogDiagTo("", "门禁等待超时（" + timeout.TotalSeconds + "s），直接尝试请求");
        }

        private sealed record GenericAgeGate(bool Present, string? CheckSelector, string? ClickSelector);

        private async Task<GenericAgeGate> DetectGenericAgeGateAsync(CancellationToken ct)
        {
            const string script = """
                (() => {
                  const visible = el => {
                    const r = el.getBoundingClientRect(), s = getComputedStyle(el);
                    return r.width > 1 && r.height > 1 && s.display !== 'none' && s.visibility !== 'hidden' && Number(s.opacity) > 0;
                  };
                  const age = /(?:age\s*(?:verification|confirmation|check|gate)|confirm(?:ation)?\s+(?:your\s+)?age|verify\s+(?:your\s+)?age|adult\s+(?:content|site|website)|adults?\s+only|18\s*(?:\+|years?\s+old|or\s+older|and\s+over)|over\s+18|must\s+be\s+(?:at\s+least\s+)?18|年满\s*18|确认年龄|已满\s*18|18岁以上|18歳以上|18세 이상|mayores?\s+de\s+18|мне\s+есть\s+18)/i;
                  const strongAge = /(?:age\s*(?:verification|confirmation|check|gate)|confirm(?:ation)?\s+(?:your\s+)?age|verify\s+(?:your\s+)?age|adult\s+(?:content|site|website)|adults?\s+only|18\s*(?:\+|years?\s+old|or\s+older|and\s+over)|over\s+18|must\s+be\s+(?:at\s+least\s+)?18|年满\s*18|确认年龄|已满\s*18|18岁以上|18歳以上|18세 이상)/i;
                  const quote = value => String(value).replace(/\\/g, '\\\\').replace(/"/g, '\\"');
                  const unique = selector => { try { return document.querySelectorAll(selector).length === 1; } catch { return false; } };
                  const selectorFor = el => {
                    if (el.id) {
                      const byId = '#' + CSS.escape(el.id);
                      if (unique(byId)) return byId;
                    }
                    for (const attr of ['data-testid', 'name', 'aria-label', 'title']) {
                      const value = el.getAttribute(attr);
                      if (!value) continue;
                      const candidate = el.localName + '[' + attr + '="' + quote(value) + '"]';
                      if (unique(candidate)) return candidate;
                    }
                    const parts = [];
                    for (let node = el; node && node.nodeType === 1 && node !== document.documentElement; node = node.parentElement) {
                      let part = node.localName;
                      if (node.parentElement) {
                        const peers = [...node.parentElement.children].filter(x => x.localName === node.localName);
                        if (peers.length > 1) part += ':nth-of-type(' + (peers.indexOf(node) + 1) + ')';
                      }
                      if (node.id) { parts.unshift('#' + CSS.escape(node.id)); break; }
                      parts.unshift(part);
                    }
                    const candidate = parts.join(' > ');
                    return unique(candidate) ? candidate : '';
                  };
                  const textOf = el => (el.getAttribute('aria-label') || el.title || el.innerText || el.textContent || '').replace(/\s+/g, ' ').trim();
                  const containers = [...document.querySelectorAll('dialog,[role="dialog"],[aria-modal="true"],form')].filter(visible);
                  const bodyText = (document.body?.innerText || '').slice(0, 2500);
                  if (!containers.length && strongAge.test(bodyText)) containers.push(document.body);
                  for (const box of containers) {
                    const context = (box.innerText || box.textContent || '').slice(0, 1800);
                    if (!age.test(context)) continue;
                    const controls = [...box.querySelectorAll('button,a,[role="button"],input[type="button"],input[type="submit"]')].filter(visible);
                    const exact = /^(?:yes[, ]+(?:i am|i['’]m)\s*(?:(?:over|older than)\s+)?(?:18|eighteen)(?:\s*(?:or older|and over))?|(?:i am|i['’]m)\s*(?:(?:over|older than)\s+)?(?:18|eighteen)(?:\s*(?:or older|and over))?|i am of legal age|enter(?: the)? (?:site|website)|proceed(?: to)? (?:the )?(?:site|website)|continue(?: to)? (?:the )?(?:site|website)|confirm age|agree and enter|accept and continue|我已满\s*18(?:岁)?|已满\s*18(?:岁)?|确认年龄|进入(?:网站|站点)|继续访问|18歳以上です|年齢を確認|18세 이상|성인입니다|tengo\s+18\s+años|soy\s+mayor\s+de\s+edad|мне\s+есть\s+18)$/i;
                    const generic = /^(?:continue|enter|yes|confirm|agree|ok)$/i;
                    const buttons = controls.filter(el => {
                      const label = textOf(el);
                      return exact.test(label) || (box !== document.body && generic.test(label) && strongAge.test(context));
                    });
                    const checkboxes = [...box.querySelectorAll('input[type="checkbox"]')].filter(visible).filter(el => {
                      const label = [el.closest('label')?.innerText || '', el.getAttribute('aria-label') || '', el.parentElement?.innerText || ''].join(' ');
                      return age.test(label);
                    });
                    if (buttons.length !== 1 && checkboxes.length !== 1) continue;
                    const check = checkboxes.length === 1 ? selectorFor(checkboxes[0]) : '';
                    const click = buttons.length === 1 ? selectorFor(buttons[0]) : '';
                    const gate = selectorFor(box);
                    return JSON.stringify({ present: true, check: check || null, click: click || null, gate: gate || null });
                  }
                  return JSON.stringify({ present: false });
                })()
                """;
            var raw = await EvaluateAsync(script, false, ct).ConfigureAwait(false);
            try
            {
                var json = JsonNode.Parse(raw) as JsonObject;
                return new GenericAgeGate(
                    json?["present"]?.GetValue<bool>() == true,
                    json?["check"]?.GetValue<string>(),
                    json?["click"]?.GetValue<string>());
            }
            catch (JsonException) { return new GenericAgeGate(false, null, null); }
        }

        /// <summary>返回 0=正常页面 1=浏览器挑战 2=静态 WAF 拦截（不可解除）。</summary>
        private async Task<int> ChallengeStateAsync(CancellationToken ct)
        {
            const string script = """
                (() => {
                  const title = document.title || '';
                  const body = document.body ? document.body.innerText.slice(0, 400) : '';
                  const waf = /request could not be satisfied|request blocked|error 1009|error 1010|error 1020|this website is using a security service/i;
                  if (waf.test(title) || waf.test(body)) return '2';
                  const cf = !!document.querySelector('#challenge-form, #challenge-running, .cf-browser-verification, #cf-please-wait');
                  const words = /just a moment|checking your browser|attention required|verify you are human|正在验证|请稍候|確認しています/i;
                  return (cf || words.test(title) || words.test(body)) ? '1' : '0';
                })()
                """;
            return await EvaluateAsync(script, false, ct).ConfigureAwait(false) switch { "2" => 2, "1" => 1, _ => 0 };
        }

        /// <summary>挑战页已消失且门禁选择器不再出现时，视为验证通过。</summary>
        public async Task<bool> IsGateClearedAsync(RelayGate? gate, CancellationToken ct)
        {
            if (await ChallengeStateAsync(ct).ConfigureAwait(false) != 0) return false;
            if (gate?.GateSelector is { Length: > 0 } gateSelector &&
                await EvaluateAsync($"!!document.querySelector({JsonSerializer.Serialize(gateSelector)})", false, ct).ConfigureAwait(false) == "true")
                return false;
            return true;
        }

        private async Task<HashSet<string>> CookieNamesAsync(CancellationToken ct)
        {
            var result = await _connection.SendAsync(_sessionId, "Network.getCookies",
                new JsonObject { ["urls"] = new JsonArray() }, ct).ConfigureAwait(false);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (result?["cookies"] is not JsonArray cookies) return names;
            foreach (var cookie in cookies)
            {
                if (cookie?["name"]?.GetValue<string>() is { Length: > 0 } name) names.Add(name);
            }
            return names;
        }

        /// <summary>按 url 过滤取 Cookie 原文（用于回灌源分区）。</summary>
        public async Task<JsonArray?> RawCookiesAsync(string url, CancellationToken ct)
        {
            try
            {
                var result = await _connection.SendAsync(_sessionId, "Network.getCookies",
                    new JsonObject { ["urls"] = new JsonArray(url) }, ct).ConfigureAwait(false);
                return result?["cookies"] as JsonArray;
            }
            catch { return null; }
        }

        /// <summary>用 CDP 输入域点击，产生 isTrusted 事件，年龄确认与 Turnstile 才会接受。</summary>
        public async Task<bool> TrustedClickAsync(string selector, CancellationToken ct)
        {
            var box = await EvaluateAsync($$"""
                (() => {
                  const el = document.querySelector({{JsonSerializer.Serialize(selector)}});
                  if (!el) return '';
                  el.scrollIntoView({ block: 'center', inline: 'center' });
                  const r = el.getBoundingClientRect();
                  if (r.width < 2 || r.height < 2) return '';
                  return JSON.stringify({ x: r.left + r.width / 2, y: r.top + r.height / 2 });
                })()
                """, false, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(box)) return false;
            double x, y;
            try
            {
                var node = JsonNode.Parse(box)!;
                x = node["x"]!.GetValue<double>();
                y = node["y"]!.GetValue<double>();
            }
            catch { return false; }

            var press = new JsonObject
            {
                ["type"] = "mousePressed", ["x"] = x, ["y"] = y, ["button"] = "left", ["clickCount"] = 1,
            };
            var release = new JsonObject
            {
                ["type"] = "mouseReleased", ["x"] = x, ["y"] = y, ["button"] = "left", ["clickCount"] = 1,
            };
            await _connection.SendAsync(_sessionId, "Input.dispatchMouseEvent", press, ct).ConfigureAwait(false);
            await Task.Delay(60, ct).ConfigureAwait(false);
            await _connection.SendAsync(_sessionId, "Input.dispatchMouseEvent", release, ct).ConfigureAwait(false);
            return true;
        }

        /// <summary>门禁点击：先可信点击（Turnstile 等需要 isTrusted），随后无条件补一次 JS click 兜底。
        /// 可信点击在窗口最小化/遮挡时坐标可能失效却返回成功（不报错），普通年龄确认按钮需 JS click 才能生效。</summary>
        public async Task ClickGateAsync(string selector, CancellationToken ct)
        {
            await TrustedClickAsync(selector, ct).ConfigureAwait(false);
            try
            {
                await EvaluateAsync(
                    $"(() => {{ const el = document.querySelector({JsonSerializer.Serialize(selector)}); if (el) el.click(); return 'ok'; }})()",
                    false, ct).ConfigureAwait(false);
            }
            catch { }
        }

        public async Task<string> EvaluateAsync(string expression, bool awaitPromise, CancellationToken ct)
        {
            LastUsedUtc = DateTimeOffset.UtcNow;
            var parameters = new JsonObject
            {
                ["expression"] = expression,
                ["returnByValue"] = true,
                ["awaitPromise"] = awaitPromise,
                ["userGesture"] = true,
            };
            var result = await _connection.SendAsync(_sessionId, "Runtime.evaluate", parameters, ct).ConfigureAwait(false);
            if (result?["exceptionDetails"] is JsonObject exception)
            {
                var message = exception["exception"]?["description"]?.GetValue<string>()
                    ?? exception["text"]?.GetValue<string>() ?? "脚本异常";
                throw new InvalidOperationException(message);
            }
            var value = result?["result"]?["value"];
            return value switch
            {
                null => "",
                JsonValue v when v.TryGetValue<string>(out var text) => text,
                JsonValue v => v.ToJsonString().Trim('"'),
                _ => value.ToJsonString(),
            };
        }

        public async Task CloseAsync(CancellationToken ct)
        {
            try { await _connection.SendAsync(_sessionId, "Page.close", null, ct).ConfigureAwait(false); } catch { }
        }
    }

    // ── CDP 传输 ────────────────────────────────────────────────────────────────

    internal sealed class CdpConnection : IAsyncDisposable
    {
        private readonly ClientWebSocket _socket;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject?>> _pending = new();
        private readonly SemaphoreSlim _sendGate = new(1, 1);
        private readonly CancellationTokenSource _lifetime = new();
        private Task? _receiveLoop;
        private int _nextId;

        private CdpConnection(ClientWebSocket socket) => _socket = socket;

        public bool IsOpen => _socket.State == WebSocketState.Open;

        /// <summary>CDP 事件回调（无 id 的消息）：(sessionId, method, params)。</summary>
        public event Action<string?, string, JsonObject?>? Event;

        public static async Task<CdpConnection> ConnectAsync(string endpoint, CancellationToken ct)
        {
            var socket = new ClientWebSocket();
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            try
            {
                await socket.ConnectAsync(new Uri(endpoint), ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                throw new InvalidOperationException($"CDP 连接失败（{endpoint}）：{ex.GetType().Name}: {ex.Message}", ex);
            }
            var connection = new CdpConnection(socket);
            connection._receiveLoop = Task.Run(connection.ReceiveLoopAsync);
            return connection;
        }

        public async Task<CdpPage> CreatePageAsync(CancellationToken ct)
        {
            var created = await SendAsync(null, "Target.createTarget", new JsonObject { ["url"] = "about:blank" }, ct).ConfigureAwait(false);
            var targetId = created?["targetId"]?.GetValue<string>()
                ?? throw new InvalidOperationException("无法创建浏览器标签页");
            var attached = await SendAsync(null, "Target.attachToTarget",
                new JsonObject { ["targetId"] = targetId, ["flatten"] = true }, ct).ConfigureAwait(false);
            var sessionId = attached?["sessionId"]?.GetValue<string>()
                ?? throw new InvalidOperationException("无法附加到浏览器标签页");
            return new CdpPage(this, sessionId, targetId);
        }

        public async Task<JsonObject?> SendAsync(string? sessionId, string method, JsonObject? parameters, CancellationToken ct)
        {
            if (!IsOpen) throw new InvalidOperationException("CDP 连接已关闭");
            var id = Interlocked.Increment(ref _nextId);
            var message = new JsonObject { ["id"] = id, ["method"] = method };
            if (parameters is not null) message["params"] = parameters;
            if (sessionId is not null) message["sessionId"] = sessionId;
            var payload = Encoding.UTF8.GetBytes(message.ToJsonString());

            var completion = new TaskCompletionSource<JsonObject?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = completion;
            try
            {
                await _sendGate.WaitAsync(ct).ConfigureAwait(false);
                try { await _socket.SendAsync(payload, WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
                finally { _sendGate.Release(); }

                return await completion.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            finally { _pending.TryRemove(id, out _); }
        }

        private async Task ReceiveLoopAsync()
        {
            var buffer = new byte[64 * 1024];
            var builder = new MemoryStream();
            try
            {
                while (_socket.State == WebSocketState.Open)
                {
                    builder.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), _lifetime.Token).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close) return;
                        builder.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    JsonNode? node;
                    try { node = JsonNode.Parse(builder.ToArray()); }
                    catch (JsonException) { continue; }
                    if (node is not JsonObject message) continue;
                    var id = message["id"]?.GetValue<int>();
                    if (id is null)
                    {
                        if (message["method"]?.GetValue<string>() is { Length: > 0 } method)
                        {
                            try
                            {
                                Event?.Invoke(message["sessionId"]?.GetValue<string>(), method,
                                    message["params"] as JsonObject);
                            }
                            catch { }
                        }
                        continue;
                    }
                    if (_pending.TryRemove(id.Value, out var completion))
                    {
                        if (message["error"] is JsonObject error)
                        {
                            completion.TrySetException(new InvalidOperationException(
                                error["message"]?.GetValue<string>() ?? "CDP 调用失败"));
                        }
                        else
                        {
                            completion.TrySetResult(message["result"] as JsonObject);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                var closed = new InvalidOperationException("CDP 连接已断开");
                foreach (var pair in _pending) pair.Value.TrySetException(closed);
                _pending.Clear();
            }
        }

        public async ValueTask DisposeAsync()
        {
            _lifetime.Cancel();
            try { if (_socket.State == WebSocketState.Open) await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).ConfigureAwait(false); }
            catch { }
            _socket.Dispose();
            try { if (_receiveLoop is not null) await _receiveLoop.ConfigureAwait(false); } catch { }
            _sendGate.Dispose();
            _lifetime.Dispose();
        }
    }
}
