using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Park.Core.Configuration;
using Park.Engine.Access;
using Park.Engine.Network;

namespace Park.Engine.Browser;

/// <summary>
/// Hidden real-browser fetcher used by sources that declare network.mode = "browser".
///
/// The sandboxed plugin runtime (WebViewJsEngine) can never load remote pages itself, so
/// browser-mode sources went through the native HTTP client with a plain browser
/// User-Agent and were rejected by Cloudflare / age gates (HTTP 403). This fetcher drives
/// a real (non-sandboxed) offscreen WebView2 with a persistent per-source profile, lets the
/// site run its own challenge JavaScript, returns the settled document HTML, and mirrors the
/// resulting clearance cookies into the source cookie store so the native HTTP client keeps
/// working for the same partition afterwards.
///
/// Read-only GET/HEAD only; playback / download URLs stay on the native path.
/// </summary>
public sealed class BrowserFetcher : IAsyncDisposable
{
    private static readonly TimeSpan NavigateTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan EvalTimeout = TimeSpan.FromSeconds(15);

    private CoreWebView2Environment? _env;
    private readonly string _sourceKey;
    private readonly IReadOnlyList<string> _domains;
    private readonly SourceCookieStore _cookies;
    private readonly string _profileName;
    private readonly SynchronizationContext? _uiContext;
    private readonly string _dataDir;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly AgeGateRule? _ageGateRule;
    private readonly Uri? _ageGateOrigin;

    private CoreWebView2Controller? _controller;
    private CoreWebView2? _webView;
    private bool _disposed;
    private string _primedOrigin = "";
    private int _messageSeq;
    private readonly Dictionary<string, TaskCompletionSource<JsonObject>> _pending = new(StringComparer.Ordinal);

    public BrowserFetcher(
        string sourceKey,
        IReadOnlyList<string> domains,
        SourceCookieStore cookies,
        SynchronizationContext? uiContext = null,
        AgeGateRule? ageGateRule = null,
        Uri? ageGateOrigin = null)
    {
        _sourceKey = sourceKey;
        _domains = domains;
        _cookies = cookies;
        _uiContext = uiContext;
        _ageGateRule = ageGateRule;
        _ageGateOrigin = ageGateOrigin;
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"browser\0{sourceKey}")));
        _profileName = $"park_browser_{digest[..32]}";
        // WebView2 的用户数据目录必须由应用自己持有且长期存在。放在系统临时目录时，
        // 系统清理或受限启动上下文会令目录缺失/不可写，控制器创建随即报 E_UNEXPECTED。
        // 统一放进 Zeta 的数据目录（便携版随 data，安装版随 LocalAppData），
        // 让所有分区的浏览器会话都能自动创建并复用同一份隔离配置。
        _dataDir = Path.Combine(AppPaths.WebViewProfilesDir, $"browser_{digest[..16]}");
    }

    /// <summary>
    /// Navigates to <paramref name="uri"/> in the hidden browser and returns the settled HTML.
    /// Returns null when the URL is not allowed for this source (caller falls back to native HTTP).
    /// </summary>
    public Task<ParkHttpResponse?> FetchAsync(Uri uri, nint hostWindowHandle, CancellationToken ct)
    {
        if (!IsAllowed(uri) || hostWindowHandle == 0) return Task.FromResult<ParkHttpResponse?>(null);
        // WebView2 controllers must be created and used on a single STA UI thread with a message
        // pump; plugin requests arrive on arbitrary workers, so marshal everything onto the host.
        return RunOnUiAsync(() => FetchCoreAsync(uri, hostWindowHandle, ct));
    }

    /// <summary>
    /// Runs a JSON/API request inside the page context (fetch with credentials) after priming
    /// the site origin, so Cloudflare/age-gate cookies apply. Used for POST APIs and raw JSON.
    /// </summary>
    public Task<ParkHttpResponse?> FetchWithPayloadAsync(
        Uri uri,
        string method,
        IReadOnlyDictionary<string, string> headers,
        string? body,
        nint hostWindowHandle,
        CancellationToken ct,
        string? originUrl = null) =>
        RunOnUiAsync(() => FetchWithPayloadCoreAsync(uri, method, headers, body, hostWindowHandle, ct, originUrl));

    private async Task<ParkHttpResponse?> FetchWithPayloadCoreAsync(
        Uri uri,
        string method,
        IReadOnlyDictionary<string, string> headers,
        string? body,
        nint hostWindowHandle,
        CancellationToken ct,
        string? originUrl = null)
    {
        if (!IsAllowed(uri) || hostWindowHandle == 0) return null;
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureAsync(hostWindowHandle, ct);
            var origin = !string.IsNullOrEmpty(originUrl) && Uri.TryCreate(originUrl, UriKind.Absolute, out var originUri)
                ? originUri.GetLeftPart(UriPartial.Authority) + "/"
                : uri.GetLeftPart(UriPartial.Authority) + "/";
            if (!string.Equals(_primedOrigin, origin, StringComparison.OrdinalIgnoreCase))
            {
                await NavigateAsync(new Uri(origin), ct);
                _primedOrigin = origin;
            }

            var id = "f" + Interlocked.Increment(ref _messageSeq).ToString();
            var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_pending) _pending[id] = tcs;
            try
            {
                var cfg = new JsonObject
                {
                    ["url"] = uri.AbsoluteUri,
                    ["method"] = method,
                    ["body"] = body,
                };
                if (headers.Count > 0)
                {
                    var h = new JsonObject();
                    foreach (var kv in headers) h[kv.Key] = kv.Value;
                    cfg["headers"] = h;
                }
                var script = "(() => { const cfg = " + cfg.ToJsonString() + ";"
                    + " fetch(cfg.url, { method: cfg.method, headers: cfg.headers || {},"
                    + " body: cfg.body == null ? undefined : cfg.body, credentials: 'include', redirect: 'follow' })"
                    + " .then(async (r) => { const t = await r.text(); chrome.webview.postMessage({ id: '" + id + "', status: r.status, body: t, url: r.url }); })"
                    + " .catch((e) => chrome.webview.postMessage({ id: '" + id + "', status: 0, body: String(e) }));"
                    + " })();";
                await _webView!.ExecuteScriptAsync(script).WaitAsync(EvalTimeout, ct);
                var reply = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(45), ct);
                var status = reply["status"]?.GetValue<int>() ?? 0;
                if (status == 0)
                {
                    return null;
                }
                var text = reply["body"]?.GetValue<string>() ?? "";
                var finalUrl = reply["url"]?.GetValue<string>() ?? uri.AbsoluteUri;
                await SyncCookiesAsync(uri, ct);
                var contentType = text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('[')
                    ? "application/json; charset=utf-8"
                    : "text/html; charset=utf-8";
                var outHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Content-Type"] = contentType,
                    ["X-Park-Transport"] = "browser-fetch",
                };
                return new ParkHttpResponse(status, outHeaders, text, finalUrl);
            }
            finally
            {
                lock (_pending) _pending.Remove(id);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private Task<T?> RunOnUiAsync<T>(Func<Task<T?>> body)
    {
        if (_uiContext is null || ReferenceEquals(SynchronizationContext.Current, _uiContext)) return body();
        var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // 关键：posted 委托必须是 async —— 用 GetResult() 同步阻塞 UI 线程会让
        // WebView2 控制器创建（需要 UI 消息泵）与 JS 错误传播永远无法执行（死锁）。
        _uiContext.Post(async _ =>
        {
            try { tcs.TrySetResult(await body().ConfigureAwait(true)); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        }, null);
        return tcs.Task;
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var idEl)) return;
            var id = idEl.GetString();
            if (id is null) return;
            TaskCompletionSource<JsonObject>? tcs;
            lock (_pending) _pending.TryGetValue(id, out tcs);
            tcs?.TrySetResult(JsonNode.Parse(e.WebMessageAsJson)!.AsObject());
        }
        catch
        {
            // ignore malformed messages
        }
    }

    /// <summary>
    /// Navigates straight to an API/document URL and returns the raw text the site rendered
    /// (JSON endpoints render as a plain-text document). Runs with the real browser session,
    /// so no CORS preflight is involved; challenge pages are settled by NavigateAsync first.
    /// </summary>
    public Task<ParkHttpResponse?> FetchJsonViaNavigationAsync(Uri uri, nint hostWindowHandle, CancellationToken ct)
    {
        if (!IsAllowed(uri) || hostWindowHandle == 0) return Task.FromResult<ParkHttpResponse?>(null);
        return RunOnUiAsync(async () =>
        {
            await _gate.WaitAsync(ct);
            try
            {
                await EnsureAsync(hostWindowHandle, ct);
                await NavigateAsync(uri, ct);
                var text = await EvalStringAsync("document.body ? document.body.innerText : ''", ct);
                text = text.Trim('\uFEFF', '\u200B');
                await SyncCookiesAsync(uri, ct);
                var trimmed = text.TrimStart();
                var contentType = trimmed.StartsWith('{') || trimmed.StartsWith('[')
                    ? "application/json; charset=utf-8"
                    : "text/html; charset=utf-8";
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = contentType, ["X-Park-Transport"] = "browser-nav" };
                return new ParkHttpResponse(200, headers, text, uri.AbsoluteUri);
            }
            finally
            {
                _gate.Release();
            }
        });
    }
    private async Task NavigateAsync(Uri uri, CancellationToken ct)
    {
        var navigated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnDone(object? sender, CoreWebView2NavigationCompletedEventArgs args) => navigated.TrySetResult();
        _webView!.NavigationCompleted += OnDone;
        try
        {
            _webView.Navigate(uri.AbsoluteUri);
            await navigated.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            await Task.Delay(1500, ct);
        }
        catch (TimeoutException)
        {
        }
        finally
        {
            _webView!.NavigationCompleted -= OnDone;
        }
    }

    private async Task<ParkHttpResponse?> FetchCoreAsync(Uri uri, nint hostWindowHandle, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureAsync(hostWindowHandle, ct);

            var navigated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args) =>
                navigated.TrySetResult();
            _webView!.NavigationCompleted += OnNavigationCompleted;
            try
            {
                _webView.Navigate(uri.AbsoluteUri);
                await navigated.Task.WaitAsync(NavigateTimeout, ct);
            }
            catch (TimeoutException)
            {
                // Leave whatever the page already rendered; the settle loop below still reads it.
            }
            finally
            {
                _webView.NavigationCompleted -= OnNavigationCompleted;
            }

            var html = string.Empty;
            var deadline = DateTime.UtcNow + SettleTimeout;
            var ageGateSatisfied = false;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(500, ct);
                html = await EvalStringAsync("document.documentElement ? document.documentElement.outerHTML : ''", ct)
                    ;
                if (html.Length > 0 && !LooksLikeChallenge(html))
                {
                    if (_ageGateRule is not null && !ageGateSatisfied &&
                        (_ageGateOrigin is null || string.Equals(_ageGateOrigin.Authority, uri.Authority, StringComparison.OrdinalIgnoreCase)))
                    {
                        try
                        {
                            ageGateSatisfied = await AccessChallengeEngine.TryHandleAgeGateAsync(_webView!, _ageGateRule, ct);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch { /* 页面结构不符时不强行操作，由插件侧返回可重试错误。 */ }
                        if (ageGateSatisfied)
                        {
                            // 点击确认后页面可能异步更新 DOM 或写入 Cookie，再读一次稳定后的内容。
                            await Task.Delay(700, ct);
                            html = await EvalStringAsync("document.documentElement ? document.documentElement.outerHTML : ''", ct) ?? html;
                        }
                    }
                    break;
                }
            }

            var finalUrl = await EvalStringAsync("location.href", ct);
            await SyncCookiesAsync(uri, ct);

            // Chrome renders JSON endpoints inside an HTML viewer; hand the plugin the raw JSON text.
            var contentType = await EvalStringAsync("document.contentType || ''", ct) ?? string.Empty;
            var isJson = contentType.Contains("json", StringComparison.OrdinalIgnoreCase);
            var body = html;
            var responseType = "text/html; charset=utf-8";
            if (isJson)
            {
                body = await EvalStringAsync("document.body ? document.body.innerText : ''", ct) ?? string.Empty;
                responseType = "application/json; charset=utf-8";
            }
            var status = !isJson && LooksLikeChallenge(html) ? 403 : 200;
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = responseType,
                ["X-Park-Transport"] = "browser",
            };
            return new ParkHttpResponse(
                status,
                headers,
                body,
                string.IsNullOrEmpty(finalUrl) ? uri.AbsoluteUri : finalUrl);
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool IsAllowed(Uri uri)
    {
        if (_domains.Count == 0) return true;
        foreach (var domain in _domains)
        {
            var host = domain.Trim();
            if (host.Length == 0) continue;
            if (uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ||
                uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private async Task EnsureAsync(nint hostWindowHandle, CancellationToken ct)
    {
        if (_webView is not null) return;
        var host = new { Handle = hostWindowHandle };
        // WebView2 不会自动补建缺失的父级用户数据目录；目录不存在时控制器创建会直接报
        // E_UNEXPECTED。每次创建环境前都显式确保 per-source profile 目录存在。
        Directory.CreateDirectory(_dataDir);
        // The WebView2 environment itself is thread-affine to its owning STA apartment, so it
        // must be created on the same host thread that later drives the controller.
        // Hidden-page timer throttling would clamp page-side waits to once per minute.
        var envOpts = new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = "--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=IntensiveWakeUpThrottling",
        };
        _env ??= await CoreWebView2Environment.CreateAsync(null, _dataDir, envOpts)
            .WaitAsync(TimeSpan.FromSeconds(30), ct);
        // Per-source user-data folder keeps clearance/age-gate cookies isolated; the controller
        // options API needs a newer WebView2 runtime, so fall back to the default profile.
        try
        {
            var opts = _env!.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = _profileName;
            opts.IsInPrivateModeEnabled = false;
            _controller = await _env.CreateCoreWebView2ControllerAsync(host.Handle, opts)
                .WaitAsync(TimeSpan.FromSeconds(45), ct);
        }
        catch (Exception)
        {
            _controller = await _env!.CreateCoreWebView2ControllerAsync(host.Handle)
                .WaitAsync(TimeSpan.FromSeconds(45), ct);
        }
        _controller.IsVisible = false;
        _webView = _controller.CoreWebView2;
        _webView.Settings.AreDevToolsEnabled = false;
        _webView.Settings.AreDefaultContextMenusEnabled = false;
        _webView.Settings.IsStatusBarEnabled = false;
        _webView.Settings.IsWebMessageEnabled = true;
        _webView.WebMessageReceived += OnWebMessage;
    }

    private async Task<string> EvalStringAsync(string js, CancellationToken ct)
    {
        var raw = await _webView!.ExecuteScriptAsync(js)
            .WaitAsync(EvalTimeout, ct);
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.ValueKind == JsonValueKind.String
            ? doc.RootElement.GetString() ?? string.Empty
            : raw;
    }

    private async Task SyncCookiesAsync(Uri uri, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var cookies = await _webView!.CookieManager.GetCookiesAsync(uri.AbsoluteUri)
            .WaitAsync(EvalTimeout, ct);
        foreach (var cookie in cookies)
            map[cookie.Name] = cookie.Value;
        if (map.Count == 0) return;
        await _cookies.SetCookiesAsync(_sourceKey, uri, map, ct: ct);
    }

    private static bool LooksLikeChallenge(string html)
    {
        if (string.IsNullOrEmpty(html)) return true;
        // Cloudflare injects challenge scripts into legitimate pages too, so marker presence
        // alone is not enough; the interstitial always carries a challenge title.
        var head = html.Length > 8192 ? html[..8192] : html;
        var titleMatch = System.Text.RegularExpressions.Regex.Match(
            head, "<title>(.*?)</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
        var title = titleMatch.Success ? titleMatch.Groups[1].Value : string.Empty;
        return title.Contains("just a moment", StringComparison.OrdinalIgnoreCase)
            || title.Contains("attention required", StringComparison.OrdinalIgnoreCase)
            || title.Contains("checking your browser", StringComparison.OrdinalIgnoreCase)
            || title.Contains("请稍候", StringComparison.OrdinalIgnoreCase)
            || title.Contains("檢查您的瀏覽器", StringComparison.OrdinalIgnoreCase)
            || title.Contains("检查您的浏览器", StringComparison.OrdinalIgnoreCase);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _controller?.Close();
        _controller = null;
        _webView = null;
        _gate.Dispose();
        await Task.CompletedTask;
    }
}
