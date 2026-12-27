using System.Text.Json;
using Park.Core.Configuration;
using Park.Core.Diagnostics;
using Park.Core.Filtering;
using Park.Core.Lifecycle;
using Park.Core.Models;
using Park.Core.Localization;
using Park.Engine.Images;
using Park.Engine.Network;
using Park.Engine.Runtime;
using Park.Engine.Sources;
using Park.Library;

namespace Park.App.Services;

public sealed class AppHost
{
    public static AppHost Instance { get; } = new();

    public ParkDatabase Database { get; private set; } = null!;
    public LibraryStore Library { get; private set; } = null!;
    public BackupService Backups { get; private set; } = null!;
    public DownloadCoordinator Downloads { get; private set; } = null!;
    public SourceCookieStore Cookies { get; private set; } = null!;
    public ParkHttpService Http { get; private set; } = null!;
    public ImagePipeline Images { get; private set; } = null!;
    public WebViewJsEngine JsEngine { get; private set; } = null!;
    public SourceManager Sources { get; private set; } = null!;
    public SubscriptionChecks Subscriptions { get; private set; } = null!;
    public DesktopShutdown Shutdown { get; private set; } = null!;

    public BlockRuleEngine CurrentBlockEngine { get; private set; } = new([]);

    private bool _initialized;

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        AppPaths.EnsureDirectories();

        Database = new ParkDatabase();
        await Database.InitializeAsync();
        await AppLog.Instance.InitializeAsync();
        await AppSettings.Instance.LoadAsync();
        L.Initialize(AppSettings.Instance.Language);
        RebuildBlockEngine();

        AppSettings.Instance.Changed += (domain, key) =>
        {
            if (key == "language")
                L.SetLocale(AppSettings.Instance.Language);
            if (domain == SettingsDomain.Filter)
                RebuildBlockEngine();
        };

        Library = new LibraryStore(Database);

        Downloads = new DownloadCoordinator(Database);
        Downloads.ExecuteVideoAdapter = VideoDownloadService.RunAsync;
        Cookies = new SourceCookieStore();
        await Cookies.LoadAllAsync();

        Http = new ParkHttpService(Cookies);
        Images = new ImagePipeline(Http);

        JsEngine = new WebViewJsEngine(
            Http,
            Cookies,
            onPersist: (key, storeObj, flush) => Sources.HandleRuntimePersistAsync(key, storeObj, flush));

        Sources = new SourceManager(JsEngine, Http, Images, Cookies);
        await Sources.InitializeAsync();
        Subscriptions = new SubscriptionChecks(Database, Sources);
        Subscriptions.Start();
        Backups = new BackupService(Library,Sources.BackupRegistry,
            async () => {
                await Subscriptions.StopAsync();
                await JsEngine.SuspendAsync();
                await Sources.WaitForWritesAsync();
            }, () => {
                JsEngine.Resume();
                Subscriptions.Start();
            },async () => {
                await Cookies.LoadAllAsync();
                await Sources.ReloadStateAsync();
                L.SetLocale(AppSettings.Instance.Language);
                RebuildBlockEngine();
            });

        Downloads.ExecuteAdapter = ExecuteComicDownloadAsync;
        Downloads.ResolveGame = async (key, token) =>
        {
            using var menu = await Sources.GameMenuAsync(key.Source,key.Work,token);
            return await Sources.ResolveGameAsync(menu,key.Edition,key.Channel,null,token);
        };
        await Downloads.LoadFromDatabaseAsync();

        Shutdown = new DesktopShutdown(
            prepare: async () =>
            {
                await Downloads.SuspendAllAsync();
                await Backups.SuspendAsync();
                await Subscriptions.StopAsync();
                await JsEngine.SuspendAsync();
            },
            detach: () => Task.CompletedTask,
            flush: async () =>
            {
                await Library.FlushAsync();
                await AppSettings.Instance.FlushAsync();
            },
            stop: async () =>
            {
                await JsEngine.DisposeAsync();
                Downloads.CloseGameStore();
                Http.Dispose();
                try
                {
                    await Park.Engine.Browser.BrowserRelay.ShutdownAllAsync();
                    var cleanupFailures = Park.Engine.Browser.BrowserRelay.ClearProfileCache();
                    AppLog.Instance.Record(new Dictionary<string, object?>
                    {
                        ["event"] = "shutdown",
                        ["stage"] = "complete",
                        ["outcome"] = cleanupFailures == 0 ? "success" : "failure",
                        ["items"] = cleanupFailures,
                    });
                }
                catch (Exception ex)
                {
                    // 清理失败不能阻止退出，但必须留下可诊断的记录，不能静默吞掉。
                    AppLog.Instance.Record(new Dictionary<string, object?>
                    {
                        ["event"] = "shutdown",
                        ["stage"] = "complete",
                        ["outcome"] = "failure",
                        ["type"] = ex.GetType().Name,
                    });
                }
                await Database.DisposeAsync();
            },
            resume: () =>
            {
                JsEngine.Resume();
                Subscriptions.Start();
                Backups.Resume();
                Downloads.ResumeAll();
                return Task.CompletedTask;
            },
            onFailure: (stage, ex) =>
            {
                // 只记录阶段和异常类型，便于定位退出或重启失败，不记录可能包含本地路径的消息。
                AppLog.Instance.Record(new Dictionary<string, object?>
                {
                    ["event"] = "shutdown",
                    ["action"] = stage,
                    ["outcome"] = "failure",
                    ["type"] = ex.GetType().Name,
                });
            });

        _initialized = true;
        AppLog.Instance.Record(new Dictionary<string, object?>
        {
            ["event"] = "startup",
            ["stage"] = "complete",
            ["outcome"] = "ready",
        });
    }

    private void RebuildBlockEngine()
    {
        var settings = AppSettings.Instance;
        CurrentBlockEngine = new BlockRuleEngine(settings.BlockedTags, works: settings.BlockedIdentities(false), authors: settings.BlockedIdentities(true));
    }

    private async Task ExecuteComicDownloadAsync(DownloadTaskItem task, int pageConcurrency, CancellationToken ct)
    {
        // 启动恢复时 DownloadCoordinator 会在主窗口创建前就把排队任务交给执行器，
        // 此时浏览器宿主句柄还未就绪（InvokeRawAsync 会直接抛 CONFIG）。等宿主窗口就绪后再调用插件。
        while (Sources.HostWindowHandle == 0)
            await Task.Delay(100, ct).ConfigureAwait(false);
        Directory.CreateDirectory(task.DirectoryPath);
        var src = Sources.GetSource(task.Work.Source)?.Manifest;
        var pages = await Sources.FetchChapterPagesAsync(task.Work.Source, task.Work.Id, task.ChapterId, ct);
        if (pages.Count == 0) throw new InvalidDataException();
        // 本地修复：若旧版本已把页面存成 .img（或其他扩展名），按序号识别并直接跳过，
        // 避免续传时重复下载；新页面由下载流程按内容嗅探真实扩展名。
        string PagePath(ChapterPage page)
        {
            var existing = System.IO.Directory.Exists(task.DirectoryPath)
                ? System.IO.Directory.EnumerateFiles(task.DirectoryPath, $"{page.Index:D4}.*").FirstOrDefault()
                : null;
            return existing ?? System.IO.Path.Combine(task.DirectoryPath, $"{page.Index:D4}.img");
        }
        var missing = pages.Where(page => !File.Exists(PagePath(page))).ToArray();
        task.TotalUnits = pages.Count;
        task.CompletedUnits = pages.Count - missing.Length;
        Downloads.NotifyProgress();

        // Atomic pending.json before page downloads, published to pages.json upon full completion per DEVELOPMENT.md
        var pendingPath = Path.Combine(task.DirectoryPath, "pending.json");
        await AppPaths.WriteTextAtomicAsync(pendingPath, JsonSerializer.Serialize(new { total = pages.Count }), ct);

        using var sem = new SemaphoreSlim(pageConcurrency, pageConcurrency);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var workers = missing.Select(async page =>
        {
            await sem.WaitAsync(linkedCts.Token);
            try
            {
                Exception? lastFailure = null;
                // 单页图片获取失败（如 E-Hentai 某个 H@H 节点不可达）时重新解析地址换节点再试，
                // 避免一页失败就取消整个章节（原逻辑会立刻 linkedCts.CancelAsync 让任务失败）。
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        var (pageUrl, pageHeaders) = await Sources.ResolvePageImageAsync(
                            task.Work.Source, task.Work.Id, task.ChapterId, page, linkedCts.Token, attempt);
                        var bytes = await Images.FetchImageBytesAsync(src, pageUrl, pageHeaders, linkedCts.Token);
                        await AppPaths.WriteFileAtomicAsync(MediaFormatSniffer.PathWithExtension(PagePath(page), bytes), bytes, linkedCts.Token);
                        task.MarkUnitCompleted();
                        Downloads.NotifyProgress();
                        return;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        lastFailure = ex;
                    }
                }
                throw lastFailure ?? new InvalidDataException();
            }
            catch
            {
                // Cancel sibling page downloads immediately on first page failure per DEVELOPMENT.md
                await linkedCts.CancelAsync();
                throw;
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(workers);

        var pagesPath = Path.Combine(task.DirectoryPath, "pages.json");
        await AppPaths.WriteTextAtomicAsync(pagesPath, JsonSerializer.Serialize(new { count = pages.Count, completed = true }), ct);
        if (File.Exists(pendingPath)) File.Delete(pendingPath);
    }
}
