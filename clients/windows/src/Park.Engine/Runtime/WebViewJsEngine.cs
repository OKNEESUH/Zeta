using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Park.Core.Configuration;
using Park.Core.Diagnostics;
using Park.Core.Models;
using Park.Engine.Access;
using Park.Engine.Browser;
using Park.Engine.Network;
using Park.Engine.Security;

namespace Park.Engine.Runtime;

public delegate Task<bool> ReviewSitePage(Uri page, bool canReadAgain, CancellationToken cancellation);

public sealed record ScriptProbeResult(string Key, SourceManifest Manifest);

/// <summary>
/// Hosts each source plugin in its own isolated headless WebView2 instance with:
/// - Strict CSP (default-src 'none'; script-src 'unsafe-inline' 'unsafe-eval')
/// - Unique virtual origin https://&lt;source&gt;.source.park.invalid/
/// - Zero direct browser network loads (all WebResourceRequested aborted except initial sandbox document)
/// - Attributed Park.__native postMessage bridge
/// - Pool cap of 6 active runtimes and 5-minute idle LRU eviction per SOURCE_API.md
/// - Multi-profile isolation helper for WebGames (park_game_&lt;sha256&gt;) and WebVideo (InPrivate)
/// </summary>
public sealed class WebViewJsEngine : IAsyncDisposable
{
    private const int MaxPoolSize = 6;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(5);
    private readonly SemaphoreSlim _invokeSlots = new(MaxPoolSize, MaxPoolSize);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _runtimeInitLocks = new(StringComparer.Ordinal);

    private readonly ParkHttpService _http;
    private readonly SourceCookieStore _cookies;
    private readonly Func<string, JsonObject, bool, Task>? _onPersist;
    private readonly SemaphoreSlim _envLock = new(1, 1);
    private CoreWebView2Environment? _environment;
    private string? _runtimeJs;
    private string? _runtimeSha256;
    private bool _suspended;
    private bool _disposed;
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private readonly TaskFactory? _ui = SynchronizationContext.Current is null ? null
        : new TaskFactory(CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskContinuationOptions.None,
            TaskScheduler.FromCurrentSynchronizationContext());
    private nint _parent;
    private bool NeedsDispatch => _ui is not null && Environment.CurrentManagedThreadId != _ownerThread;

    public void ChangeParent(nint parent)
    {
        _parent = parent;
        foreach (var runtime in _pool.Values) runtime.ChangeParent(parent);
    }

    private readonly ConcurrentDictionary<string, IsolatedSourceRuntime> _pool = new(StringComparer.Ordinal);

    public WebViewJsEngine(
        ParkHttpService http,
        SourceCookieStore cookies,
        Func<string, JsonObject, bool, Task>? onPersist = null)
    {
        _http = http;
        _cookies = cookies;
        _onPersist = onPersist;
    }

    public async Task<string> GetRuntimeHashAsync(CancellationToken ct = default)
    {
        if (_runtimeSha256 is not null) return _runtimeSha256;
        var code = await GetRuntimeCodeAsync(ct).ConfigureAwait(false);
        _runtimeSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
        return _runtimeSha256;
    }

    public async Task<string> GetRuntimeCodeAsync(CancellationToken ct = default)
    {
        if (_runtimeJs is not null) return _runtimeJs;
        var path = Path.Combine(AppPaths.AssetsRoot, "runtime", "park_runtime.js");
        _runtimeJs = await File.ReadAllTextAsync(path, Encoding.UTF8, ct).ConfigureAwait(false);
        return _runtimeJs;
    }

    public async Task<CoreWebView2Environment> EnsureEnvironmentAsync()
    {
        if (_environment is not null) return _environment;
        await _envLock.WaitAsync();
        try
        {
            if (_environment is not null) return _environment;
            AppPaths.EnsureDirectories();
            var opts = new CoreWebView2EnvironmentOptions
            {
                AreBrowserExtensionsEnabled = false,
            };
            // Plugin runtimes live in hidden WebView2 controls. Chromium's hidden-page
            // intensive throttling clamps setTimeout-based rate limiters to once per minute
            // after five minutes, stalling sources like E-Hentai to ~1 page per minute.
            var extraArgs = new StringBuilder();
            extraArgs.Append("--disable-background-timer-throttling ");
            extraArgs.Append("--disable-renderer-backgrounding ");
            extraArgs.Append("--disable-backgrounding-occluded-windows ");
            extraArgs.Append("--disable-features=IntensiveWakeUpThrottling");
            var proxy = AppSettings.Instance.Proxy;
            if (!string.IsNullOrWhiteSpace(proxy))
            {
                var normalized = proxy.Contains("://", StringComparison.Ordinal) ? proxy : $"http://{proxy}";
                extraArgs.Append($" --proxy-server=\"{normalized}\"");
            }
            opts.AdditionalBrowserArguments = extraArgs.ToString();
            _environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: AppPaths.WebViewProfilesDir,
                options: opts);
            return _environment;
        }
        finally
        {
            _envLock.Release();
        }
    }

    /// <summary>
    /// Creates a verified persistent profile name for an online game per DEVELOPMENT.md:
    /// Caller must verify CoreWebView2.Profile.ProfileName == ExpectedGameProfileName before navigating!
    /// </summary>
    public static string BuildGameProfileName(string sourceKey, string storageId)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{sourceKey}:{storageId}")));
        // WebView2 limits the complete profile name to 64 ASCII characters.
        return $"park_game_{digest[..54]}";
    }

    /// <summary>
    /// Evaluates an untrusted plugin script inside a throwaway sandboxed WebView2 that refuses all bridge calls.
    /// Must be invoked on the UI DispatcherQueue thread.
    /// </summary>
    public async Task<ScriptProbeResult> ProbeScriptAsync(string scriptCode, nint hostWindowHandle, CancellationToken ct = default)
    {
        if (NeedsDispatch) return await _ui!.StartNew(() => ProbeScriptAsync(scriptCode, hostWindowHandle, ct), ct).Unwrap();
        if (_disposed || _suspended) throw new SourceError("CANCELLED", "应用正在关闭");
        var env = await EnsureEnvironmentAsync();
        var runtimeJs = await GetRuntimeCodeAsync(ct);

        await using var sandbox = new IsolatedSourceRuntime(string.Empty, sandboxed: true, env, runtimeJs, _http, _cookies, _onPersist);
        return await sandbox.LoadAndProbeAsync(scriptCode, hostWindowHandle, ct);
    }

    public async Task<JsonNode?> InvokeAsync(
        string sourceKey,
        string scriptCode,
        JsonObject initialState,
        string method,
        object?[] args,
        nint hostWindowHandle,
        CancellationToken ct = default,
        Action<SourceManifest>? loaded = null, ReviewSitePage? review = null, bool requireCurrentScript = false,
        Action<IReadOnlyList<string>>? requestsCaptured = null)
    {
        if (NeedsDispatch) return await _ui!.StartNew(() => InvokeAsync(sourceKey, scriptCode, initialState, method, args, hostWindowHandle, ct, loaded, review, requireCurrentScript, requestsCaptured), ct).Unwrap();
        await _invokeSlots.WaitAsync(ct);
        IsolatedSourceRuntime? runtime = null;
        var active = false;
        try
        {
            if (_disposed || _suspended) throw new SourceError("CANCELLED", "应用正在关闭");

            // Source pages can start several feed calls at once. Share one initialized runtime
            // per source while keeping unrelated sources concurrent.
            var initLock = _runtimeInitLocks.GetOrAdd(sourceKey, static _ => new SemaphoreSlim(1, 1));
            await initLock.WaitAsync(ct);
            try
            {
                if (!_pool.TryGetValue(sourceKey, out runtime) || !runtime.TryMarkActive())
                {
                    if (runtime is not null && TryRemoveRuntime(sourceKey, runtime))
                        await runtime.DisposeAsync();
                    runtime = null;
                    await EvictIdleOrOverflowAsync(reserveSlot: true);
                    var env = await EnsureEnvironmentAsync();
                    var runtimeJs = await GetRuntimeCodeAsync(ct);
                    runtime = new IsolatedSourceRuntime(sourceKey, sandboxed: false, env, runtimeJs, _http, _cookies, _onPersist);
                    if (!runtime.TryMarkActive()) throw new InvalidOperationException("New source runtime could not be activated.");
                    active = true;
                    try
                    {
                        await runtime.LoadAndSetupAsync(scriptCode, initialState, _parent == 0 ? hostWindowHandle : _parent, ct);
                        if (_parent != 0) runtime.ChangeParent(_parent);
                        _pool[sourceKey] = runtime;
                    }
                    catch
                    {
                        await runtime.DisposeAsync();
                        throw;
                    }
                }
                else
                {
                    active = true;
                }
            }
            finally { initLock.Release(); }

            if (initialState["settings"] is JsonObject settings)
                await runtime.ApplySettingsAsync(settings, ct);

            if (requireCurrentScript && !runtime.MatchesScript(scriptCode))
                throw new SourceError("CONFIG", "站点脚本已更改，请重新打开资源");
            loaded?.Invoke(runtime.Manifest);
            return await runtime.InvokeMethodAsync(method, args, ct, review, requestsCaptured);
        }
        finally
        {
            if (active) runtime!.ReleaseActive();
            _invokeSlots.Release();
            await EvictIdleOrOverflowAsync();
        }
    }

    public async Task SuspendAsync()
    {
        if (NeedsDispatch) { await _ui!.StartNew(SuspendAsync).Unwrap(); return; }
        _suspended = true;
        foreach (var rt in _pool.Values)
            await rt.WaitPendingBridgeCallsAsync();
    }

    public void Resume() => _suspended = false;

    public async Task DisposeRuntimeAsync(string sourceKey)
    {
        if (NeedsDispatch) { await _ui!.StartNew(() => DisposeRuntimeAsync(sourceKey)).Unwrap(); return; }
        var initLock = _runtimeInitLocks.GetOrAdd(sourceKey, static _ => new SemaphoreSlim(1, 1));
        await initLock.WaitAsync();
        try
        {
            if (_pool.TryGetValue(sourceKey, out var runtime))
            {
                await runtime.RetireAndWaitAsync();
                if (TryRemoveRuntime(sourceKey, runtime)) await runtime.DisposeAsync();
            }
        }
        finally { initLock.Release(); }
    }

    private async Task EvictIdleOrOverflowAsync(bool reserveSlot = false)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (k, rt) in _pool)
        {
            if (now - rt.LastUsedUtc > IdleTimeout && rt.TryRetire() && TryRemoveRuntime(k, rt))
            {
                await rt.DisposeAsync();
            }
        }

        var maxCount = reserveSlot ? MaxPoolSize - 1 : MaxPoolSize;
        while (_pool.Count > maxCount)
        {
            // A slow source must never be disposed just because another visible page needs
            // a runtime. If every pooled runtime is active, allow a temporary overflow and
            // shrink back to the cap after an invocation finishes.
            var oldest = _pool.Where(kv => kv.Value.ActiveInvocations == 0)
                .OrderBy(kv => kv.Value.LastUsedUtc).FirstOrDefault();
            if (oldest.Key is null) break;
            if (oldest.Value.TryRetire() && TryRemoveRuntime(oldest.Key, oldest.Value))
                await oldest.Value.DisposeAsync();
        }
    }

    private bool TryRemoveRuntime(string sourceKey, IsolatedSourceRuntime runtime)
        => ((ICollection<KeyValuePair<string, IsolatedSourceRuntime>>)_pool)
            .Remove(new KeyValuePair<string, IsolatedSourceRuntime>(sourceKey, runtime));

    public async ValueTask DisposeAsync()
    {
        if (NeedsDispatch) { await _ui!.StartNew(() => DisposeAsync().AsTask()).Unwrap(); return; }
        _disposed = true;
        foreach (var (key, runtime) in _pool.ToArray())
        {
            await runtime.DisposeAsync();
            _pool.TryRemove(key, out _);
        }
    }
}

internal sealed class IsolatedSourceRuntime : IAsyncDisposable
{
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private const string BootstrapJs = """
        (function () {
          let seq = 0;
          const pending = new Map();
          window.chrome.webview.addEventListener('message', (ev) => {
            const msg = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data;
            if (!msg || !msg.id) return;
            const entry = pending.get(msg.id);
            if (!entry) return;
            pending.delete(msg.id);
            if (msg.__error) entry.reject(msg.__error);
            else entry.resolve(msg.__value ?? null);
          });
          function call(name, payload) {
            return new Promise((resolve, reject) => {
              const id = String(++seq);
              pending.set(id, { resolve, reject });
              window.chrome.webview.postMessage(JSON.stringify({ id, name, payload }));
            });
          }
          function post(name, payload) {
            window.chrome.webview.postMessage(JSON.stringify({ id: '', name, payload }));
          }
          window.Park = { __native: {
            request: (o) => call('park_request', o),
            chatRequest: (o) => call('park_chat_request', o),
            crypto: (op, args) => call('park_crypto', { op, args }),
            cookies: (op, args) => call('park_cookies', { op, args }),
            persist: (key, data, flush = false) => call('park_persist', { data, flush }),
            log: (key, level, message) => post('park_log', { level, message }),
          } };
        })();
        """;

    private readonly string _sourceKey;
    private readonly bool _sandboxed;
    private readonly CoreWebView2Environment _env;
    private readonly string _runtimeJs;
    private readonly ParkHttpService _http;
    private readonly SourceCookieStore _cookies;
    private readonly Func<string, JsonObject, bool, Task>? _onPersist;
    private readonly ConcurrentDictionary<Task, byte> _bridgeTasks = new();

    private sealed class Invocation(CancellationToken token)
    {
        public CancellationToken Token { get; } = token;
        public ConcurrentQueue<string> RequestUrls { get; } = new();
        private int _capturedRequestCount;
        public void CaptureRequest(string url)
        {
            if (Interlocked.Increment(ref _capturedRequestCount) <= 24) RequestUrls.Enqueue(url);
        }
        public Uri? ReadAddress { get; set; }
        public string? ReadMethod { get; set; }
        public Uri? FirstAddress { get; set; }
        public string? FirstMethod { get; set; }
        public bool OnlySameRead { get; set; } = true;
        public int Requests { get; set; }
        public bool Replaying { get; set; }
    }

    private readonly Dictionary<string, Invocation> _invocations = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _lifetime = new();
    private CoreWebView2Controller? _controller;
    internal void ChangeParent(nint window)
    {
        if (_controller is not null) _controller.ParentWindow = window;
    }
    private CoreWebView2? _webView;
    private readonly object _activityGate = new();
    private int _activeInvocations;
    private bool _retired;
    private TaskCompletionSource? _becameIdle;
    internal int ActiveInvocations { get { lock (_activityGate) return _activeInvocations; } }
    internal bool TryMarkActive()
    {
        lock (_activityGate)
        {
            if (_retired) return false;
            _activeInvocations++;
            return true;
        }
    }
    internal void ReleaseActive()
    {
        lock (_activityGate)
        {
            if (_activeInvocations <= 0) throw new InvalidOperationException("Source runtime activity count is unbalanced.");
            _activeInvocations--;
            if (_retired && _activeInvocations == 0) _becameIdle?.TrySetResult();
        }
    }
    internal bool TryRetire()
    {
        lock (_activityGate)
        {
            if (_retired || _activeInvocations != 0) return false;
            _retired = true;
            return true;
        }
    }
    internal Task RetireAndWaitAsync()
    {
        lock (_activityGate)
        {
            _retired = true;
            if (_activeInvocations == 0) return Task.CompletedTask;
            _becameIdle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _becameIdle.Task;
        }
    }
    private BrowserFetcher? _browserFetcher;
    private nint _hostWindowHandle;
    private SourceManifest? _manifest;
    internal SourceManifest Manifest => _manifest ?? throw new SourceError("CONFIG", "站点未加载");
    private byte[]? _scriptDigest;
    internal bool MatchesScript(string code) => _scriptDigest is not null &&
        _scriptDigest.AsSpan().SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
    private bool _disposed;

    public DateTimeOffset LastUsedUtc { get; private set; } = DateTimeOffset.UtcNow;

    public IsolatedSourceRuntime(
        string sourceKey,
        bool sandboxed,
        CoreWebView2Environment env,
        string runtimeJs,
        ParkHttpService http,
        SourceCookieStore cookies,
        Func<string, JsonObject, bool, Task>? onPersist)
    {
        _sourceKey = sourceKey;
        _sandboxed = sandboxed;
        _env = env;
        _runtimeJs = runtimeJs;
        _http = http;
        _cookies = cookies;
        _onPersist = onPersist;
    }

    private async Task EnsureWebViewAsync(nint hostHwnd, CancellationToken ct)
    {
        _hostWindowHandle = hostHwnd;
        if (_webView is not null) return;
        var opts = _env.CreateCoreWebView2ControllerOptions();
        // InPrivate 仅控制持久化。同一环境下的不同控制器仍可共享具名 Profile。
        opts.ProfileName = _sandboxed ? "park_probe" :
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"runtime\0{_sourceKey}")));
        opts.IsInPrivateModeEnabled = true;

        _controller = await _env.CreateCoreWebView2ControllerAsync(hostHwnd, opts);
        _controller.IsVisible = false;
        _webView = _controller.CoreWebView2;
        if (!_webView.Profile.IsInPrivateModeEnabled ||
            !string.Equals(_webView.Profile.ProfileName, opts.ProfileName, StringComparison.OrdinalIgnoreCase))
            throw new SourceError("CONFIG", "站点运行环境初始化失败");

        // Sync real system WebView2 User-Agent to native HTTP client
        var ua = _webView.Settings.UserAgent;
        if (!string.IsNullOrWhiteSpace(ua))
            _http.DefaultUserAgent = ua;

        _webView.Settings.AreDevToolsEnabled = false;
        _webView.Settings.AreDefaultContextMenusEnabled = false;
        _webView.Settings.IsStatusBarEnabled = false;
        _webView.Settings.IsWebMessageEnabled = true;

        var safeHost = string.IsNullOrEmpty(_sourceKey) ? "probe" : _sourceKey.ToLowerInvariant();
        var originHtml = "<!doctype html><html><head><meta charset=\"utf-8\">" +
                         "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline' 'unsafe-eval'; connect-src 'none'; img-src 'none'; frame-src 'none'; worker-src 'none'\">" +
                         "</head><body></body></html>";

        // Block all external network loads from JS sandbox WebView
        _webView.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        var initialServed = false;
        var virtualOrigin = $"https://{safeHost}.source.park.invalid/";

        _webView.WebResourceRequested += (_, e) =>
        {
            if (!initialServed && string.Equals(e.Request.Uri, virtualOrigin, StringComparison.OrdinalIgnoreCase))
            {
                initialServed = true;
                var stream = new MemoryStream(Encoding.UTF8.GetBytes(originHtml));
                e.Response = _env.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8");
                return;
            }
            e.Response = _env.CreateWebResourceResponse(Stream.Null, 403, "Blocked", string.Empty);
        };

        _webView.NavigationStarting += (_, e) =>
        {
            if (!string.Equals(e.Uri, virtualOrigin, StringComparison.OrdinalIgnoreCase))
                e.Cancel = true;
        };

        _webView.WebMessageReceived += OnWebMessageReceived;

        var navDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? s, CoreWebView2NavigationCompletedEventArgs args)
        {
            _webView.NavigationCompleted -= Handler;
            if (args.IsSuccess) navDone.TrySetResult();
            else navDone.TrySetException(new SourceError("CONFIG", "站点运行环境初始化失败"));
        }
        _webView.NavigationCompleted += Handler;
        _webView.Navigate(virtualOrigin);
        await navDone.Task.WaitAsync(ct);

        await _webView.ExecuteScriptAsync(BootstrapJs).WaitAsync(ct);
        await _webView.ExecuteScriptAsync(_runtimeJs).WaitAsync(ct);
    }

    public async Task<ScriptProbeResult> LoadAndProbeAsync(string scriptCode, nint hostHwnd, CancellationToken ct)
    {
        await EnsureWebViewAsync(hostHwnd, ct);
        var evalExpr = $$"""
            (() => {
              Park.__pending = null;
              (0, eval)({{JsonSerializer.Serialize(scriptCode)}});
              const def = Park.__pending;
              return def ? { key: def.key, manifest: Park.manifest(def.key) } : null;
            })()
            """;
        var raw = await _webView!.ExecuteScriptAsync(evalExpr).WaitAsync(ct);
        var node = JsonNode.Parse(raw) as JsonObject
                   ?? throw new SourceError("CONFIG", "脚本没有调用 Park.register");

        var key = node["key"]?.GetValue<string>() ?? string.Empty;
        var manifestObj = node["manifest"] as JsonObject ?? throw new SourceError("CONFIG", "站点清单无效");
        var manifest = SourceManifest.FromJson(manifestObj);
        _manifest = manifest;
        return new ScriptProbeResult(key, manifest);
    }

    public async Task<SourceManifest> LoadAndSetupAsync(string scriptCode, JsonObject state, nint hostHwnd, CancellationToken ct)
    {
        var probed = await LoadAndProbeAsync(scriptCode, hostHwnd, ct);
        _scriptDigest = SHA256.HashData(Encoding.UTF8.GetBytes(scriptCode));
        if (!string.IsNullOrEmpty(_sourceKey) && !string.Equals(probed.Key, _sourceKey, StringComparison.Ordinal))
        {
            throw new SourceError("CONFIG", "脚本注册的标识与安装记录不一致");
        }

        var setupScript = $$"""
            Park.setup({{JsonSerializer.Serialize(_sourceKey)}}, {{state.ToJsonString()}}, { waitForInit: true })
            """;
        // Execute async setup via Promise wrapper into WebMessage or polling helper
        var raw = await EvaluateAsyncPromiseAsync(setupScript, ct);
        if (raw is JsonObject updatedManifest)
            _manifest = SourceManifest.FromJson(updatedManifest);

        _appliedSettings = state["settings"]?.ToJsonString() ?? "{}";
        return _manifest!;
    }

    private string _appliedSettings = "{}";

    internal async Task ApplySettingsAsync(JsonObject settings, CancellationToken ct)
    {
        var json = settings.ToJsonString();
        if (_appliedSettings == json) return;
        await EvaluateAsyncPromiseAsync($"Park.updateSettings({JsonSerializer.Serialize(_sourceKey)}, {json})", ct);
        _appliedSettings = json;
    }

    public async Task<JsonNode?> InvokeMethodAsync(string method, object?[] args, CancellationToken ct, ReviewSitePage? review,
        Action<IReadOnlyList<string>>? requestsCaptured = null)
    {
        LastUsedUtc = DateTimeOffset.UtcNow;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token, _cookies.Session(_sourceKey));
        operation.Token.ThrowIfCancellationRequested();
        var invocation = Guid.NewGuid().ToString("N");
        var scope = new Invocation(operation.Token);
        _invocations.Add(invocation, scope);
        try
        {
            var argsJson = JsonSerializer.Serialize(args);
            var expr = $"Park.invoke({JsonSerializer.Serialize(_sourceKey)}, {JsonSerializer.Serialize(method)}, {argsJson}, {JsonSerializer.Serialize(invocation)})";
            async Task<JsonNode?> Evaluate()
            {
                var envelope = await EvaluateAsyncPromiseAsync(expr, operation.Token) as JsonObject
                    ?? throw new SourceError("PARSE", "站点返回了无效结果");
                if (envelope["ok"]?.GetValue<bool>() == true) return envelope["value"];
                if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                    Console.WriteLine($"[invoke-error] {envelope["error"]?.ToJsonString()}");
                using var errDoc = JsonDocument.Parse(envelope["error"]?.ToJsonString() ?? "{}");
                throw SourceError.FromJson(errDoc.RootElement);
            }

            try { return await Evaluate(); }
            catch (SourceError error) when (review != null && error.Code == "CONFIRM_REQUIRED" &&
                Uri.TryCreate(error.Url, UriKind.Absolute, out var page) && page.Scheme == "https" &&
                page.IsDefaultPort && page.UserInfo.Length == 0 && PublicAddressValidator.HostInDomains(page.IdnHost, Manifest.Domains))
            {
                var canRead = scope.OnlySameRead && scope.ReadAddress is { } original &&
                    original == scope.FirstAddress && scope.ReadMethod == scope.FirstMethod &&
                    original.GetLeftPart(UriPartial.Authority) == page.GetLeftPart(UriPartial.Authority);
                var accepted = await review(page, canRead, operation.Token);
                operation.Token.ThrowIfCancellationRequested();
                if (!accepted || !canRead) throw new SourceError("CANCELLED", "已取消");
                scope.Replaying = true;
                scope.Requests = 0;
                return await Evaluate();
            }
        }
        finally
        {
            requestsCaptured?.Invoke(scope.RequestUrls.Distinct(StringComparer.Ordinal).ToArray());
            _invocations.Remove(invocation);
            operation.Cancel();
        }
    }

    private async Task<JsonNode?> EvaluateAsyncPromiseAsync(string promiseExpression, CancellationToken ct)
    {
        var callId = $"__eval_{Guid.NewGuid():N}";
        var slotScript = $$"""
            (() => {
              window.__parkEvalSlots = window.__parkEvalSlots || {};
              const slot = window.__parkEvalSlots[{{JsonSerializer.Serialize(callId)}}] = { done: false };
              Promise.resolve({{promiseExpression}}).then(
                v => Object.assign(slot, { done: true, ok: true, value: v ?? null }),
                e => Object.assign(slot, { done: true, ok: false, error: String(e && e.message || e) })
              );
            })()
            """;
        try
        {
            await _webView!.ExecuteScriptAsync(slotScript).WaitAsync(ct);

            var pollExpr = $$"""
                (() => {
                  const s = window.__parkEvalSlots && window.__parkEvalSlots[{{JsonSerializer.Serialize(callId)}}];
                  if (!s || !s.done) return null;
                  delete window.__parkEvalSlots[{{JsonSerializer.Serialize(callId)}}];
                  return s;
                })()
                """;

            // Poll quickly for short calls, then back off to 64 ms while a page is waiting on the
            // network. This keeps interactions snappy without executing four scripts per tick
            // for the whole lifetime of a slow browser request.
            var pollDelayMs = 16;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var raw = await _webView.ExecuteScriptAsync(pollExpr).WaitAsync(ct);
                if (!string.IsNullOrEmpty(raw) && raw != "null")
                {
                    var res = JsonNode.Parse(raw) as JsonObject;
                    if (res?["ok"]?.GetValue<bool>() == true)
                        return res["value"];
                    if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                        Console.WriteLine($"[eval-error] {raw}");
                    throw new SourceError("PARSE", res?["error"]?.GetValue<string>() ?? "站点调用失败");
                }
                await Task.Delay(pollDelayMs, ct);
                pollDelayMs = Math.Min(64, pollDelayMs * 2);
            }
        }
        finally
        {
            if (ct.IsCancellationRequested && !_disposed && _webView is not null)
                await _webView.ExecuteScriptAsync($"delete window.__parkEvalSlots?.[{JsonSerializer.Serialize(callId)}]");
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (sender is not CoreWebView2 wv) return;
        var json = args.TryGetWebMessageAsString();
        if (string.IsNullOrEmpty(json)) return;

        var task = HandleBridgeMessageAsync(wv, json);
        _bridgeTasks[task] = 0;
        _ = task.ContinueWith(t => _bridgeTasks.TryRemove(t, out _), TaskScheduler.Default);
    }

    // WebView2 只能在 UI 线程访问。桥接任务在 await 之后可能在线程池续体上运行，
    // 直接 PostWebMessageAsJson 会抛线程错误；异常又被 fire-and-forget 的 ContinueWith 吞掉，
    // 导致 JS 的 park.request Promise 永不结束。这里显式切回创建 WebView 的 UI 上下文。
    private void PostToWebView(CoreWebView2 sender, string json)
    {
        if (_uiContext is not null && !ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            _uiContext.Post(_ =>
            {
                try { sender.PostWebMessageAsJson(json); } catch { /* 页面或控件已关闭。 */ }
            }, null);
            return;
        }
        sender.PostWebMessageAsJson(json);
    }

    private async Task HandleBridgeMessageAsync(CoreWebView2 sender, string rawJson)
    {
        if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
            Console.WriteLine($"[bridge] {rawJson[..Math.Min(500, rawJson.Length)]}");
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;
        var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
        var name = root.GetProperty("name").GetString() ?? string.Empty;
        var payload = root.TryGetProperty("payload", out var pEl) ? pEl : default;

        if (name == "park_log")
        {
            if (payload.ValueKind == JsonValueKind.Object &&
                payload.TryGetProperty("message", out var msgObj) &&
                msgObj.ValueKind == JsonValueKind.Object)
            {
                var dict = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["event"] = "plugin",
                    ["site"] = string.IsNullOrEmpty(_sourceKey) ? "probe" : _sourceKey,
                };
                foreach (var p in msgObj.EnumerateObject())
                    if (DiagnosticsSanitizer.IsPluginField(p.Name) &&
                        p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                        dict[p.Name] = p.Value.ToString();
                AppLog.Instance.Record(dict);
            }
            return;
        }

        if (string.IsNullOrEmpty(id)) return;

        try
        {
            if (_disposed) throw new SourceError("CONFIG", "站点运行环境已关闭");
            if (_sandboxed) throw new SourceError("CONFIG", "安装前预览时不允许访问网络与存储");

            object? result = name switch
            {
                "park_crypto" => CryptoBridge.Invoke(
                    payload.GetProperty("op").GetString() ?? string.Empty,
                    payload.TryGetProperty("args", out var ca) ? ca : default),
                "park_cookies" => await HandleCookiesAsync(payload),
                "park_persist" => await HandlePersistAsync(payload),
                "park_request" or "park_chat_request" => await HandleHttpAsync(payload),
                _ => throw new SourceError("UNSUPPORTED", $"Unknown bridge handler {name}"),
            };

            var reply = JsonSerializer.Serialize(new { id, __value = result });
            PostToWebView(sender, reply);
        }
        catch (SourceError se)
        {
            var errReply = JsonSerializer.Serialize(new
            {
                id,
                __error = new
                {
                    code = se.Code,
                    message = se.RawMessage,
                    @params = se.Params,
                    status = se.Status,
                    url = se.Url,
                    diagnostics = se.Diagnostics,
                },
            });
            PostToWebView(sender, errReply);
        }
        catch (Exception ex)
        {
            if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                Console.WriteLine($"[bridge-error] {name}: {ex.GetType().FullName}: {ex}");
            var errReply = JsonSerializer.Serialize(new
            {
                id,
                __error = new { code = "NETWORK", message = ex.Message },
            });
            PostToWebView(sender, errReply);
        }
    }

    private async Task<object?> HandleHttpAsync(JsonElement payload)
    {
        var domains = _manifest?.Domains ?? [];
        var mode = _manifest?.NetworkMode ?? "auto";
        // runtime.js re-sends a request with mode:"browser" when the native attempt was
        // rate-limited / challenged; honour that request-scoped override as well.
        if (payload.TryGetProperty("mode", out var payloadMode) &&
            payloadMode.ValueKind == JsonValueKind.String)
        {
            var requestedMode = payloadMode.GetString();
            if (requestedMode == "browser") mode = "browser";
            // manifest 声明 browser 的源（如 iXXX）里，插件显式 mode:'native' 的只读请求
            // 必须能走原生直连，否则会被浏览器页内 fetch 的 CORS 拒绝。
            else if (requestedMode == "native" && mode == "browser") mode = "native";
        }
        Invocation? scope = null;
        if (payload.TryGetProperty("invocation", out var id) &&
            (id.ValueKind != JsonValueKind.String || !_invocations.TryGetValue(id.GetString()!, out scope)))
            throw new SourceError("CANCELLED", "请求已取消");
        if (scope is not null && !scope.Replaying && payload.TryGetProperty("url", out var capturedUrl) &&
            capturedUrl.ValueKind == JsonValueKind.String && Uri.TryCreate(capturedUrl.GetString(), UriKind.Absolute, out var capturedUri) &&
            capturedUri.Scheme is "http" or "https")
            scope.CaptureRequest(capturedUri.AbsoluteUri);
        if (scope == null && _invocations.Values.Any(active => active.Replaying))
            throw new SourceError("BLOCKED", "访问受限");
        var cancellation = scope?.Token ?? _lifetime.Token;
        cancellation.ThrowIfCancellationRequested();
        Uri? originalRead = null;
        if (scope != null)
        {
            var method = payload.TryGetProperty("method", out var verb) ? verb.GetString()?.ToUpperInvariant() : "GET";
            var readOnly = method is "GET" or "HEAD" && !new[] { "body", "json", "form", "multipart", "bodyBase64", "connectAddress" }
                .Any(k => payload.TryGetProperty(k, out var value) && value.ValueKind != JsonValueKind.Null);
            Uri.TryCreate(payload.GetProperty("url").GetString(), UriKind.Absolute, out var address);
            if (!scope.Replaying)
            {
                if (scope.Requests == 0)
                {
                    scope.FirstAddress = address;
                    scope.FirstMethod = method;
                }
                scope.OnlySameRead &= readOnly && address is not null && address == scope.FirstAddress && method == scope.FirstMethod;
            }
            scope.Requests++;
            if (scope.Replaying && (!readOnly || scope.Requests != 1 || address != scope.ReadAddress || method != scope.ReadMethod))
                throw new SourceError("BLOCKED", "访问受限");
            if (!scope.Replaying)
            {
                originalRead = readOnly ? address : null;
                scope.ReadMethod = method;
            }
        }
        var requestMethod = payload.TryGetProperty("method", out var requestVerb)
            ? requestVerb.GetString()?.ToUpperInvariant() ?? "GET"
            : "GET";
        Uri.TryCreate(payload.TryGetProperty("url", out var targetUrl) && targetUrl.ValueKind == JsonValueKind.String
            ? targetUrl.GetString() : null, UriKind.Absolute, out var targetUri);
        var plainSameSourceRead = requestMethod == "GET" &&
            targetUri is not null && PublicAddressValidator.HostInDomains(targetUri.IdnHost, domains) &&
            (!payload.TryGetProperty("responseType", out var responseType) || responseType.GetString() != "base64") &&
            (!payload.TryGetProperty("followRedirects", out var redirects) || redirects.ValueKind != JsonValueKind.False) &&
            !new[] { "body", "json", "form", "multipart", "bodyBase64", "connectAddress" }
                .Any(k => payload.TryGetProperty(k, out var value) && value.ValueKind != JsonValueKind.Null);
        // v0.0.5 通道顺序：声明 browser 的源先走真实浏览器，其余源先走原生 HTTP。
        // 保留后续修复：浏览器异常/失败/空响应时降级原生；原生失败/被挑战/返回空页时
        // 对同源只读请求启用浏览器兜底，且初始失败后不重复启动同一个浏览器。
        var canTryBrowserFallback = !_sandboxed && mode != "native" && scope?.Replaying != true && plainSameSourceRead;
        var browserTried = false;
        if (!_sandboxed && mode == "browser")
        {
            browserTried = true;
            ParkHttpResponse? browserResponse = null;
            try
            {
                browserResponse = await FetchViaBrowserAsync(payload, cancellation).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                cancellation.ThrowIfCancellationRequested();
                if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                    Console.WriteLine($"[http] browser request failed, falling back to native HTTP: {ex.GetType().Name}: {ex.Message}");
            }
            if (browserResponse is not null && IsUsableBrowserResponse(browserResponse, requestMethod))
            {
                if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                    Console.WriteLine($"[http] direct-browser status={browserResponse.Status} len={browserResponse.Body.Length} type={browserResponse.Headers.GetValueOrDefault("Content-Type")} head={browserResponse.Body[..Math.Min(120, browserResponse.Body.Length)]}");
                if (scope != null && originalRead != null &&
                    Uri.TryCreate(browserResponse.FinalUrl, UriKind.Absolute, out var browserFinal) &&
                    originalRead.GetLeftPart(UriPartial.Authority) == browserFinal.GetLeftPart(UriPartial.Authority))
                    scope.ReadAddress = originalRead;
                return HttpResponsePayload(browserResponse);
            }
        }
        ParkHttpResponse resp;
        try
        {
            resp = await _http.SendSourceRequestAsync(_sourceKey, domains, mode, payload, cancellation,
                replay: scope?.Replaying == true, preferBrowserFallback: canTryBrowserFallback && !browserTried).ConfigureAwait(false);
        }
        catch (SourceError ex) when (canTryBrowserFallback && !browserTried && ParkHttpService.IsTransientReason(ex))
        {
            cancellation.ThrowIfCancellationRequested();
            if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                Console.WriteLine($"[http] native request failed, trying browser fallback: {ex.GetType().Name}: {ex.Message}");
            ParkHttpResponse? fallback = null;
            try
            {
                fallback = await FetchViaBrowserAsync(payload, cancellation).ConfigureAwait(false);
            }
            catch (Exception browserError)
            {
                cancellation.ThrowIfCancellationRequested();
                if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                    Console.WriteLine($"[http] browser fallback failed: {browserError.GetType().Name}: {browserError.Message}");
            }
            if (fallback is not null && IsUsableBrowserResponse(fallback, requestMethod))
            {
                if (scope != null && originalRead != null &&
                    Uri.TryCreate(fallback.FinalUrl, UriKind.Absolute, out var fallbackFinal) &&
                    originalRead.GetLeftPart(UriPartial.Authority) == fallbackFinal.GetLeftPart(UriPartial.Authority))
                    scope.ReadAddress = originalRead;
                return HttpResponsePayload(fallback);
            }
            throw;
        }

        // Auto-mode document GETs that hit a Cloudflare/403 block or return an empty page are
        // retried in the hidden browser, whose JS engine can pass bot checks.
        if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
            Console.WriteLine($"[http] {requestMethod} status={resp.Status} mode={mode} cf={LooksLikeCloudflareChallenge(resp.Body)} len={resp.Body.Length}");
        var emptyDocument = resp.Status is >= 200 and < 300 && requestMethod != "HEAD" &&
            string.IsNullOrWhiteSpace(resp.Body);
        if (canTryBrowserFallback && !browserTried &&
            (resp.Status is 403 or 429 or 502 or 503 or 504 || LooksLikeCloudflareChallenge(resp.Body) || emptyDocument))
        {
            ParkHttpResponse? browserResponse = null;
            try
            {
                browserResponse = await FetchViaBrowserAsync(payload, cancellation).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                cancellation.ThrowIfCancellationRequested();
                if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                    Console.WriteLine($"[http] auto fallback browser failed: {ex.GetType().Name}: {ex.Message}");
            }
            if (browserResponse is not null && IsUsableBrowserResponse(browserResponse, requestMethod))
            {
                if (Environment.GetEnvironmentVariable("PARK_DEBUG") == "1")
                    Console.WriteLine($"[http] browser-retry status={browserResponse.Status} len={browserResponse.Body.Length} head={browserResponse.Body[..Math.Min(120, browserResponse.Body.Length)]}");
                if (scope != null && originalRead != null && Uri.TryCreate(browserResponse.FinalUrl, UriKind.Absolute, out var browserFinal) &&
                    originalRead.GetLeftPart(UriPartial.Authority) == browserFinal.GetLeftPart(UriPartial.Authority))
                    scope.ReadAddress = originalRead;
                return HttpResponsePayload(browserResponse);
            }
        }

        if (scope != null && originalRead != null && Uri.TryCreate(resp.FinalUrl, UriKind.Absolute, out var final) &&
            originalRead.GetLeftPart(UriPartial.Authority) == final.GetLeftPart(UriPartial.Authority))
            scope.ReadAddress = originalRead;
        return HttpResponsePayload(resp);
    }

    private static bool IsUsableBrowserResponse(ParkHttpResponse response, string requestMethod) =>
        response.Status is >= 200 and < 400 &&
        (requestMethod == "HEAD" || !string.IsNullOrWhiteSpace(response.Body));

    private static object HttpResponsePayload(ParkHttpResponse response) => new
    {
        status = response.Status,
        headers = response.Headers,
        body = response.Body,
        url = response.FinalUrl,
    };

    private static bool LooksLikeCloudflareChallenge(string body) =>
        body.Contains("_cf_chl_opt", StringComparison.OrdinalIgnoreCase) ||
        body.Contains("challenge-platform", StringComparison.OrdinalIgnoreCase) ||
        body.Contains("cf-mitigated", StringComparison.OrdinalIgnoreCase) ||
        body.Contains("Just a moment", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Browser-mode sources (network.mode = "browser") are read-only document GETs that need
    /// a real browser: age gates and Cloudflare challenges run their own JavaScript. Non-GET
    /// requests and media URLs stay on the native HTTP path.
    /// </summary>
    private async Task<ParkHttpResponse?> FetchViaBrowserAsync(JsonElement payload, CancellationToken ct)
    {
        var method = payload.TryGetProperty("method", out var verb)
            ? verb.GetString()?.ToUpperInvariant() ?? "GET"
            : "GET";
        if (method is not ("GET" or "HEAD" or "POST" or "PUT")) return null;
        if (!payload.TryGetProperty("url", out var urlElement) || urlElement.ValueKind != JsonValueKind.String ||
            !Uri.TryCreate(urlElement.GetString(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            return null;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (payload.TryGetProperty("headers", out var headerObj) && headerObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var kv in headerObj.EnumerateObject())
                if (kv.Value.ValueKind == JsonValueKind.String) headers[kv.Name] = kv.Value.GetString()!;
        }
        string? body = null;
        if (method is "POST" or "PUT")
        {
            if (payload.TryGetProperty("body", out var bodyEl) && bodyEl.ValueKind == JsonValueKind.String)
                body = bodyEl.GetString();
            else if (payload.TryGetProperty("bodyBase64", out var b64) && b64.ValueKind == JsonValueKind.String)
                body = Encoding.UTF8.GetString(Convert.FromBase64String(b64.GetString()!));
            else if (payload.TryGetProperty("json", out var jsonEl))
                body = jsonEl.GetRawText();
            else if (payload.TryGetProperty("form", out var formEl) && formEl.ValueKind == JsonValueKind.Object)
            {
                var pairs = formEl.EnumerateObject().Select(kv =>
                    Uri.EscapeDataString(kv.Name) + "=" +
                    Uri.EscapeDataString(kv.Value.ValueKind == JsonValueKind.String ? kv.Value.GetString()! : kv.Value.GetRawText()));
                body = string.Join("&", pairs);
            }
            if (body != null && !headers.ContainsKey("Content-Type"))
            {
                if (payload.TryGetProperty("json", out _)) headers["Content-Type"] = "application/json";
                else if (payload.TryGetProperty("form", out _)) headers["Content-Type"] = "application/x-www-form-urlencoded";
            }
        }

        // 1) CDP 旁路优先：独立 profile 的真实 Chrome 完成 Cloudflare / 年龄确认后原样发请求，
        //    可以拿到 WebView2 拿不到的响应；旁路不可用（无 Chrome、未过挑战）时回退 WebView2。
        var relay = BrowserRelay.Shared;
        try
        {
            RelayGate? gate = null;
            if (_manifest?.RawManifest["network"] is JsonObject network &&
                AccessChallengeEngine.ParseConfirmation(network) is { } rule)
            {
                // 确认规则只对网络 origin 所在地生效：插件请求其它站点（如视频 CDN/上游页）时
                // 不该套用源站的年龄确认选择器，否则会白等确认 Cookie 直到超时。
                var gateApplies = true;
                if (network["origin"] is JsonValue originValue &&
                    originValue.TryGetValue<string>(out var networkOrigin) &&
                    Uri.TryCreate(networkOrigin, UriKind.Absolute, out var gateOrigin))
                {
                    gateApplies = string.Equals(gateOrigin.Authority, uri.Authority, StringComparison.OrdinalIgnoreCase);
                }
                if (gateApplies)
                    gate = new RelayGate(rule.Selector, rule.ClickSelector, rule.ReadySelector, rule.RequiredCookies);
            }
            var relayResponse = await relay.FetchAsync(
                new RelayRequest(uri, method, headers, body is null ? null : Encoding.UTF8.GetBytes(body)), gate, ct)
                .WaitAsync(TimeSpan.FromSeconds(50), ct).ConfigureAwait(false);
            if (relayResponse is not null)
            {
                // 旁路浏览器里完成的年龄确认会把关键 Cookie 种进 relay profile；
                // 回灌到源 Cookie 分区，插件侧依赖 cookie 的门禁判断（spankbang 的 av/age_pass）才会通过。
                if (gate is not null && relayResponse.Status < 400)
                {
                    try
                    {
                        var harvested = await relay.HarvestCookiesAsync(uri, ct).ConfigureAwait(false);
                        if (harvested.Count > 0)
                            await _cookies.ImportCookiesAsync(_sourceKey, uri, harvested).ConfigureAwait(false);
                    }
                    catch { /* 回灌失败不影响响应本身 */ }
                }
                return new ParkHttpResponse(
                    relayResponse.Status,
                    new Dictionary<string, string>(relayResponse.Headers, StringComparer.OrdinalIgnoreCase),
                    relayResponse.Text,
                    relayResponse.FinalUri?.AbsoluteUri ?? uri.AbsoluteUri);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { /* 旁路自身超时 → 回退 WebView2 */ }
        catch (InvalidOperationException ex) when (ex.Message.Contains("WAF", StringComparison.OrdinalIgnoreCase))
        {
            // 站点被 CloudFront/WAF 按 IP 拦截：WebView2 与原生请求同样拿不到内容，
            // 直接抛 BLOCKED 快速失败，绝不回退（否则 WAF 页面会挂死 WebView2 导航）。
            throw new SourceError("BLOCKED", "站点已被防护系统拦截（WAF/CloudFront）");
        }
        catch (Exception) { /* 旁路不可用 → 回退 WebView2 */ }

        // 2) 回退既有 WebView2 路径。
        if (_hostWindowHandle == 0) return null;

        AgeGateRule? fallbackGate = null;
        Uri? fallbackGateOrigin = null;
        if (_manifest?.RawManifest["network"] is JsonObject fallbackNetwork &&
            AccessChallengeEngine.ParseConfirmation(fallbackNetwork) is { } fallbackRule)
        {
            fallbackGate = fallbackRule;
            if (fallbackNetwork["origin"] is JsonValue fallbackOriginValue &&
                fallbackOriginValue.TryGetValue<string>(out var fallbackOriginText) &&
                Uri.TryCreate(fallbackOriginText, UriKind.Absolute, out var fallbackOrigin))
                fallbackGateOrigin = fallbackOrigin;
        }
        _browserFetcher ??= new BrowserFetcher(
            _sourceKey, _manifest?.Domains ?? [], cookies: _cookies, uiContext: _uiContext,
            ageGateRule: fallbackGate, ageGateOrigin: fallbackGateOrigin);
        try
        {
            // WebView2 调用会被派发到 UI 线程；UI 线程忙时任务永不完成，必须硬限时，
            // 否则插件请求会无限悬挂（这正是 relay 引入前的老毛病）。
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bounded.CancelAfter(TimeSpan.FromSeconds(45));
            if (method is "GET" or "HEAD")
            {
                // XHR-style JSON/mobile API GETs are fetched from inside a page that is already
                // sitting on the *same* origin, so the browser sends credentials and no CORS
                // preflight is required. Plain document GETs keep using navigation.
                var wantsJson = headers.TryGetValue("Accept", out var accept) && accept.Contains("json", StringComparison.OrdinalIgnoreCase);
                var apiPath = uri.AbsolutePath.Contains("/api", StringComparison.OrdinalIgnoreCase) ||
                              uri.AbsolutePath.EndsWith(".php", StringComparison.OrdinalIgnoreCase) ||
                              uri.Query.Contains("rest_route", StringComparison.OrdinalIgnoreCase);
                if (wantsJson || apiPath)
                {
                    using var apiBound = CancellationTokenSource.CreateLinkedTokenSource(bounded.Token);
                    apiBound.CancelAfter(TimeSpan.FromSeconds(30));
                    try
                    {
                        var api = await _browserFetcher.FetchJsonViaNavigationAsync(uri, _hostWindowHandle, apiBound.Token)
                            .WaitAsync(TimeSpan.FromSeconds(35), ct).ConfigureAwait(false);
                        if (api != null && api.Body.TrimStart().StartsWith('{')) return api;
                    }
                    catch (OperationCanceledException) when (!bounded.IsCancellationRequested) { }
                }
                return await _browserFetcher.FetchAsync(uri, _hostWindowHandle, bounded.Token)
                    .WaitAsync(TimeSpan.FromSeconds(45), ct).ConfigureAwait(false);
            }
            return await _browserFetcher.FetchWithPayloadAsync(uri, method, headers, body, _hostWindowHandle, bounded.Token)
                .WaitAsync(TimeSpan.FromSeconds(45), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            throw new SourceError("NETWORK", "浏览器请求超时");
        }
        catch (Exception ex)
        {
            throw new SourceError("NETWORK", $"浏览器请求失败：{ex.Message}");
        }
    }

    private async Task<object?> HandleCookiesAsync(JsonElement payload)
    {
        var op = payload.GetProperty("op").GetString();
        var args = payload.GetProperty("args");
        var uri = new Uri(args.GetProperty("url").GetString()!);

        switch (op)
        {
            case "get":
                return _cookies.GetCookies(_sourceKey, uri);
            case "set":
            {
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                if (args.TryGetProperty("cookies", out var cObj) && cObj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in cObj.EnumerateObject())
                        map[kv.Name] = kv.Value.ToString();
                }
                await _cookies.SetCookiesAsync(_sourceKey, uri, map);
                return true;
            }
            case "clear":
                await _cookies.ClearAsync(_sourceKey, uri);
                return true;
            default:
                return null;
        }
    }

    private async Task<object?> HandlePersistAsync(JsonElement payload)
    {
        if (_onPersist is null) return null;
        var flush = payload.TryGetProperty("flush", out var f) && f.ValueKind == JsonValueKind.True;
        var dataNode = payload.TryGetProperty("data", out var d)
            ? JsonNode.Parse(d.GetRawText()) as JsonObject ?? []
            : [];
        await _onPersist(_sourceKey, dataNode, flush);
        return null;
    }

    public Task WaitPendingBridgeCallsAsync() => Task.WhenAll(_bridgeTasks.Keys);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        await WaitPendingBridgeCallsAsync();
        if (_browserFetcher is not null)
        {
            await _browserFetcher.DisposeAsync();
            _browserFetcher = null;
        }
        if (_webView is not null)
        {
            _webView.WebMessageReceived -= OnWebMessageReceived;
            _webView = null;
        }
        _controller?.Close();
        _controller = null;
        _lifetime.Dispose();
    }
}
