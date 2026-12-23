using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Park.App.Controls;
using Park.App.Interop;
using Park.App.Services;
using Park.App.Theme;
using Park.App.Views;
using Park.Core;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Library;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

namespace Park.App.Shell;

public sealed class MainWindow : Window
{
    private readonly WorkItem? _standaloneWork;
    private readonly FavoriteShelfView _shelf = new();
    internal DownloadStatus? DownloadFilter { get; set; }
    internal string? DownloadMediaFilter { get; set; }
    internal Stack<(long Time, string Key)> SubscriptionPages { get; } = new();
    private string _primarySectionTag = "discover";
    private bool _restoringNavigation;
    private readonly Microsoft.UI.System.ThemeSettings _systemTheme;
    private readonly Stack<(Func<FrameworkElement> Build, FrameworkElement? View, TabViewItem? Tab)> _backStack = new();
    private Func<FrameworkElement>? _currentPageBuilder;

    private Grid _rootGrid = null!;
    private Grid? _titleBarBar;
    private Button _backButton = null!;
    private AutoSuggestBox _globalSearchBox = null!;
    private Border _incognitoPill = null!;
    private NavigationView _navView = null!;
    private TabView _workspaceTabs = null!;
    private Border _primaryStageHost = null!;
    private Grid _onboardingOverlay = null!;
    private Grid _lockOverlay = null!;
    private Grid _shutdownOverlay = null!;
    private Grid? _compactPlayer;
    private Border? _videoFrame;

    private static readonly HashSet<MainWindow> OpenWindows = [];
    private static long? _inactiveSince;
    private static DispatcherTimer? _lockTimer;
    private static bool _locked;
    private static bool _promptOnActivation;
    private static bool _unlockPromptOpen;
    private bool _active;
    internal bool IsActiveWindow => _active;
    private bool _closing;
    private bool _allowClose;
    private sealed class RestartAttempt(AppRestartTicket ticket, string previousLaunchMode)
    {
        public AppRestartTicket Ticket { get; } = ticket;
        public string PreviousLaunchMode { get; } = previousLaunchMode;
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private static RestartAttempt? _restartAttempt;
    private static UpdateInstallTicket? _updateTicket;
    private static TaskCompletionSource<bool>? _updateCompletion;
    private static bool _updatePreparing;
    private DataTransferManager? _shareManager;
    private StorageFile? _shareFile;

    internal async Task ShareFileAsync(string path)
    {
        StorageFile file;
        try { file = await StorageFile.GetFileFromPathAsync(path); }
        catch (PathTooLongException)
        {
            // WinRT 可以逐级打开文件夹，完整下载路径可能超过直接查找的长度限制。
            var info = new FileInfo(path);
            var directory = info.Directory!;
            var folder = await StorageFolder.GetFolderFromPathAsync(directory.Root.FullName);
            foreach (var name in Path.GetRelativePath(directory.Root.FullName, directory.FullName)
                                     .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                folder = await folder.GetFolderAsync(name);
            file = await folder.GetFileAsync(info.Name);
        }
        ShareFile(file);
    }

    internal void ShareFile(StorageFile file)
    {
        if (!OpenWindows.Contains(this)) return;
        ClearShareRequest();
        var hwnd = NativeWindowHelper.GetHwnd(this);
        _shareManager = DataTransferManagerInterop.GetForWindow(hwnd);
        _shareFile = file;
        _shareManager.DataRequested += SupplySharedFile;
        try { DataTransferManagerInterop.ShowShareUIForWindow(hwnd); }
        catch { ClearShareRequest(); throw; }
    }

    private void SupplySharedFile(DataTransferManager sender, DataRequestedEventArgs args)
    {
        if (_shareFile is not { } file) return;
        try
        {
            args.Request.Data.Properties.Title = file.Name;
            args.Request.Data.SetStorageItems([file], true);
        }
        finally { ClearShareRequest(); }
    }

    private void ClearShareRequest()
    {
        if (_shareManager is not null) _shareManager.DataRequested -= SupplySharedFile;
        _shareManager = null;
        _shareFile = null;
    }

    public MainWindow(WorkItem? standaloneWork = null)
    {
        _standaloneWork = standaloneWork;
        Title = $"{L.Tr("仓鼠站")} v{PublicContract.AppVersion}";

        _systemTheme = Microsoft.UI.System.ThemeSettings.CreateForWindowId(AppWindow.Id);
        ParkTheme.HighContrast = _systemTheme.HighContrast;
        ParkTheme.Refresh();
        ApplyBackdrop();

        var hwnd = NativeWindowHelper.GetHwnd(this);
        if (AppHost.Instance.Sources.HostWindowHandle == 0)
        {
            AppHost.Instance.Sources.HostWindowHandle = hwnd;
        }

        NativeWindowHelper.ResizeWindow(this, standaloneWork is null ? 1440 : 1180, standaloneWork is null ? 900 : 840);

        if (OpenWindows.Count == 0) _promptOnActivation = _locked = AppSettings.Instance.AppLock;
        BuildShellLayout();
        ApplySecurityAndTheme();
        OpenWindows.Add(this);
        if (standaloneWork is null) AppUpdateService.StartBackgroundCheck();

        AppSettings.Instance.Changed += OnSettingsChanged;
        L.LocaleChanged += RefreshShellLocale;
        _systemTheme.Changed += OnContrastChanged;
        Activated += OnWindowActivated;

        var appWindow = NativeWindowHelper.GetAppWindow(this);
        appWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Branding", "app.ico"));
        appWindow.Changed += (_, change) =>
        {
            if (change.DidPresenterChange && appWindow.Presenter.Kind != AppWindowPresenterKind.CompactOverlay)
                RestorePlayerLayout();
        };
        appWindow.Closing += OnAppWindowClosing;
        Closed += (_, _) =>
        {
            ClearShareRequest();
            OpenWindows.Remove(this);
            AppSettings.Instance.Changed -= OnSettingsChanged;
            L.LocaleChanged -= RefreshShellLocale;
            _systemTheme.Changed -= OnContrastChanged;
            if (OpenWindows.Count == 0) StopLockTimer();
        };
    }

    internal WorkNavigationCallbacks CreateCallbacks() => new(
        OpenWork: (work, backgroundTab) =>
        {
            if (backgroundTab)
            {
                OpenWorkInTab(work, selectImmediately: false);
            }
            else
            {
                OpenWork(work);
            }
        },
        OpenInNewWindow: work =>
        {
            var win = new MainWindow(standaloneWork: work);
            win.Activate();
        },
        SearchTagInSource: (sourceKey, keyword, filters) =>
        {
            OpenSource(sourceKey, keyword, filters);
        });

    private void BuildShellLayout()
    {
        var c = ParkTheme.Current;
        _rootGrid = new Grid
        {
            Background = c.Surface,
            FlowDirection = L.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Global Ctrl+K & Alt+Left keyboard accelerators
        var ctrlK = new KeyboardAccelerator { Key = VirtualKey.K, Modifiers = VirtualKeyModifiers.Control };
        ctrlK.Invoked += (_, e) =>
        {
            e.Handled = true;
            if (!IsGated) _globalSearchBox.Focus(FocusState.Programmatic);
        };
        _rootGrid.KeyboardAccelerators.Add(ctrlK);

        var altLeft = new KeyboardAccelerator { Key = VirtualKey.Left, Modifiers = VirtualKeyModifiers.Menu };
        altLeft.Invoked += (_, e) =>
        {
            if (!IsGated && _backStack.Count > 0)
            {
                e.Handled = true;
                NavigateBack();
            }
        };
        _rootGrid.KeyboardAccelerators.Add(altLeft);

        // 1. Custom 48px Immersive TitleBar（高度对齐系统拖拽带 Tall）
        var titleBar = BuildTitleBar(c);
        _titleBarBar = titleBar;
        Grid.SetRow(titleBar, 0);
        _rootGrid.Children.Add(titleBar);

        // 2. Adaptive Workspace Body
        if (_standaloneWork is not null)
        {
            _primaryStageHost = new Border
            {
                Background = c.Workspace,
                Padding = new Thickness(0),
            };
            Grid.SetRow(_primaryStageHost, 1);
            _rootGrid.Children.Add(_primaryStageHost);
        }
        else
        {
            _navView = BuildNavigationView(c);
            Grid.SetRow(_navView, 1);
            _rootGrid.Children.Add(_navView);
        }

        // Overlays: Onboarding (18+ gate), AppLock (Windows Hello), Graceful Shutdown
        _onboardingOverlay = BuildOnboardingOverlay(c);
        Grid.SetRowSpan(_onboardingOverlay, 2);
        _rootGrid.Children.Add(_onboardingOverlay);

        _lockOverlay = BuildLockOverlay(c);
        Grid.SetRowSpan(_lockOverlay, 2);
        _rootGrid.Children.Add(_lockOverlay);

        _shutdownOverlay = BuildShutdownOverlay(c);
        Grid.SetRowSpan(_shutdownOverlay, 2);
        _rootGrid.Children.Add(_shutdownOverlay);

        Content = _rootGrid;
        NativeWindowHelper.ConfigureCustomTitleBar(this, _titleBarBar, c.IsDark);

        RefreshOverlaysVisibility();
        if (_standaloneWork is null) SelectPrimarySection("discover", domainFilter: null);
        else NavigatePrimary(() => WorkDetailAndReadersViews.CreateWorkDetailView(_standaloneWork, this, CreateCallbacks()), recordHistory: false);
    }

    private Grid BuildTitleBar(ParkBrushScheme c)
    {
        var bar = new Grid
        {
            Height = 48,
            Padding = new Thickness(10, 0, 148, 0),
            ColumnSpacing = 10,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
        };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _backButton = new Button
        {
            Content = new FontIcon { Glyph = "\uE72B", FontSize = 14 },
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
            Width = 34,
            Height = 32,
            CornerRadius = new CornerRadius(6),
            IsEnabled = _backStack.Count > 0,
            Opacity = _backStack.Count > 0 ? 1.0 : 0.4,
        };
        ToolTipService.SetToolTip(_backButton, L.Tr("返回"));
        _backButton.Click += (_, _) => NavigateBack();
        Grid.SetColumn(_backButton, 0);
        bar.Children.Add(_backButton);

        var brandRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        brandRow.Children.Add(new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Background = c.Primary,
            Child = new Image
            {
                Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Branding", "app_icon.png"), UriKind.Absolute)),
                Stretch = Stretch.UniformToFill,
            },
        });
        brandRow.Children.Add(new TextBlock
        {
            Text = L.Tr("仓鼠站"),
            FontFamily = ParkTheme.SansFont,
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = c.OnSurface,
            VerticalAlignment = VerticalAlignment.Center,
        });
        brandRow.Children.Add(new TextBlock
        {
            Text = "v" + PublicContract.AppVersion,
            FontFamily = ParkTheme.SansFont,
            FontSize = 11,
            Foreground = c.OnSurfaceVariant,
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(brandRow, 1);
        bar.Children.Add(brandRow);

        var centerTools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

        _globalSearchBox = new AutoSuggestBox
        {
            Width = 400,
            PlaceholderText = L.Tr("全局搜索、粘贴链接或输入番号 (Ctrl+K)"),
            QueryIcon = new SymbolIcon(Symbol.Find),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _globalSearchBox.QuerySubmitted += (_, args) =>
        {
            var q = args.QueryText?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(q)) return;

            var direct = AppHost.Instance.Sources.TryResolveDirectInput(q);
            if (direct is var (srcRec, workId))
            {
                var stub = new WorkItem(srcRec.Key, workId, workId, string.Empty, string.Empty, false, null, null, null, null, null, string.Empty, srcRec.Manifest.Category, string.Empty, null, string.Empty, string.Empty, srcRec.Manifest.Type, null, [], [], null, []);
                NavigatePrimary(() => WorkDetailAndReadersViews.CreateWorkDetailView(stub, this, CreateCallbacks()));
                return;
            }

            SearchAcrossSources(q);
        };
        centerTools.Children.Add(_globalSearchBox);

        // Incognito status capsule in titlebar (non-layout-shifting!)
        _incognitoPill = new Border
        {
            Background = c.SecondaryContainer,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 4, 10, 4),
            Visibility = AppSettings.Instance.Incognito ? Visibility.Visible : Visibility.Collapsed,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new FontIcon { Glyph = "\uED1A", FontSize = 13, Foreground = c.OnSecondaryContainer },
                    new TextBlock
                    {
                        Text = L.Tr("无痕浏览"),
                        FontSize = 12,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = c.OnSecondaryContainer,
                    },
                },
            },
        };
        _incognitoPill.PointerPressed += (_, _) => AppSettings.Instance.Incognito = false;
        centerTools.Children.Add(_incognitoPill);

        Grid.SetColumn(centerTools, 3);
        bar.Children.Add(centerTools);

        bar.Loaded += (_, _) => UpdateTitleBarPassthrough();
        bar.SizeChanged += (_, _) => UpdateTitleBarPassthrough();
        return bar;
    }

    private void UpdateTitleBarPassthrough()
    {
        if (_backButton is null || _globalSearchBox is null || _incognitoPill is null) return;
        try
        {
            NativeWindowHelper.SetTitleBarPassthroughRegions(this, _backButton, _globalSearchBox, _incognitoPill);
        }
        catch
        {
            // 个别系统上标题栏区域不可用，忽略即可，不影响其它功能。
        }
    }

    private NavigationView BuildNavigationView(ParkBrushScheme c)
    {
        var nav = new NavigationView
        {
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = false,
            PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
            CompactModeThresholdWidth = 0,
            ExpandedModeThresholdWidth = 840,
            OpenPaneLength = 228,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
        };

        PopulateNavigation(nav);

        void OpenSection(NavigationViewItem? item, bool reenter)
        {
            if (_restoringNavigation || item?.Tag is not string tag) return;
            if (tag == _primarySectionTag && (!reenter || (_backStack.Count == 0 && _workspaceTabs.SelectedIndex <= 0))) return;
            if (tag.StartsWith("domain:", StringComparison.Ordinal))
            {
                SelectPrimarySection("discover", tag[7..]);
            }
            else
            {
                SelectPrimarySection(tag, null);
            }
        }
        nav.SelectionChanged += (_, args) => OpenSection(args.SelectedItemContainer as NavigationViewItem, false);
        nav.ItemInvoked += (_, args) => OpenSection(args.InvokedItemContainer as NavigationViewItem, true);

        // Multi-tab workspace inside NavigationView content
        _workspaceTabs = new TabView
        {
            IsAddTabButtonVisible = false,
            TabWidthMode = TabViewWidthMode.Equal,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = c.Workspace,
        };
        _workspaceTabs.TabCloseRequested += (_, e) =>
        {
            if (_workspaceTabs.TabItems.IndexOf(e.Tab) > 0)
            {
                _workspaceTabs.TabItems.Remove(e.Tab);
            }
        };

        _primaryStageHost = new Border
        {
            Background = c.Workspace,
            CornerRadius = new CornerRadius(12, 0, 0, 0),
        };

        var mainTab = new TabViewItem
        {
            Header = L.Tr("工作区"),
            IconSource = new FontIconSource { Glyph = "\uE80F" },
            IsClosable = false,
            Content = _primaryStageHost,
        };
        _workspaceTabs.TabItems.Add(mainTab);
        _workspaceTabs.SelectedIndex = 0;

        nav.Content = _workspaceTabs;
        return nav;
    }

    private static void PopulateNavigation(NavigationView nav)
    {
        var discoverItem = new NavigationViewItem
        {
            Content = L.Tr("发现"),
            Tag = "discover",
            Icon = new FontIcon { Glyph = "\uE805" },
            SelectsOnInvoked = true,
        };

        foreach (var domainKey in AppSettings.Instance.DomainOrder)
        {
            discoverItem.MenuItems.Add(new NavigationViewItem
            {
                Content = L.DomainDisplayName(domainKey),
                Tag = $"domain:{domainKey}",
                Icon = new FontIcon { Glyph = "\uE8B7", FontSize = 13 },
            });
        }

        nav.MenuItems.Add(discoverItem);
        nav.MenuItems.Add(new NavigationViewItem
        {
            Content = L.Tr("收藏"),
            Tag = "library",
            Icon = new FontIcon { Glyph = "\uE8F1" },
        });
        nav.MenuItems.Add(new NavigationViewItem
        {
            Content = L.Tr("下载"),
            Tag = "downloads",
            Icon = new FontIcon { Glyph = "\uE896" },
        });
        nav.MenuItems.Add(new NavigationViewItem
        {
            Content = L.Tr("订阅"),
            Tag = "subscriptions",
            Icon = new FontIcon { Glyph = "\uE787" },
        });

        nav.FooterMenuItems.Add(new NavigationViewItem
        {
            Content = L.Tr("站点管理"),
            Tag = "sources",
            Icon = new FontIcon { Glyph = "\uE774" },
        });
        nav.FooterMenuItems.Add(new NavigationViewItem
        {
            Content = L.Tr("设置"),
            Tag = "settings",
            Icon = new FontIcon { Glyph = "\uE713" },
        });
    }

    internal void SearchAcrossSources(string keyword, string? category = null, bool metadataOnly = false)
    {
        if (category != null && _primaryStageHost.Child is FrameworkElement directory)
            _currentPageBuilder = () => directory;
        var results = DiscoverAndSearchViews.CreateAggregateSearchView(keyword, CreateCallbacks(), this, category, metadataOnly);
        NavigatePrimary(() => results);
    }

    public void OpenWorkInTab(WorkItem work, bool selectImmediately)
    {
        var tabContent = WorkDetailAndReadersViews.CreateWorkDetailView(work, this, CreateCallbacks());
        var tab = new TabViewItem
        {
            Tag = work,
            Header = work.Title.Length > 24 ? work.Title[..24] + "…" : work.Title,
            IconSource = new FontIconSource { Glyph = ParkKit.MediaSemanticGlyph(work.MediaKind) },
            IsClosable = true,
            Content = new Border
            {
                Background = ParkTheme.Current.Workspace,
                Child = tabContent,
            },
        };
        _workspaceTabs.TabItems.Add(tab);
        if (selectImmediately)
            _workspaceTabs.SelectedItem = tab;
    }

    internal void OpenWork(WorkItem work, FrameworkElement? returnView = null)
    {
        // 视频类作品点击卡片直接进播放器：先异步取详情（含线路解析/年龄门），再原地换成播放器；
        // 失败时退回详情页入口的加载态，避免用户停在空白页。
        if (work.MediaKind == "video")
        {
            NavigatePrimary(() => DirectPlayView(work), recordHistory: true, returnView: returnView);
            return;
        }
        NavigatePrimary(() => WorkDetailAndReadersViews.CreateWorkDetailView(work, this, CreateCallbacks()), recordHistory: true, returnView: returnView);
    }

    private FrameworkElement DirectPlayView(WorkItem work)
    {
        var host = new Grid { Padding = new Thickness(24) };
        var ring = new ProgressRing { IsActive = true, Width = 40, Height = 40, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        host.Children.Add(ring);

        async Task LoadAsync()
        {
            try
            {
                var detail = await AppHost.Instance.Sources.FetchDetailAsync(work.Source, work.Id, work,
                    review: (page, replay, token) => SiteReview.ShowAsync(host, this, page, replay, token, work.Source));
                if (detail.EffectiveChapters.Count == 0)
                {
                    host.DispatcherQueue.TryEnqueue(() => NavigatePrimary(
                        () => WorkDetailAndReadersViews.CreateWorkDetailView(work, this, CreateCallbacks(), detail), recordHistory: true));
                    return;
                }
                var target = PlaybackResolver.Resolve(detail, null, new Dictionary<string, ChapterProgressSnapshot>());
                host.DispatcherQueue.TryEnqueue(() =>
                {
                    host.Children.Clear();
                    host.Padding = new Thickness(0);
                    host.Children.Add(WorkDetailAndReadersViews.CreateMediaPlayerView(detail, target.ChapterId, target.ChapterTitle, target.PositionSeconds, this));
                });
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException) return;
                host.DispatcherQueue.TryEnqueue(() =>
                {
                    host.Children.Clear();
                    host.Children.Add(ParkKit.EmptyState("\uE783", L.Tr("加载失败"), ex.Message,
                        ParkKit.TonalButton(L.Tr("重试"), "\uE72C", onClick: () => _ = LoadAsync())));
                });
            }
        }

        host.Loaded += (_, _) => _ = LoadAsync();
        return host;
    }

    internal void OpenSource(string source, string? keyword = null, System.Text.Json.Nodes.JsonObject? filters = null,
        string? link = null, WorkPage? initialPage = null, string? category = null, FrameworkElement? returnView = null,
        bool focusSearch = false)
    {
        var list = DiscoverAndSearchViews.CreateSourceBrowseView(source, keyword, CreateCallbacks(), this, filters, link, initialPage, category, focusSearch);
        NavigatePrimary(() => list, recordHistory: true, returnView: returnView);
    }

    public void NavigatePrimary(Func<FrameworkElement> pageBuilder, bool recordHistory = true) =>
        NavigatePrimary(pageBuilder, recordHistory, null);

    internal void NavigatePrimary(Func<FrameworkElement> pageBuilder, bool recordHistory, FrameworkElement? returnView)
    {
        if (recordHistory && _currentPageBuilder is not null)
        {
            var tab = returnView is not null && _workspaceTabs.SelectedIndex > 0 ? _workspaceTabs.SelectedItem as TabViewItem : null;
            var retained = tab is not null ? _primaryStageHost.Child as FrameworkElement :
                ReferenceEquals(_primaryStageHost.Child, returnView) ? returnView : null;
            _backStack.Push((_currentPageBuilder, retained, tab));
        }
        _currentPageBuilder = pageBuilder;
        _primaryStageHost.Child = pageBuilder();
        if (_workspaceTabs is not null)
            _workspaceTabs.SelectedIndex = 0;
        UpdateBackButtonState();
    }

    internal void OpenSubscriptionSettings() =>
        NavigatePrimary(() => LibraryAndSettingsViews.CreateSubscriptionsView(this, CreateCallbacks(),
            LibraryAndSettingsViews.SubscriptionSection.Targets));

    public void NavigateBackFromView() => NavigateBack();

    private void NavigateBack()
    {
        if (_backStack.Count == 0) return;
        var prev = _backStack.Pop();
        _currentPageBuilder = prev.Build;
        _primaryStageHost.Child = prev.View ?? prev.Build();
        if (prev.Tab is not null && _workspaceTabs.TabItems.Contains(prev.Tab)) _workspaceTabs.SelectedItem = prev.Tab;
        UpdateBackButtonState();
    }

    private void UpdateBackButtonState()
    {
        if (_backButton is null) return;
        _backButton.IsEnabled = _backStack.Count > 0;
        _backButton.Opacity = _backStack.Count > 0 ? 1.0 : 0.4;
    }

    private void SelectPrimarySection(string section, string? domainFilter)
    {
        void OpenHistory(HistoryDomainScope? scope)
        {
            var history = new FavoriteShelfView(showHistory: true, historyScope: scope);
            NavigatePrimary(() => history.Create(CreateCallbacks(), this));
        }
        _primarySectionTag = domainFilter is null ? section : "domain:" + domainFilter;
        _backStack.Clear();

        FrameworkElement Discover() => DiscoverAndSearchViews.CreateDiscoverView(
                domainFilter,
                CreateCallbacks(),
                onSelectDomain: d => SelectPrimarySection("discover", d),
                onOpenSource: (src, category) => OpenSource(src.Key, category: category, returnView: _primaryStageHost.Child as FrameworkElement),
                onOpenRankings: () => NavigatePrimary(() => DiscoverAndSearchViews.CreateRankingsView(CreateCallbacks())),
                onOpenReverseSearch: () => NavigatePrimary(() => DiscoverAndSearchViews.CreateReverseSearchView(this)),
                onOpenHistory: OpenHistory,
                onReferenceSearch: (keyword, category) => SearchAcrossSources(keyword, category, metadataOnly: true),
                onDomainSearch: (keyword, category) => SearchAcrossSources(keyword, category),
                onSearchSource: src => OpenSource(src.Key, returnView: _primaryStageHost.Child as FrameworkElement, focusSearch: true));
        Func<FrameworkElement> builder = section switch
        {
            "library" => () => _shelf.Create(CreateCallbacks(), this),
            "downloads" => () => LibraryAndSettingsViews.CreateDownloadsView(this, CreateCallbacks()),
            "subscriptions" => () => LibraryAndSettingsViews.CreateSubscriptionsView(this, CreateCallbacks()),
            "sources" => () => LibraryAndSettingsViews.CreateSourceManageView(
                src => OpenSource(src.Key)),
            "settings" => () => LibraryAndSettingsViews.CreateSettingsView(this),
            _ => Discover,
        };

        NavigatePrimary(builder, recordHistory: false);
    }

    private Grid BuildOnboardingOverlay(ParkBrushScheme c)
    {
        var overlay = new Grid
        {
            Background = c.Surface,
            Visibility = Visibility.Collapsed,
        };

        var card = new StackPanel
        {
            MaxWidth = 520,
            Spacing = 20,
            Padding = new Thickness(36),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = c.Card,
            CornerRadius = new CornerRadius(20),
            BorderBrush = c.OutlineVariant,
            BorderThickness = new Thickness(1),
        };

        var settings = AppSettings.Instance;
        var stage = settings.AdultConfirmed ? 1 : 0;
        var interests = settings.HomeCategories.Count == 0
            ? settings.DomainOrder.ToHashSet(StringComparer.Ordinal) : settings.HomeCategories.ToHashSet(StringComparer.Ordinal);
        var appLock = settings.AppLock;

        void ShowStage()
        {
            card.Children.Clear();
            card.Children.Add(ParkKit.PageHeader(stage switch
            {
            0 => L.Tr("仓鼠站"),
                1 => L.Tr("隐私偏好"),
                _ => L.Tr("感兴趣的分类"),
            }, 28));
            if (stage == 0)
            {
                card.Children.Add(new TextBlock { Text = L.Tr("本应用仅面向已满 18 周岁的成年人，请在当地法律允许范围内使用。"),
                    TextWrapping = TextWrapping.Wrap });
                card.Children.Add(ParkKit.PrimaryButton(L.Tr("我已满 18 周岁并进入"), "\uE73E", () =>
                {
                    settings.AdultConfirmed = true;
                    stage = 1;
                    ShowStage();
                }));
            }
            else if (stage == 1)
            {
                var covers = new CheckBox { Content = L.Tr("模糊封面"), IsChecked = settings.BlurCovers };
                var capture = new CheckBox { Content = L.Tr("安全屏幕"), IsChecked = settings.SecureScreen };
                var identity = new CheckBox { Content = L.Tr("应用锁"), IsChecked = appLock };
                covers.Click += (_, _) => settings.BlurCovers = covers.IsChecked == true;
                capture.Click += (_, _) => settings.SecureScreen = capture.IsChecked == true;
                card.Children.Add(covers);
                card.Children.Add(capture);
                card.Children.Add(identity);
                var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
                card.Children.Add(error);
                card.Children.Add(ParkKit.PrimaryButton(L.Tr("下一步"), "\uE76C", async () =>
                {
                    card.IsHitTestVisible = false;
                    try
                    {
                        if (identity.IsChecked == true && !appLock &&
                            !await NativeWindowHelper.AuthenticateWindowsHelloAsync(this, L.Tr("验证身份以开启应用锁")))
                        {
                            identity.IsChecked = false;
                            error.Text = L.Tr("未完成：{items}").Replace("{items}", L.Tr("应用锁"));
                            return;
                        }
                        appLock = identity.IsChecked == true;
                        stage = 2;
                        ShowStage();
                    }
                    finally { card.IsHitTestVisible = true; }
                }));
            }
            else
            {
                var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
                var saving = false;
                async Task Complete(bool skip)
                {
                    if (saving || (!skip && interests.Count == 0)) return;
                    saving = true;
                    card.IsHitTestVisible = false;
                    try
                    {
                        settings.AppLock = appLock;
                        settings.HomeCategories = skip ? [] : settings.DomainOrder.Where(interests.Contains).ToArray();
                        await settings.FlushAsync();
                        settings.Onboarded = true;
                        await settings.FlushAsync();
                        if (_standaloneWork is null) SelectPrimarySection("discover", null);
                        RefreshOverlaysVisibility();
                    }
                    catch { settings.Onboarded = false; error.Text = L.Tr("保存失败，请重试"); }
                    finally { saving = false; card.IsHitTestVisible = true; }
                }
                var finish = ParkKit.PrimaryButton(L.Tr("完成"), "\uE73E", async () => await Complete(false));
                finish.IsEnabled = interests.Count > 0;
                foreach (var id in settings.DomainOrder)
                {
                    var choice = new CheckBox { Content = L.DomainDisplayName(id), IsChecked = interests.Contains(id) };
                    choice.Checked += (_, _) => { interests.Add(id); finish.IsEnabled = true; };
                    choice.Unchecked += (_, _) => { interests.Remove(id); finish.IsEnabled = interests.Count > 0; };
                    card.Children.Add(choice);
                }
                card.Children.Add(ParkKit.TonalButton(L.Tr("上一步"), onClick: () => { stage = 1; ShowStage(); }));
                card.Children.Add(ParkKit.TonalButton(L.Tr("跳过"), onClick: async () => await Complete(true)));
                card.Children.Add(error);
                card.Children.Add(finish);
            }
        }
        ShowStage();
        overlay.Children.Add(new ScrollViewer { Content = card, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(12) });
        return overlay;
    }

    private Grid BuildLockOverlay(ParkBrushScheme c)
    {
        var overlay = new Grid
        {
            Background = c.Surface,
            Visibility = Visibility.Collapsed,
        };

        var panel = new StackPanel
        {
            Spacing = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(new FontIcon
        {
            Glyph = "\uE72E",
            FontSize = 42,
            Foreground = c.Primary,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = L.Tr("Zeta 已锁定"),
            FontFamily = ParkTheme.SerifFont,
            FontSize = 24,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = c.OnSurface,
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        var unlockBtn = ParkKit.PrimaryButton(L.Tr("Windows Hello 解锁"), "\uE928", async () => await VerifyUnlockAsync());
        unlockBtn.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(unlockBtn);

        overlay.Children.Add(panel);
        return overlay;
    }

    private static Grid BuildShutdownOverlay(ParkBrushScheme c)
    {
        var overlay = new Grid
        {
            Background = c.Surface,
            Opacity = 0.94,
            Visibility = Visibility.Collapsed,
        };
        var sp = new StackPanel
        {
            Spacing = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        sp.Children.Add(new ProgressRing { IsActive = true, Width = 36, Height = 36 });
        sp.Children.Add(new TextBlock
        {
            Text = L.Tr("正在安全保存数据并关闭运行时…"),
            FontFamily = ParkTheme.SansFont,
            FontSize = 14,
            Foreground = c.OnSurface,
        });
        overlay.Children.Add(sp);
        return overlay;
    }

    private void RefreshOverlaysVisibility()
    {
        if (_onboardingOverlay is null) return;
        var needsOnboarding = !AppSettings.Instance.AdultConfirmed || !AppSettings.Instance.Onboarded;
        _onboardingOverlay.Visibility = needsOnboarding ? Visibility.Visible : Visibility.Collapsed;
        _lockOverlay.Visibility = (!needsOnboarding && _locked) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var child in _rootGrid.Children.Take(2))
            child.Visibility = IsGated ? Visibility.Collapsed : Visibility.Visible;
        if (_compactPlayer is not null) _compactPlayer.Visibility = IsGated ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void TogglePlayerOverlay(Border frame)
    {
        if (IsGated) return;
        if (_compactPlayer is not null)
        {
            NativeWindowHelper.ToggleCompactOverlay(this);
            RestorePlayerLayout();
            return;
        }
        if (frame.Child is not MediaPlayerElement player || !NativeWindowHelper.ToggleCompactOverlay(this)) return;
        _videoFrame = frame;
        frame.Child = null;
        _compactPlayer = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
        _compactPlayer.Children.Add(player);
        var restore = ParkKit.TonalButton(L.Tr("置顶画中画"), "\uE8A7", onClick: () => TogglePlayerOverlay(frame));
        restore.HorizontalAlignment = HorizontalAlignment.Right;
        restore.VerticalAlignment = VerticalAlignment.Top;
        _compactPlayer.Children.Add(restore);
        Grid.SetRowSpan(_compactPlayer, 2);
        _rootGrid.Children.Insert(_rootGrid.Children.IndexOf(_onboardingOverlay), _compactPlayer);
    }

    private void RestorePlayerLayout()
    {
        if (_compactPlayer is not { } layer || _videoFrame is not { } frame) return;
        var player = layer.Children[0];
        layer.Children.RemoveAt(0);
        _rootGrid.Children.Remove(layer);
        frame.Child = player;
        _compactPlayer = null;
        _videoFrame = null;
    }

    internal bool IsGated => _locked || !AppSettings.Instance.AdultConfirmed || !AppSettings.Instance.Onboarded || _closing;

    private static void StopLockTimer()
    {
        _lockTimer?.Stop();
        _inactiveSince = null;
    }

    private static void SetLocked(bool value)
    {
        StopLockTimer();
        _promptOnActivation = _locked = value;
        if (value) DesktopAudio.Pause();
        foreach (var window in OpenWindows)
        {
            window.RefreshOverlaysVisibility();
            window.ApplySecurityAndTheme();
        }
    }

    private async Task VerifyUnlockAsync()
    {
        if (!_locked || _unlockPromptOpen || !AppSettings.Instance.Onboarded || !AppSettings.Instance.AdultConfirmed) return;
        _promptOnActivation = false;
        _unlockPromptOpen = true;
        try
        {
            if (await NativeWindowHelper.AuthenticateWindowsHelloAsync(this, L.Tr("验证身份以解锁 Zeta")) && OpenWindows.Contains(this))
                SetLocked(false);
        }
        finally { _unlockPromptOpen = false; }
    }

    private void ApplySecurityAndTheme()
    {
        var secure = AppSettings.Instance.SecureScreen || AppSettings.Instance.AppLock || _locked;
        NativeWindowHelper.ApplySecureScreen(this, secure);
        if (_rootGrid is not null)
        {
            _rootGrid.RequestedTheme = ParkTheme.Current.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        }
    }

    private void ApplyBackdrop()
    {
        SystemBackdrop = !ParkTheme.HighContrast && MicaController.IsSupported()
            ? new MicaBackdrop { Kind = MicaKind.BaseAlt } : null;
    }

    private void OnContrastChanged(Microsoft.UI.System.ThemeSettings settings, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ParkTheme.HighContrast = _systemTheme.HighContrast;
            ApplyBackdrop();
            RefreshWindowTheme();
        });
    }

    private void OnSettingsChanged(SettingsDomain domain, string key)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_incognitoPill is not null)
            {
                _incognitoPill.Visibility = AppSettings.Instance.Incognito ? Visibility.Visible : Visibility.Collapsed;
                UpdateTitleBarPassthrough();
            }

            if (key is "secureScreen" or "appLock")
                ApplySecurityAndTheme();
            if (key == "appLock" && !AppSettings.Instance.AppLock) SetLocked(false);
            if (key is "adultConfirmed" or "onboarded") RefreshOverlaysVisibility();
            if (key == "domainOrder" && _navView?.MenuItems.OfType<NavigationViewItem>()
                .FirstOrDefault(item => Equals(item.Tag, "discover")) is { } discover)
            {
                var items = discover.MenuItems;
                var order = AppSettings.Instance.DomainOrder;
                for (var i = 0; i < order.Count; i++)
                {
                    var item = items.OfType<NavigationViewItem>().FirstOrDefault(child => Equals(child.Tag, "domain:" + order[i]));
                    if (item == null || items.IndexOf(item) == i) continue;
                    items.Remove(item);
                    items.Insert(i, item);
                }
            }

            if (key is "themeMode" or "seedColor" or "useSystemAccent")
                RefreshWindowTheme();
        });
    }

    private void RefreshWindowTheme()
    {
        ParkTheme.Refresh();
        _rootGrid.RequestedTheme = ParkTheme.Current.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        NativeWindowHelper.ConfigureCustomTitleBar(this, _titleBarBar, ParkTheme.Current.IsDark);
    }

    private void RefreshShellLocale()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!OpenWindows.Contains(this) || _closing) return;
            _rootGrid.FlowDirection = L.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            ToolTipService.SetToolTip(_backButton, L.Tr("返回"));
            _globalSearchBox.PlaceholderText = L.Tr("全局搜索、粘贴链接或输入番号 (Ctrl+K)");
            ((StackPanel)_incognitoPill.Child).Children.OfType<TextBlock>().Single().Text = L.Tr("无痕浏览");

            if (_standaloneWork is null)
            {
                var selected = (_navView.SelectedItem as NavigationViewItem)?.Tag as string;
                var expanded = ((NavigationViewItem)_navView.MenuItems[0]).IsExpanded;
                _restoringNavigation = true;
                try
                {
                    _navView.MenuItems.Clear();
                    _navView.FooterMenuItems.Clear();
                    PopulateNavigation(_navView);
                    var discover = (NavigationViewItem)_navView.MenuItems[0];
                    discover.IsExpanded = expanded;
                    _navView.SelectedItem = _navView.MenuItems.Concat(_navView.FooterMenuItems)
                        .Concat(discover.MenuItems).OfType<NavigationViewItem>()
                        .FirstOrDefault(item => Equals(item.Tag, selected));
                }
                finally { _restoringNavigation = false; }
                ((TabViewItem)_workspaceTabs.TabItems[0]).Header = L.Tr("工作区");
                foreach (var tab in _workspaceTabs.TabItems.OfType<TabViewItem>())
                    if (tab.Tag is WorkItem work && tab.Content is Border host)
                        host.Child = WorkDetailAndReadersViews.CreateWorkDetailView(work, this, CreateCallbacks());
            }

            UpdateTitleBarPassthrough();
            if (_primaryStageHost.Child is ReaderSurface reader) reader.RefreshLabels?.Invoke();
            else if (_currentPageBuilder is not null) _primaryStageHost.Child = _currentPageBuilder();
            if (_compactPlayer?.Children.OfType<Button>().FirstOrDefault() is { } restore)
                ParkKit.SetTonalButtonLabel(restore, L.Tr("置顶画中画"));

            var c = ParkTheme.Current;
            RefreshOverlay(ref _onboardingOverlay, BuildOnboardingOverlay(c));
            RefreshOverlay(ref _lockOverlay, BuildLockOverlay(c));
            RefreshOverlay(ref _shutdownOverlay, BuildShutdownOverlay(c));
            RefreshOverlaysVisibility();
        });
    }

    private void RefreshOverlay(ref Grid current, Grid next)
    {
        Grid.SetRowSpan(next, 2);
        _rootGrid.Children[_rootGrid.Children.IndexOf(current)] = next;
        current = next;
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        _active = args.WindowActivationState != WindowActivationState.Deactivated;
        if (!AppSettings.Instance.AppLock) return;
        if (_active)
        {
            if (_inactiveSince is long since && Environment.TickCount64 - since >= AppSettings.Instance.AppLockAfter * 1000L)
                SetLocked(true);
            StopLockTimer();
            if (_promptOnActivation)
                DispatcherQueue.TryEnqueue(async () => { if (_active && _promptOnActivation) await VerifyUnlockAsync(); });
            return;
        }
        if (_locked) return;
        // 同一消息循环内切换应用窗口不启动离开计时。
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (OpenWindows.Any(w => w._active) || OpenWindows.Count == 0 || _inactiveSince.HasValue || _locked || !AppSettings.Instance.AppLock) return;
            _inactiveSince = Environment.TickCount64;
            if (AppSettings.Instance.AppLockAfter == 0) { SetLocked(true); return; }
            if (_lockTimer is null)
            {
                _lockTimer = new DispatcherTimer();
                _lockTimer.Tick += (_, _) => SetLocked(true);
            }
            _lockTimer.Interval = TimeSpan.FromSeconds(AppSettings.Instance.AppLockAfter);
            _lockTimer.Start();
        });
    }

    /// <summary>启动更新助手，正常关闭所有窗口后由助手安装并重新启动。</summary>
    internal static async Task<bool> InstallUpdateAndCloseAsync(string installer, string sha256)
    {
        if (OpenWindows.Count == 0 || _updatePreparing || _updateTicket is not null || _restartAttempt is not null ||
            OpenWindows.Any(window => window._closing || window._allowClose))
        {
            AppUpdateInstaller.Cleanup(installer);
            return false;
        }
        _updatePreparing = true;
        try
        {
            _updateTicket = await AppUpdateInstaller.ScheduleAsync(installer, sha256);
            _updateCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var completion = _updateCompletion.Task;
            try
            {
                foreach (var window in OpenWindows.ToArray()) window.Close();
            }
            catch
            {
                _updateTicket?.Cancel();
                _updateTicket?.Dispose();
                _updateTicket = null;
                _updateCompletion = null;
                throw;
            }
            return await completion;
        }
        finally { _updatePreparing = false; }
    }

    /// <summary>
    /// 浏览器启动方式保存成功后调用：先安排独立助手等待本进程完全退出，再关闭主窗口执行正常收尾。
    /// 返回 false 表示未进入重启或退出前收尾失败；此时设置已恢复为 previousLaunchMode。
    /// 返回 true 时进程正在退出，助手会在退出后拉起同一目录下的 Zeta.exe。
    /// </summary>
    internal async Task<bool> RestartForBrowserLaunchModeAsync(string previousLaunchMode)
    {
        if (_updatePreparing || _restartAttempt is not null || _closing || _allowClose)
        {
            await RestoreBrowserLaunchModeAsync(previousLaunchMode);
            return false;
        }
        AppRestartTicket ticket;
        try { ticket = AppRestartService.Schedule(); }
        catch (Exception ex)
        {
            Park.Core.Diagnostics.AppLog.Instance.Record(new Dictionary<string, object?>
            {
                ["event"] = "restart",
                ["action"] = "schedule",
                ["outcome"] = "failure",
                ["type"] = ex.GetType().Name,
            });
            await RestoreBrowserLaunchModeAsync(previousLaunchMode);
            return false;
        }
        var attempt = new RestartAttempt(ticket, previousLaunchMode);
        _restartAttempt = attempt;
        try
        {
            foreach (var window in OpenWindows.ToArray()) window.Close();
        }
        catch
        {
            if (ReferenceEquals(_restartAttempt, attempt)) _restartAttempt = null;
            ticket.Cancel();
            ticket.Dispose();
            await RestoreBrowserLaunchModeAsync(previousLaunchMode);
            return false;
        }
        return await attempt.Completion.Task;
    }

    private static async Task RestoreBrowserLaunchModeAsync(string previousLaunchMode)
    {
        try
        {
            AppSettings.Instance.BrowserLaunchMode = previousLaunchMode;
            await AppSettings.Instance.FlushAsync();
        }
        catch { }
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose) return;
        if (_updatePreparing && _updateTicket is null)
        {
            args.Cancel = true;
            return;
        }
        if (OpenWindows.Count > 1)
        {
            var next = OpenWindows.First(w => w != this);
            AppHost.Instance.Sources.HostWindowHandle = NativeWindowHelper.GetHwnd(next);
            AppHost.Instance.JsEngine.ChangeParent(AppHost.Instance.Sources.HostWindowHandle);
            return;
        }
        args.Cancel = true;
        if (_closing) return;
        _closing = true;
        if (_shutdownOverlay is not null)
            _shutdownOverlay.Visibility = Visibility.Visible;

        DesktopAudio.Pause();
        RestorePlayerLayout();
        // 先卸载页面，令播放进度进入写入队列，再关闭数据库。
        _primaryStageHost.Child = null;
        await Task.Yield();
        var restart = _restartAttempt;
        var ok = await AppHost.Instance.Shutdown.ExitAsync();
        if (ok)
        {
            _allowClose = true;
            Close();
            if (_updateTicket is { } update)
            {
                _updateTicket = null;
                update.Dispose();
                _updateCompletion?.TrySetResult(true);
                _updateCompletion = null;
            }
            if (restart is not null)
            {
                if (ReferenceEquals(_restartAttempt, restart)) _restartAttempt = null;
                restart.Ticket.Dispose();
                restart.Completion.TrySetResult(true);
            }
        }
        else
        {
            if (_updateTicket is { } update)
            {
                _updateTicket = null;
                update.Cancel();
                update.Dispose();
                _updateCompletion?.TrySetResult(false);
                _updateCompletion = null;
            }
            if (restart is not null)
            {
                if (ReferenceEquals(_restartAttempt, restart)) _restartAttempt = null;
                restart.Ticket.Cancel();
                restart.Ticket.Dispose();
                await RestoreBrowserLaunchModeAsync(restart.PreviousLaunchMode);
            }
            _closing = false;
            if (_shutdownOverlay is not null)
                _shutdownOverlay.Visibility = Visibility.Collapsed;
            if (!AppHost.Instance.Shutdown.Detached && _currentPageBuilder is not null)
                _primaryStageHost.Child = _currentPageBuilder();
            restart?.Completion.TrySetResult(false);
        }
    }
}
