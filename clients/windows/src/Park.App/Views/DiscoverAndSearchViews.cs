using System.Text.Json.Nodes;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Park.App.Controls;
using Park.App.Services;
using Park.App.Shell;
using Park.App.Theme;
using Park.Core;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Engine.Browser;
using Park.Engine.Network;
using Park.Engine.Sources;
using Park.Library;

namespace Park.App.Views;

public static class DiscoverAndSearchViews
{
    public static FrameworkElement CreateDiscoverView(
        string? activeDomain,
        WorkNavigationCallbacks callbacks,
        Action<string?> onSelectDomain,
        Action<InstalledSourceRecord, string?> onOpenSource,
        Action onOpenRankings,
        Action onOpenReverseSearch,
        Action<HistoryDomainScope?> onOpenHistory,
        Action<string, string> onReferenceSearch,
        Action<string, string> onDomainSearch,
        Action<InstalledSourceRecord>? onSearchSource = null)
    {
        var c = ParkTheme.Current;
        var rootScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var contentStack = new StackPanel { Spacing = 20, Padding = new Thickness(24, 18, 24, 36) };

        // 1. Discovery masthead: visible brand, clear page title and a horizontally
        // scrollable command row that remains usable in narrow snapped windows.
        var heroStack = new StackPanel { Spacing = 14 };
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        titleRow.Children.Add(new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(12),
            Background = c.Primary,
            Child = new Image
            {
                Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Branding", "app_icon.png"), UriKind.Absolute)),
                Stretch = Stretch.UniformToFill,
            },
        });
        var titleText = activeDomain is null ? L.Tr("发现") : L.DomainDisplayName(activeDomain);
        titleRow.Children.Add(new TextBlock
        {
            Text = titleText,
            FontFamily = ParkTheme.SansFont,
            FontSize = 28,
            FontWeight = FontWeights.Bold,
            Foreground = c.OnSurface,
            VerticalAlignment = VerticalAlignment.Center,
        });
        heroStack.Children.Add(titleRow);

        var toolsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var reloadShelves = new List<Func<Task>>();
        var refreshButton = ParkKit.TonalButton(L.Tr("刷新"), "\uE72C");
        var refreshing = false;
        async Task RefreshAllAsync()
        {
            if (refreshing) return;
            refreshing = true;
            refreshButton.IsEnabled = false;
            ParkKit.SetTonalButtonLabel(refreshButton, L.Tr("正在刷新…"));
            var started = Environment.TickCount64;
            try
            {
                try { await Task.WhenAll(reloadShelves.ToArray().Select(reload => reload())); }
                catch { }
                var elapsed = Environment.TickCount64 - started;
                if (elapsed < 600) await Task.Delay((int)(600 - elapsed));
            }
            finally
            {
                refreshing = false;
                ParkKit.SetTonalButtonLabel(refreshButton, L.Tr("刷新"));
                refreshButton.IsEnabled = true;
            }
        }
        refreshButton.Click += (_, _) => _ = RefreshAllAsync();
        toolsRow.Children.Add(refreshButton);
        var titles = new DiscoveryTitles();
        toolsRow.Children.Add(titles.Controls);
        toolsRow.Children.Add(ParkKit.TonalButton(L.Tr("排行榜"), "\uE8CB", onClick: onOpenRankings));
        toolsRow.Children.Add(ParkKit.TonalButton(L.Tr("图片反搜"), "\uE722", onClick: onOpenReverseSearch));
        var toolsScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
            Content = toolsRow,
        };
        heroStack.Children.Add(toolsScroll);
        contentStack.Children.Add(new Border
        {
            Background = c.Card,
            BorderBrush = c.OutlineVariant,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18, 16, 18, 14),
            Child = heroStack,
        });

        // 2. Dual Dimension & Media Filters (content scope + media type)
        var filterBar = new Grid { ColumnSpacing = 20, RowSpacing = 8 };

        var dimItems = new (string Key, string Label)[]
        {
            ("all", L.Tr("全部")),
            ("twoD", L.Tr("二次元")),
            ("threeD", L.Tr("三次元")),
        };
        var mediaItems = new (string Key, string Label)[]
        {
            ("all", L.Tr("全部")),
            ("image", L.Tr("图片")),
            ("video", L.Tr("视频")),
            ("other", L.Tr("其他")),
        };

        Button CreateChip(string label, bool selected, Action onClick, string automationName)
        {
            var foreground = selected ? c.OnPrimary : c.OnSurface;
            var button = new Button
            {
                Content = new TextBlock
                {
                    Text = label,
                    FontFamily = ParkTheme.SansFont,
                    FontSize = 13,
                    FontWeight = selected ? FontWeights.SemiBold : FontWeights.Medium,
                    Foreground = foreground,
                },
                Background = selected ? c.Primary : c.ContainerHigh,
                BorderBrush = selected ? c.Primary : c.OutlineVariant,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(13, 5, 13, 5),
                MinHeight = 32,
            };
            AutomationProperties.SetName(button, automationName);
            AutomationProperties.SetItemStatus(button, selected ? L.Tr("当前") : string.Empty);
            button.Click += (_, _) => onClick();
            return button;
        }

        StackPanel BuildFilterGroup(string label, (string Key, string Label)[] options, string selected,
            Action<string> select)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            group.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = ParkTheme.SansFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = c.OnSurfaceVariant,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 2, 0),
            });
            foreach (var option in options)
            {
                var captured = option;
                var active = captured.Key == selected;
                group.Children.Add(CreateChip(captured.Label, active, () => select(captured.Key),
                    $"{label}: {captured.Label}"));
            }
            return group;
        }

        var dimensionFilter = BuildFilterGroup(L.Tr("内容范围"), dimItems, AppSettings.Instance.HomeDimension, key =>
        {
            if (key == AppSettings.Instance.HomeDimension) return;
            AppSettings.Instance.HomeDimension = key;
            onSelectDomain(null);
        });
        var mediaFilter = BuildFilterGroup(L.Tr("媒体类型"), mediaItems, AppSettings.Instance.HomeMedia, key =>
        {
            if (key == AppSettings.Instance.HomeMedia) return;
            AppSettings.Instance.HomeMedia = key;
            onSelectDomain(null);
        });
        filterBar.Children.Add(dimensionFilter);
        filterBar.Children.Add(mediaFilter);
        bool filterLayoutInitialized = false;
        bool filtersUseWideLayout = false;
        void ArrangeFilterGroups(double width)
        {
            var wideLayout = width >= 900;
            if (filterLayoutInitialized && wideLayout == filtersUseWideLayout) return;
            filterLayoutInitialized = true;
            filtersUseWideLayout = wideLayout;
            filterBar.ColumnDefinitions.Clear();
            filterBar.RowDefinitions.Clear();
            if (wideLayout)
            {
                filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(dimensionFilter, 0);
                Grid.SetRow(dimensionFilter, 0);
                Grid.SetColumn(mediaFilter, 1);
                Grid.SetRow(mediaFilter, 0);
            }
            else
            {
                filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                filterBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                filterBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn(dimensionFilter, 0);
                Grid.SetRow(dimensionFilter, 0);
                Grid.SetColumn(mediaFilter, 0);
                Grid.SetRow(mediaFilter, 1);
            }
        }
        ArrangeFilterGroups(0);
        filterBar.SizeChanged += (_, args) => ArrangeFilterGroups(args.NewSize.Width);
        contentStack.Children.Add(new Border
        {
            Background = c.Card,
            BorderBrush = c.OutlineVariant,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 12, 14, 12),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = L.Tr("筛选"),
                        FontFamily = ParkTheme.SansFont,
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = c.OnSurfaceVariant,
                    },
                    filterBar,
                },
            },
        });

        // 3. Horizontal Domain Capsule Strip
        var domainStripScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
        };
        var domainRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(0, 2, 0, 6) };
        domainRow.Children.Add(CreateChip(L.Tr("全部"), activeDomain is null, () => onSelectDomain(null), L.Tr("全部")));

        var visibleDomains = FilterDomains(AppSettings.Instance.DomainOrder, AppSettings.Instance.HomeDimension, AppSettings.Instance.HomeMedia);
        foreach (var dom in visibleDomains)
        {
            var captured = dom;
            domainRow.Children.Add(CreateChip(
                L.DomainDisplayName(captured),
                selected: activeDomain == captured,
                onClick: () => onSelectDomain(captured),
                automationName: L.DomainDisplayName(captured)));
        }
        domainStripScroll.Content = domainRow;
        contentStack.Children.Add(domainStripScroll);
        if (activeDomain != null)
        {
            var search = new AutoSuggestBox
            {
                Header = L.Tr("搜索") + " · " + L.DomainDisplayName(activeDomain),
                QueryIcon = new SymbolIcon(Symbol.Find),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MaxWidth = 640,
            };
            search.QuerySubmitted += (_, query) =>
            {
                if (!string.IsNullOrWhiteSpace(query.QueryText)) onDomainSearch(query.QueryText.Trim(), activeDomain);
            };
            contentStack.Children.Add(search);
        }

        // 4. Continue Reading / Watching Shelf (from real SQLite History)
        var continueHost = new StackPanel { Spacing = 10 };
        contentStack.Children.Add(continueHost);

        // 5. Domain-Grouped Source Shelves
        var interests = AppSettings.Instance.HomeCategories;
        var targetDomains = activeDomain is not null ? [activeDomain] :
            visibleDomains.Where(d => interests.Count == 0 || interests.Contains(d)).ToList();
        var historyScope = PublicContract.Categories.All(targetDomains.Contains) ? null :
            new HistoryDomainScope(targetDomains, AppHost.Instance.Sources.AllSources.ToDictionary(s => s.Key, s => s.Manifest.Category));
        _ = PopulateContinueShelfAsync(continueHost, callbacks, historyScope, () => onOpenHistory(historyScope), titles);
        var allSources = AppHost.Instance.Sources.AllSources
            .Where(s => s.Enabled && !s.Manifest.Capabilities.MetadataOnly && !s.Manifest.Capabilities.RankingOnly && !s.Manifest.Capabilities.ReverseSearch)
            .ToList();

        var anyRendered = false;
        foreach (var dom in targetDomains)
        {
            var domSources = allSources.Where(s => s.Manifest.Category == dom).ToList();
            var catalogs = AppHost.Instance.Sources.AllSources.Where(s => s.Enabled && s.Manifest.OffersReference(dom)).ToList();
            if (domSources.Count == 0 && catalogs.Count == 0) continue;
            anyRendered = true;

            var sectionBox = new StackPanel { Spacing = 12 };
            var secHeader = new Grid();
            secHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            secHeader.Children.Add(new TextBlock
            {
                Text = L.DomainDisplayName(dom),
                FontFamily = ParkTheme.SerifFont,
                FontSize = 20,
                FontWeight = FontWeights.SemiBold,
                Foreground = c.OnSurface,
            });

            if (activeDomain is null)
            {
                var capturedDom = dom;
                var enterBtn = ParkKit.TonalButton($"{L.DomainDisplayName(dom)} ({domSources.Count})", "\uE76C", onClick: () => onSelectDomain(capturedDom));
                Grid.SetColumn(enterBtn, 1);
                secHeader.Children.Add(enterBtn);
            }
            sectionBox.Children.Add(secHeader);

            if (domSources.Count != 0)
            {
                var prefs = AppSettings.Instance;
                var sites = new StackPanel { Spacing = 8 };
                var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
                sectionBox.Children.Add(error);
                if (activeDomain is null && domSources.Count > 1)
                {
                    var siteTools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    var choice = new ComboBox { Header = L.Tr("选择展示站点"), DisplayMemberPath = "Manifest.Name", ItemsSource = domSources, SelectedIndex = 0 };
                    var expand = new CheckBox { Content = L.Tr("展开"), IsChecked = prefs.IsDomainExpanded(dom) };
                    choice.SelectionChanged += async (_, _) =>
                    {
                        if (choice.SelectedItem is not InstalledSourceRecord selected) return;
                        var ordered = AppHost.Instance.Sources.AllSources.Select(s => s.Key).ToList();
                        int first = ordered.FindIndex(k => domSources.Any(s => s.Key == k));
                        if (first < 0 || first == ordered.IndexOf(selected.Key)) return;
                        ordered.Remove(selected.Key);
                        ordered.Insert(first, selected.Key);
                        try { await AppHost.Instance.Sources.SaveOrderAsync(ordered); error.Text = ""; DrawSites(); }
                        catch { error.Text = L.Tr("保存失败，请重试"); }
                    };
                    expand.Click += (_, _) => { prefs.ExpandDomain(dom, expand.IsChecked == true); DrawSites(); };
                    siteTools.Children.Add(choice);
                    siteTools.Children.Add(expand);
                    sectionBox.Children.Add(siteTools);
                }
                sectionBox.Children.Add(sites);
                void DrawSites()
                {
                    sites.Children.Clear();
                    var ordered = AppHost.Instance.Sources.AllSources.Where(s => domSources.Any(d => d.Key == s.Key));
                    foreach (var src in activeDomain is null && !prefs.IsDomainExpanded(dom) ? ordered.Take(1) : ordered)
                    {
                        var tile = BuildSourceEntryTile(src, () => onOpenSource(src, null));
                        if (src.RequiresVerification)
                        {
                            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                            row.Children.Add(tile);
                            row.Children.Add(SourceVerification.CreateButton(src, rootScroll,
                                () => { foreach (var reload in reloadShelves.ToArray()) _ = reload(); }));
                            sites.Children.Add(row);
                        }
                        else
                        {
                            sites.Children.Add(tile);
                        }
                        var menu = new MenuFlyout();
                        menu.Items.Add(PluginSettings.MenuItem(tile, src));
                        SiteAccountDialog.Attach(menu, tile, src);
                        tile.ContextFlyout = menu;
                        if (src.Manifest.Capabilities.Search && onSearchSource != null)
                        {
                            var searchSite = new MenuFlyoutItem { Text = L.Tr("在此站点搜索") };
                            searchSite.Click += (_, _) => onSearchSource(src);
                            menu.Items.Add(searchSite);
                        }
                        if (!src.Manifest.Capabilities.Feed) continue;
                        var works = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                        sites.Children.Add(works);
                        var toggle = new MenuFlyoutItem();
                        void ApplyVisibility()
                        {
                            bool visible = prefs.ShowsHomeWorks(src.Key);
                            toggle.Text = L.Tr(visible ? "隐藏该站点的作品并停止自动加载" : "显示该站点的作品并自动加载");
                            works.Content = visible && !prefs.DataSavingMode ? DiscoveryFeed.Create(src.Key, callbacks, titles, reloadShelves) : null;
                        }
                        toggle.Click += (_, _) => { prefs.ShowHomeWorks(src.Key, !prefs.ShowsHomeWorks(src.Key)); ApplyVisibility(); };
                        menu.Items.Insert(0, toggle);
                        ApplyVisibility();
                    }
                }
                DrawSites();
            }
            if (catalogs.Count > 0)
            {
                var panel = new StackPanel { Spacing = 8 };
                var search = new AutoSuggestBox
                {
                    PlaceholderText = L.Tr(dom == "jav" ? "搜索番号、作品名或演员" : "搜索作品名、标签或作者"),
                    QueryIcon = new SymbolIcon(Symbol.Find),
                };
                search.QuerySubmitted += (_, args) =>
                {
                    var term = args.QueryText.Trim();
                    if (term.Length > 0) onReferenceSearch(term, dom);
                };
                panel.Children.Add(search);
                foreach (var source in catalogs)
                    panel.Children.Add(ParkKit.TonalButton(source.Manifest.Name, onClick: () => onOpenSource(source, dom)));
                sectionBox.Children.Add(new Expander { Header = L.Tr("作品资料"), Content = panel });
            }
            contentStack.Children.Add(sectionBox);
        }

        if (!anyRendered)
        {
            contentStack.Children.Add(ParkKit.EmptyState(
                "\uE721",
                L.Tr("没有结果"),
                L.Tr("可切换分类，或通过站点入口浏览和搜索")));
        }

        rootScroll.Content = contentStack;
        return rootScroll;
    }

    public static FrameworkElement CreateSourceBrowseView(
        string sourceKey,
        string? initialKeyword,
        WorkNavigationCallbacks callbacks,
        MainWindow window,
        JsonObject? initialFilters = null, string? link = null, WorkPage? initialPage = null, string? category = null,
        bool focusSearch = false)
    {
        var c = ParkTheme.Current;
        var rec = AppHost.Instance.Sources.GetSource(sourceKey);
        if (rec is null)
            return ParkKit.EmptyState("\uE783", L.Tr("内容不存在"), sourceKey);

        var pageGrid = new Grid { Padding = new Thickness(24, 18, 24, 18), RowSpacing = 14 };
        pageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pageGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Top source header + in-source search + layout toggle
        var topGrid = new Grid { ColumnSpacing = 12 };
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var brandStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        var avatarColor = ParkTheme.SourceBrush(rec.Manifest.Color, c.Primary);
        brandStack.Children.Add(new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(8),
            Background = avatarColor,
            Child = new TextBlock
            {
                Text = rec.Manifest.Name[..1].ToUpperInvariant(),
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var nameCol = new StackPanel();
        nameCol.Children.Add(ParkKit.PageHeader(rec.Manifest.Name, 22));
        if (!string.IsNullOrEmpty(rec.Manifest.Description))
        {
            nameCol.Children.Add(new TextBlock
            {
                Text = L.TranslatePlugin(rec.Manifest.I18n, rec.Manifest.Description),
                FontSize = 12,
                Foreground = c.OnSurfaceVariant,
            });
        }
        brandStack.Children.Add(nameCol);
        topGrid.Children.Add(brandStack);

        var isListLayout = rec.Manifest.BrowseLayout == "list" || rec.Manifest.Type is "novel" or "article";
        var supportsManualPageProbe = rec.Manifest.Category is "gallery" or "illustration";
        var reference = rec.Manifest.Capabilities.MetadataOnly || rec.Manifest.Capabilities.RankingOnly && rec.Manifest.Capabilities.MetadataDetail;
        var currentKeyword = initialKeyword ?? string.Empty;
        var currentFeed = rec.Manifest.DefaultFeed ?? rec.Manifest.Feeds.FirstOrDefault()?.Key;
        var currentPage = 0;
        var searching = link is not null || !string.IsNullOrWhiteSpace(currentKeyword) || initialFilters?.Count > 0;
        string? currentCursor = null;

        string FilterScope() => new JsonArray(sourceKey, searching ? null : currentFeed).ToJsonString();
        var settings = AppSettings.Instance;
        var preset = initialPage == null ? settings.RememberedFilters(FilterScope()) ?? new JsonObject() : new JsonObject();
        if (initialFilters is { Count: > 0 })
        {
            preset = (JsonObject)preset.DeepClone();
            var filters = preset["filters"] as JsonObject;
            if (filters is null) preset["filters"] = filters = new JsonObject();
            foreach (var pair in initialFilters) filters[pair.Key] = pair.Value?.DeepClone();
        }
        int requestGeneration = 0;
        bool pageLoading = false;
        CancellationTokenSource? pageRequest = null;
        CancellationTokenSource? randomRequest = null;
        bool completedFirstPage = false;
        Task<bool> Review(Uri uri, bool replay, CancellationToken ct) => SiteReview.ShowAsync(pageGrid, window, uri, replay, ct, sourceKey);

        var searchBox = new AutoSuggestBox
        {
            Text = currentKeyword,
            PlaceholderText = L.Tr("搜索"),
            QueryIcon = new SymbolIcon(Symbol.Find),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = link is null && (rec.Manifest.Capabilities.Search || reference && rec.Manifest.Capabilities.MetadataSearch) ? Visibility.Visible : Visibility.Collapsed,
        };
        Grid.SetColumn(searchBox, 1);
        topGrid.Children.Add(searchBox);

        var headerActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var layoutToggleBtn = ParkKit.TonalButton(
            isListLayout ? L.Tr("切换为卡片") : L.Tr("切换为单行列表"),
            isListLayout ? "\uF0E2" : "\uE8FD");
        Button? loginBtn = null;
        if (!reference) headerActions.Children.Add(layoutToggleBtn);
        Action? afterVerify = null;
        if (rec.RequiresVerification)
            headerActions.Children.Add(SourceVerification.CreateButton(rec, pageGrid, () => afterVerify?.Invoke()));
        Grid.SetColumn(headerActions, 2);
        topGrid.Children.Add(headerActions);
        pageGrid.Children.Add(topGrid);

        // Feed tabs strip
        var feedStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var feedScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
            Content = feedStrip,
        };
        var feedToolbar = new Grid { ColumnSpacing = 8 };
        feedToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        feedToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(feedScroll, 0);
        feedToolbar.Children.Add(feedScroll);
        var loadMoreButton = ParkKit.TonalButton(L.Tr("加载更多"), "\uE74B");
        loadMoreButton.Visibility = Visibility.Collapsed;
        Grid.SetColumn(loadMoreButton, 1);
        feedToolbar.Children.Add(loadMoreButton);
        Grid.SetRow(feedToolbar, 1);
        pageGrid.Children.Add(feedToolbar);

        // Content stage
        var resultsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(resultsScroll, 2);
        pageGrid.Children.Add(resultsScroll);

        var cachedItems = new List<WorkItem>();
        var hasNextPage = false;
        var manualNextConfirmedEmpty = false;
        string? nextPageError = null;
        StackPanel? listHost = null;
        GridView? gridHost = null;
        ScrollViewer? viewport = null;
        double lastOffset = 0;
        bool filledShortPage = false;
        loadMoreButton.Click += (_, _) => _ = LoadPageAsync(append: true, force: true);

        void UpdateLoadMoreButton()
        {
            var canProbeNextPage = supportsManualPageProbe && completedFirstPage && !manualNextConfirmedEmpty;
            loadMoreButton.Visibility = hasNextPage || canProbeNextPage ? Visibility.Visible : Visibility.Collapsed;
            loadMoreButton.IsEnabled = !pageLoading;
            ParkKit.SetTonalButtonLabel(loadMoreButton, L.Tr(pageLoading ? "加载中…" : nextPageError is null ? "加载更多" : "重试"));
        }

        void WatchViewport(ScrollViewer? next)
        {
            if (ReferenceEquals(viewport, next)) return;
            if (viewport != null) viewport.ViewChanged -= OnResultsScrolled;
            viewport = next;
            if (next == null) return;
            lastOffset = next.VerticalOffset;
            next.ViewChanged += OnResultsScrolled;
            // A short first page cannot generate a scroll. Fill at most once per query.
            next.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!ReferenceEquals(next, viewport) || !CanPrefetch() || filledShortPage ||
                    next.ViewportHeight <= 0 || next.ScrollableHeight > 0 || currentPage != 1) return;
                filledShortPage = true;
                _ = LoadPageAsync(true, automatic: true);
            });
        }

        bool CanPrefetch() => pageGrid.IsLoaded && !settings.DataSavingMode && hasNextPage &&
            currentPage > 0 && !pageLoading && nextPageError == null;

        void OnResultsScrolled(object? sender, ScrollViewerViewChangedEventArgs args)
        {
            if (sender is not ScrollViewer scroll || scroll != viewport) return;
            var previous = lastOffset;
            lastOffset = scroll.VerticalOffset;
            if (!CanPrefetch() || lastOffset <= previous || scroll.ScrollableHeight <= 0 ||
                lastOffset < scroll.ScrollableHeight * 0.7) return;
            _ = LoadPageAsync(true, automatic: true);
        }

        void ResultsLoaded(object sender, RoutedEventArgs args)
        {
            if (ReferenceEquals(sender, gridHost) && gridHost != null) WatchViewport(ComicStrip.FindScroll(gridHost));
            else if (ReferenceEquals(sender, resultsScroll) && listHost != null) WatchViewport(resultsScroll);
        }
        resultsScroll.Loaded += ResultsLoaded;

        bool MatchesDate(WorkItem work)
        {
            var from = preset["start"]?.ToString();
            var to = preset["end"]?.ToString();
            if (from is null && to is null) return true;
            if (!DateTimeOffset.TryParse(work.Uploaded, out var date)) return false;
            var day = date.LocalDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            return (from is null || string.CompareOrdinal(day, from) >= 0) &&
                   (to is null || string.CompareOrdinal(day, to) <= 0);
        }

        bool Passes(WorkItem w) => MatchesDate(w) && !AppHost.Instance.CurrentBlockEngine.IsBlocked(w);

        FrameworkElement BuildItem(WorkItem w) => reference
            ? ParkKit.TonalButton(w.Title, onClick: () => callbacks.OpenWork(w, false))
            : isListLayout ? WorkCardBuilder.CreateListRow(w, callbacks)
            : WorkCardBuilder.CreateCard(w, callbacks);

        FrameworkElement BuildFooter()
        {
            var footer = new StackPanel { Spacing = 8 };
            if (pageLoading && currentPage > 0)
            {
                var progress = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
                progress.Children.Add(new ProgressRing { IsActive = true, Width = 20, Height = 20 });
                progress.Children.Add(new TextBlock { Text = L.Tr("加载中…"), VerticalAlignment = VerticalAlignment.Center });
                footer.Children.Add(progress);
                return footer;
            }
            if (hasNextPage)
            {
                if (nextPageError is not null) footer.Children.Add(new TextBlock { Text = nextPageError, TextWrapping = TextWrapping.Wrap });
            }
            return footer;
        }

        void SetResultsHost(FrameworkElement el)
        {
            WatchViewport(null);
            for (var i = pageGrid.Children.Count - 1; i >= 0; i--)
            {
                var c = pageGrid.Children[i];
                if (ReferenceEquals(c, topGrid) || ReferenceEquals(c, feedToolbar)) continue;
                // 旧的结果宿主（上一次的 GridView / ScrollViewer / 空态）必须一并移除，
                // 否则切换卡片/单行列表或重新搜索时旧内容会留在同行（Row 2）与新内容重叠。
                pageGrid.Children.RemoveAt(i);
            }
            Grid.SetRow(el, 2);
            pageGrid.Children.Add(el);
        }

        void RenderItems()
        {
            var visible = cachedItems.Where(Passes).ToList();
            if (visible.Count == 0 && !hasNextPage)
            {
                listHost = null;
                gridHost = null;
                resultsScroll.Content = ParkKit.EmptyState("\uE721", L.Tr("没有结果"), rec.Manifest.Name);
                SetResultsHost(resultsScroll);
                return;
            }

            if (reference || isListLayout)
            {
                var container = new StackPanel { Spacing = 14, Padding = new Thickness(0, 4, 0, 28) };
                gridHost = null;
                foreach (var w in visible)
                    container.Children.Add(BuildItem(w));
                listHost = container;
                container.Children.Add(BuildFooter());
                resultsScroll.Content = container;
                SetResultsHost(resultsScroll);
                // Results can arrive after the outer ScrollViewer's Loaded event, so
                // bind here as well when replacing its content.
                WatchViewport(resultsScroll);
            }
            else
            {
                listHost = null;
                gridHost = new GridView
                {
                    SelectionMode = ListViewSelectionMode.None,
                    IsItemClickEnabled = false,
                    Padding = new Thickness(0, 4, 0, 28),
                };
                gridHost.Loaded += ResultsLoaded;
                foreach (var w in visible)
                    gridHost.Items.Add(BuildItem(w));
                gridHost.Footer = BuildFooter();
                SetResultsHost(gridHost);
            }
        }

        void RebuildFooter()
        {
            if (gridHost is not null)
            {
                gridHost.Footer = BuildFooter();
                return;
            }
            if (listHost is null) return;
            if (listHost.Children.Count > 0) listHost.Children.RemoveAt(listHost.Children.Count - 1);
            listHost.Children.Add(BuildFooter());
        }

        void AppendItems(IEnumerable<WorkItem> items)
        {
            var fresh = items.Where(Passes).ToList();
            if (fresh.Count == 0)
            {
                if (!hasNextPage && !cachedItems.Any(Passes)) RenderItems();
                else RebuildFooter();
                return;
            }
            if (listHost is null && gridHost is null)
            {
                RenderItems();
                return;
            }
            if (gridHost is not null)
            {
                foreach (var w in fresh) gridHost.Items.Add(WorkCardBuilder.CreateCard(w, callbacks));
            }
            else if (listHost is not null)
            {
                var at = listHost.Children.Count - 1; // before footer
                foreach (var w in fresh)
                    listHost.Children.Insert(at++, reference
                        ? ParkKit.TonalButton(w.Title, onClick: () => callbacks.OpenWork(w, false))
                        : WorkCardBuilder.CreateListRow(w, callbacks));
            }
            RebuildFooter();
        }

        void ShowPage(WorkPage page, int number, bool append)
        {
            currentPage = number;
            completedFirstPage = true;
            currentCursor = page.Cursor;
            hasNextPage = page.HasNext;
            UpdateLoadMoreButton();
            var incoming = page.Items.Concat(page.Sections.SelectMany(s => s.Items)).ToList();
            if (append)
            {
                var seenIds = new HashSet<string>(
                    cachedItems.Where(item => !string.IsNullOrWhiteSpace(item.Id)).Select(item => item.Id),
                    StringComparer.Ordinal);
                var unique = incoming.Where(item =>
                    string.IsNullOrWhiteSpace(item.Id) || seenIds.Add(item.Id)).ToList();
                cachedItems.AddRange(unique);
                AppendItems(unique);
            }
            else
            {
                cachedItems = incoming;
                RenderItems();
            }
        }

        async Task LoadPageAsync(bool append, bool automatic = false, bool force = false)
        {
            if (append && (pageLoading || !hasNextPage && !force)) return;
            pageRequest?.Cancel();
            using var request = new CancellationTokenSource();
            pageRequest = request;
            pageLoading = true;
            UpdateLoadMoreButton();
            var generation = ++requestGeneration;
            var requestedPage = append ? currentPage + 1 : 1;
            var emptyPagesSkipped = 0;
            var timingStarted = Environment.TickCount64;
            var timingAction = searching || link is not null ? "search_page" : "feed_page";
            void RecordLoadTiming(string outcome, int items = 0, string? code = null, int pagesSkipped = 0)
            {
                var fields = new Dictionary<string, object?>
                {
                    ["event"] = "source", ["level"] = "debug", ["site"] = sourceKey, ["action"] = timingAction,
                    ["outcome"] = outcome, ["elapsedMs"] = Math.Max(0, Environment.TickCount64 - timingStarted),
                    ["items"] = Math.Max(0, items),
                };
                if (code is not null) fields["code"] = code;
                if (pagesSkipped > 0) fields["pagesSkipped"] = pagesSkipped;
                Park.Core.Diagnostics.AppLog.Instance.Record(fields);
            }
            async Task<WorkPage> FetchPageAsync(int number, string? cursorValue)
            {
                for (var retry = 0; ; retry++)
                {
                    request.Token.ThrowIfCancellationRequested();
                    try { return await FetchOnceAsync(number, cursorValue); }
                    catch (SourceError error) when (append && retry < 3 &&
                        (error.Code is "NETWORK" or "TIMEOUT" or "HTTP") &&
                        (error.Status is 408 or 429 or 502 or 503 or 504 ||
                         error.Status is null && error.Code is "NETWORK" or "TIMEOUT"))
                    {
                        var delay = error.Status == 429 ? 15000 : 1000;
                        await Task.Delay(delay << retry, request.Token);
                    }
                }
            }
            async Task<WorkPage> FetchOnceAsync(int number, string? cursorValue)
            {
                if (link is not null)
                    return await AppHost.Instance.Sources.SearchLinkAsync(sourceKey, link, number, cursorValue, request.Token, automatic ? null : Review);
                if (searching)
                    return await AppHost.Instance.Sources.SearchSourceAsync(sourceKey, currentKeyword, number, cursorValue,
                        preset["filters"] as JsonObject, request.Token, automatic ? null : Review, category);
                return await AppHost.Instance.Sources.FetchFeedAsync(sourceKey, currentFeed, number, cursorValue,
                    preset["filters"] as JsonObject, request.Token, automatic ? null : Review);
            }
            bool HasVisibleNewItems(WorkPage page)
            {
                var seen = new HashSet<string>(
                    cachedItems.Where(item => !string.IsNullOrWhiteSpace(item.Id)).Select(item => item.Id),
                    StringComparer.Ordinal);
                return page.Items.Concat(page.Sections.SelectMany(section => section.Items)).Any(item =>
                    Passes(item) && (string.IsNullOrWhiteSpace(item.Id) || seen.Add(item.Id)));
            }
            nextPageError = null;
            if (!append)
            {
                currentPage = 0;
                filledShortPage = false;
                manualNextConfirmedEmpty = false;
                listHost = null;
                gridHost = null;
                completedFirstPage = false;
                hasNextPage = false;
                currentCursor = null;
                cachedItems.Clear();
                resultsScroll.Content = new ProgressRing { IsActive = true, Width = 36, Height = 36, Margin = new Thickness(0, 48, 0, 0) };
                SetResultsHost(resultsScroll);
            }
            else RebuildFooter();

            UpdateLoadMoreButton();
            try
            {
                if (!searching && settings.DataSavingLevel == "super")
                {
                    resultsScroll.Content = ParkKit.EmptyState("\uE721", L.Tr("超级省流"), L.Tr("请先输入搜索关键词"));
                    SetResultsHost(resultsScroll);
                    completedFirstPage = true;
                    return;
                }
                if (reference && !rec.Manifest.Capabilities.Feed && !searching)
                {
                    resultsScroll.Content = ParkKit.EmptyState("\uE721", L.Tr("搜索作品资料"), L.Tr("请先输入搜索关键词"));
                    SetResultsHost(resultsScroll);
                    completedFirstPage = true;
                    return;
                }
                var pageNumber = requestedPage;
                var page = await FetchPageAsync(pageNumber, currentCursor);
                while (emptyPagesSkipped < 3 && page.HasNext && !HasVisibleNewItems(page))
                {
                    emptyPagesSkipped++;
                    pageNumber = Math.Max(pageNumber + 1, page.Page + 1);
                    page = await FetchPageAsync(pageNumber, page.Cursor);
                }
                if (generation != requestGeneration || request.IsCancellationRequested) return;
                if (append && force)
                    manualNextConfirmedEmpty = !page.HasNext && !HasVisibleNewItems(page);
                RecordLoadTiming("success", page.Items.Count + page.Sections.Sum(section => section.Items.Count), pagesSkipped: emptyPagesSkipped);

                // 首次渲染和追加都会立即创建页脚，此时请求已完成。
                pageLoading = false;
                ShowPage(page, pageNumber, append);
            }
            catch (Exception) when (request.IsCancellationRequested) { }
            catch (SourceError se)
            {
                RecordLoadTiming("failure", code: se.Code);
                var translated = L.TranslatePlugin(rec.Manifest.I18n, se.RawMessage, se.Params);
                ShowFailure(translated, rec.Manifest.VpnHint ? "VPN / Proxy" : se.Code);
            }
            catch (Exception ex)
            {
                RecordLoadTiming("failure", code: "UNKNOWN");
                ShowFailure(ex.Message, rec.Manifest.Name);
            }
            finally
            {
                if (pageRequest == request) pageRequest = null;
                if (generation == requestGeneration)
                {
                    pageLoading = false;
                    UpdateLoadMoreButton();
                    if (append && nextPageError is not null) RebuildFooter();
                }
            }

            void ShowFailure(string message, string detail)
            {
                if (generation != requestGeneration) return;
                if (append)
                {
                    nextPageError = message;
                    return;
                }
                var retry = ParkKit.PrimaryButton(L.Tr("重试"), "\uE72C", () => _ = LoadPageAsync(false));
                resultsScroll.Content = ParkKit.EmptyState("\uE783", message, detail, retry);
                SetResultsHost(resultsScroll);
            }
        }

        async Task EditFiltersAsync()
        {
            var scope = FilterScope();
            var filters = preset["filters"]?.DeepClone() as JsonObject ?? new JsonObject();
            var fields = new StackPanel { Spacing = 8 };
            var definitions = new List<FilterOptionDef>();
            if (searching)
            {
                definitions.AddRange(rec.Manifest.SearchFilters);
            }
            else
            {
                var activeFeed = rec.Manifest.Feeds.FirstOrDefault(f => f.Key == currentFeed);
                if (activeFeed is not null) definitions.AddRange(activeFeed.Options);
                foreach (var extra in rec.Manifest.SearchFilters)
                    if (!extra.Dynamic && (extra.DependsOn?.Count ?? 0) == 0 && definitions.All(known => known.Key != extra.Key))
                        definitions.Add(extra);
            }
            // Make declared defaults part of the filter state before loading dependent
            // dynamic choices. Otherwise a visible default such as PimpBunny's tag index
            // "A" appears selected while child selectors see a missing parent and stay disabled.
            foreach (var definition in definitions)
                if (filters[definition.Key] is null && !string.IsNullOrEmpty(definition.DefaultValue))
                    filters[definition.Key] = definition.DefaultValue;
            var dynamicStates = new List<(FilterOptionDef Option, ComboBox Combo, TextBlock Status, Button Retry)>();
            var synchronizing = false;
            int dynamicVersion = 0;

            void ClearDependents(string key)
            {
                foreach (var state in dynamicStates)
                {
                    if (state.Option.DependsOn?.Contains(key) != true) continue;
                    filters.Remove(state.Option.Key);
                    ClearDependents(state.Option.Key);
                }
            }

            bool HasDependents(string key) => dynamicStates.Any(state => state.Option.DependsOn?.Contains(key) == true);

            async Task LoadDynamicAsync()
            {
                var version = ++dynamicVersion;
                foreach (var state in dynamicStates)
                {
                    var option = state.Option;
                    var combo = state.Combo;
                    state.Retry.Visibility = Visibility.Collapsed;
                    var ready = !option.KeywordDependent || (searching && currentKeyword.Trim().Length > 0);
                    var values = new JsonObject();
                    if (ready)
                    {
                        foreach (var parent in option.DependsOn ?? [])
                        {
                            var value = filters[parent]?.ToString();
                            if (string.IsNullOrEmpty(value)) { ready = false; break; }
                            values[parent] = value;
                        }
                    }
                    if (!ready)
                    {
                        filters.Remove(option.Key);
                        synchronizing = true;
                        combo.Items.Clear();
                        combo.Items.Add(new ComboBoxItem { Content = L.Tr("不限制"), Tag = string.Empty });
                        combo.SelectedIndex = 0;
                        combo.IsEnabled = false;
                        synchronizing = false;
                        state.Status.Text = L.Tr("请先选择上级条件或输入关键词");
                        state.Status.Visibility = Visibility.Visible;
                        continue;
                    }
                    combo.IsEnabled = false;
                    state.Status.Text = L.Tr("正在加载选项");
                    state.Status.Visibility = Visibility.Visible;
                    JsonObject request = new() { ["scope"] = searching ? "search" : "feed", ["filter"] = option.Key, ["values"] = values };
                    if (searching) request["keyword"] = currentKeyword;
                    else request["feed"] = currentFeed ?? string.Empty;
                    IReadOnlyList<FeedChoice>? choices = null;
                    try { choices = await AppHost.Instance.Sources.ReadFilterOptionsAsync(sourceKey, request); }
                    catch (Exception) { }
                    if (version != dynamicVersion) return;
                    if (choices is null)
                    {
                        state.Status.Text = L.Tr("选项加载失败");
                        state.Status.Visibility = Visibility.Visible;
                        state.Retry.Visibility = Visibility.Visible;
                        combo.IsEnabled = false;
                        continue;
                    }
                    synchronizing = true;
                    combo.Items.Clear();
                    combo.Items.Add(new ComboBoxItem { Content = L.Tr("不限制"), Tag = string.Empty });
                    foreach (var choice in choices)
                        combo.Items.Add(new ComboBoxItem { Content = L.TranslatePlugin(rec.Manifest.I18n, choice.Label), Tag = choice.Value });
                    var current = filters[option.Key]?.ToString();
                    if (string.IsNullOrEmpty(current)) current = option.DefaultValue;
                    var match = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(item => (string)item.Tag == (current ?? string.Empty))
                        ?? combo.Items.Cast<ComboBoxItem>().First();
                    combo.SelectedItem = match;
                    combo.IsEnabled = true;
                    synchronizing = false;
                    var selected = (string)match.Tag;
                    if (selected.Length == 0) filters.Remove(option.Key);
                    else filters[option.Key] = selected;
                    state.Status.Visibility = Visibility.Collapsed;
                }
            }

            int DynamicDepth(FilterOptionDef option, int guard = 0)
            {
                if (guard > 8) return guard;
                var depth = 0;
                foreach (var parent in option.DependsOn ?? [])
                {
                    var parentOption = definitions.FirstOrDefault(d => d.Key == parent && d.Dynamic);
                    if (parentOption is not null) depth = Math.Max(depth, DynamicDepth(parentOption, guard + 1) + 1);
                }
                return depth;
            }

            foreach (var option in definitions)
            {
                if (option.DependsOn?.Count > 0 && !option.Dynamic) continue;
                var label = L.TranslatePlugin(rec.Manifest.I18n, option.Label);
                var optionKey = option.Key;
                if (option.Dynamic)
                {
                    var box = new StackPanel { Spacing = 2 };
                    var combo = new ComboBox { Header = label, HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = false };
                    var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    var status = new TextBlock { FontSize = 12, Foreground = c.OnSurfaceVariant, VerticalAlignment = VerticalAlignment.Center };
                    var retry = ParkKit.TonalButton(L.Tr("重试"), "\uE72C");
                    retry.Visibility = Visibility.Collapsed;
                    retry.Click += (_, _) => _ = LoadDynamicAsync();
                    statusRow.Children.Add(status);
                    statusRow.Children.Add(retry);
                    box.Children.Add(combo);
                    box.Children.Add(statusRow);
                    fields.Children.Add(box);
                    dynamicStates.Add((option, combo, status, retry));
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (synchronizing || combo.SelectedItem is not ComboBoxItem selected) return;
                        var value = selected.Tag as string ?? string.Empty;
                        if (value.Length == 0) filters.Remove(optionKey);
                        else filters[optionKey] = value;
                        ClearDependents(optionKey);
                        // A leaf choice has no dependent options to refresh. Reloading the
                        // same ComboBox here clears and rebuilds its items while WinUI is
                        // still committing the selection, which can terminate the process.
                        if (HasDependents(optionKey)) _ = LoadDynamicAsync();
                    };
                }
                else if (option.Type == "select" && option.Values.Count > 0)
                {
                    var combo = new ComboBox { Header = label, HorizontalAlignment = HorizontalAlignment.Stretch };
                    foreach (var choice in option.Values)
                        combo.Items.Add(new ComboBoxItem { Content = L.TranslatePlugin(rec.Manifest.I18n, choice.Label), Tag = choice.Value });
                    combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(item =>
                        (string)item.Tag == (filters[option.Key]?.ToString() ?? option.DefaultValue));
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedItem is not ComboBoxItem selected) return;
                        filters[optionKey] = (string)selected.Tag;
                        ClearDependents(optionKey);
                        if (HasDependents(optionKey)) _ = LoadDynamicAsync();
                    };
                    fields.Children.Add(combo);
                }
                else if (option.Type == "number" && option.Minimum is double min && option.Maximum is double max && max > min && option.Step > 0)
                {
                    var culture = System.Globalization.CultureInfo.InvariantCulture;
                    var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = option.Step, SmallChange = option.Step };
                    slider.Value = double.TryParse(filters[option.Key]?.ToString() ?? option.DefaultValue, culture, out var initial)
                        ? Math.Clamp(initial, min, max) : min;
                    var digits = option.Step.ToString(culture).Split('.').ElementAtOrDefault(1)?.Length ?? 0;
                    var heading = new Grid();
                    heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    heading.Children.Add(new TextBlock { Text = label });
                    var number = new TextBlock { Text = slider.Value.ToString($"F{digits}") };
                    Grid.SetColumn(number, 1);
                    heading.Children.Add(number);
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, label);
                    slider.ValueChanged += (sender, args) => {
                        number.Text = args.NewValue.ToString($"F{digits}");
                        filters[optionKey] = Math.Round(args.NewValue, digits);
                        ClearDependents(optionKey);
                        if (HasDependents(optionKey)) _ = LoadDynamicAsync();
                    };
                    fields.Children.Add(heading);
                    fields.Children.Add(slider);
                }
                else if (option.Type == "number")
                {
                    var input = new NumberBox { Header = label, Minimum = option.Minimum ?? 0,
                        Maximum = option.Maximum ?? double.MaxValue, SmallChange = 1,
                        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
                    if (double.TryParse(filters[option.Key]?.ToString() ?? option.DefaultValue,
                        System.Globalization.CultureInfo.InvariantCulture, out var initial) && initial != 0) input.Value = initial;
                    input.ValueChanged += (sender, args) => {
                        if (double.IsNaN(args.NewValue)) filters.Remove(optionKey);
                        else filters[optionKey] = Math.Truncate(args.NewValue);
                        ClearDependents(optionKey);
                        if (HasDependents(optionKey)) _ = LoadDynamicAsync();
                    };
                    fields.Children.Add(input);
                }
                else if (option.Type == "text")
                {
                    var input = new TextBox { Header = label, Text = filters[option.Key]?.ToString() ?? option.DefaultValue };
                    input.TextChanged += (sender, args) =>
                    {
                        filters[optionKey] = input.Text;
                        ClearDependents(optionKey);
                        if (HasDependents(optionKey)) _ = LoadDynamicAsync();
                    };
                    fields.Children.Add(input);
                }
            }
            if (dynamicStates.Count > 1)
                dynamicStates = dynamicStates.OrderBy(state => DynamicDepth(state.Option)).ToList();
            if (dynamicStates.Count > 0) _ = LoadDynamicAsync();
            CalendarDatePicker DateField(string key, string label)
            {
                var picker = new CalendarDatePicker { Header = L.Tr(label) };
                if (DateTimeOffset.TryParse(preset[key]?.ToString(), out var date)) picker.Date = date;
                fields.Children.Add(picker);
                return picker;
            }
            var from = DateField("start", "起始日期");
            var to = DateField("end", "结束日期");
            fields.Children.Add(ParkKit.TonalButton(L.Tr("清除日期"), onClick: () => { from.Date = null; to.Date = null; }));
            var remember = new CheckBox { Content = L.Tr("记住筛选项"), IsChecked = settings.RememberedFilters(scope) is not null };
            fields.Children.Add(remember);
            var dialog = new ContentDialog {
                Title = L.Tr("筛选"), XamlRoot = pageGrid.XamlRoot,
                Content = new ScrollViewer { Content = fields },
                PrimaryButtonText = L.Tr("应用筛选"), CloseButtonText = L.Tr("取消")
            };
            void Validate() => dialog.IsPrimaryButtonEnabled = from.Date is null || to.Date is null || from.Date <= to.Date;
            from.DateChanged += (_, _) => Validate();
            to.DateChanged += (_, _) => Validate();
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || scope != FilterScope()) return;
            preset = new JsonObject { ["filters"] = filters, ["common"] = new JsonObject() };
            if (from.Date is { } start) preset["start"] = start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (to.Date is { } end) preset["end"] = end.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            settings.RememberFilters(scope, remember.IsChecked == true ? preset : null);
            await LoadPageAsync(false);
        }

        void RebuildFeedTabs()
        {
            feedStrip.Children.Clear();
            if (link is not null) return;
            feedStrip.Children.Add(ParkKit.TonalButton(L.Tr("筛选"), "\uE71C", onClick: () => _ = EditFiltersAsync()));
            if (rec.Manifest.Capabilities.Album)
            {
                feedStrip.Children.Add(ParkKit.TonalButton(
                    L.Tr("打开相册"), "\uE91B",
                    onClick: () => window.NavigatePrimary(
                        () => AlbumViews.Create(sourceKey, callbacks, window, searching ? new JsonObject {
                            ["search"] = new JsonObject { ["keyword"] = currentKeyword, ["filters"] = preset["filters"]?.DeepClone() ?? new JsonObject(),
                                ["common"] = preset["common"]?.DeepClone() ?? new JsonObject() }
                        } : new JsonObject {
                            ["feed"] = currentFeed ?? "latest",
                            ["options"] = preset["filters"]?.DeepClone() ?? new JsonObject(),
                            ["common"] = preset["common"]?.DeepClone() ?? new JsonObject()
                        }), recordHistory: true, returnView: pageGrid)));
            }
            if (rec.Manifest.Capabilities.Random)
            {
                var random = ParkKit.TonalButton(L.Tr("随机一部"));
                random.Click += async (_, _) =>
                {
                    randomRequest?.Cancel();
                    using var request = new CancellationTokenSource();
                    randomRequest = request;
                    random.IsEnabled = false;
                    try
                    {
                        var work = await AppHost.Instance.Sources.RandomWorkAsync(sourceKey, request.Token, Review);
                        if (!request.IsCancellationRequested) callbacks.OpenWork(work, false);
                    }
                    catch (Exception) when (request.IsCancellationRequested) { }
                    catch (Exception)
                    {
                        var notice = new Flyout { Content = new TextBlock { Text = L.Tr("站点加载失败，请重试") } };
                        if (random.IsLoaded) notice.ShowAt(random);
                    }
                    finally
                    {
                        if (randomRequest == request) randomRequest = null;
                        random.IsEnabled = true;
                    }
                };
                feedStrip.Children.Add(random);
            }
            foreach (var f in rec.Manifest.Feeds)
            {
                var fKey = f.Key;
                var label = L.TranslatePlugin(rec.Manifest.I18n, f.Label);
                feedStrip.Children.Add(ParkKit.TonalButton(
                    label,
                    selected: !searching && currentFeed == fKey,
                    onClick: () =>
                    {
                        currentKeyword = string.Empty;
                        searchBox.Text = string.Empty;
                        currentFeed = fKey;
                        searching = false;
                        preset = settings.RememberedFilters(FilterScope()) ?? new JsonObject();
                        RebuildFeedTabs();
                        _ = LoadPageAsync(append: false);
                    }));
            }
        }

        async Task LoadLoginButtonAsync()
        {
            try
            {
                var manifest = await AppHost.Instance.Sources.ReadPluginManifestAsync(rec, CancellationToken.None);
                var supported = manifest.RawManifest["account"] is JsonObject &&
                    manifest.RawManifest["capabilities"]?["status"]?.GetValue<bool>() == true;
                if (!supported) return;
                loginBtn = ParkKit.TonalButton(L.Tr("登录"), "\uE77B");
                loginBtn.Click += (_, _) => _ = ShowLoginAsync(loginBtn);
                headerActions.Children.Insert(0, loginBtn);
            }
            catch { /* 清单探测失败则不展示登录按钮 */ }
        }

        async Task ShowLoginAsync(Button anchor)
        {
            anchor.IsEnabled = false;
            try
            {
                var manifest = await AppHost.Instance.Sources.ReadPluginManifestAsync(rec, CancellationToken.None);
                if (manifest.RawManifest["account"] is not JsonObject account) return;
                if (account["loginUrl"] is JsonValue)
                {
                    using var request = new CancellationTokenSource();
                    var unloaded = new RoutedEventHandler((s, e) => request.Cancel());
                    pageGrid.Unloaded += unloaded;
                    try
                    {
                        var ok = await BrowserLoginAsync(account, anchor, request.Token);
                        if (ok) await AppHost.Instance.Sources.WaitForWritesAsync();
                        if (ok) _ = LoadPageAsync(append: false);
                    }
                    finally { pageGrid.Unloaded -= unloaded; }
                }
                else if (pageGrid.XamlRoot is { } root)
                {
                    await SiteAccountDialog.ShowAsync(root, rec);
                }
            }
            catch (Exception)
            {
                var notice = new Flyout { Content = new TextBlock { Text = L.Tr("操作失败，请重试") } };
                if (anchor.IsLoaded) notice.ShowAt(anchor);
            }
            finally { anchor.IsEnabled = true; }
        }

        async Task<bool> BrowserLoginAsync(JsonObject account, Button anchor, CancellationToken token)
        {
            var manager = AppHost.Instance.Sources;
            var loginRaw = account["loginUrl"]?.GetValue<string>();
            if (string.IsNullOrEmpty(loginRaw) ||
                !Uri.TryCreate(loginRaw, UriKind.Absolute, out var loginUri) ||
                loginUri.Scheme != "https" || loginUri.UserInfo.Length != 0)
                return await SiteLoginView.ShowAsync(window, rec, token);
            var requiredCookies = (account["requiredCookies"] as JsonArray)?
                .OfType<JsonValue>().Select(v => v.ToString()).Where(s => s.Length > 0).ToList() ?? [];
            var incognito = AppSettings.Instance.BrowserIncognito;

            var notice = new Flyout
            {
                Content = new TextBlock
                {
                    Text = L.Tr("已在浏览器中打开登录页，请完成登录；软件会自动识别") + "\n" +
                        L.Tr(incognito ? "无痕启动：不保留浏览历史与缓存" : "正常启动：使用期间记录浏览历史，关闭 Zeta 时自动清理浏览器缓存和浏览历史"),
                    TextWrapping = TextWrapping.Wrap,
                },
            };
            if (anchor.IsLoaded) notice.ShowAt(anchor);

            var cookies = await BrowserRelay.LoginHarvestAsync(loginUri, requiredCookies, TimeSpan.FromMinutes(5), token, incognito);
            if (cookies is null)
            {
                // relay 不可用（未装 Chrome 等）→ 回退应用内 WebView2 登录
                return await SiteLoginView.ShowAsync(window, rec, token);
            }
            var status = await manager.CompleteWebLoginAsync(rec, rec.ScriptSha256, cookies, null, CancellationToken.None);
            return status["loggedIn"] is JsonValue flag && flag.TryGetValue<bool>(out var ok) && ok;
        }

        _ = LoadLoginButtonAsync();
        afterVerify = () => _ = LoadPageAsync(append: false);

        layoutToggleBtn.Click += (_, _) =>
        {
            isListLayout = !isListLayout;
            ParkKit.SetTonalButtonLabel(layoutToggleBtn, isListLayout ? L.Tr("切换为卡片") : L.Tr("切换为单行列表"));
            ParkKit.SetTonalButtonSelection(layoutToggleBtn, false, isListLayout ? "\uF0E2" : "\uE8FD");
            if (cachedItems.Count == 0) return;
            var offset = resultsScroll.VerticalOffset;
            RenderItems();
            if (isListLayout && offset > 0)
            {
                resultsScroll.DispatcherQueue.TryEnqueue(() =>
                {
                    resultsScroll.UpdateLayout();
                    resultsScroll.ChangeView(null, offset, null, disableAnimation: true);
                });
            }
        };

        searchBox.QuerySubmitted += (sender, e) =>
        {
            var previousScope = FilterScope();
            currentKeyword = e.QueryText?.Trim() ?? string.Empty;
            searching = !string.IsNullOrWhiteSpace(currentKeyword);
            if (FilterScope() != previousScope) preset = settings.RememberedFilters(FilterScope()) ?? new JsonObject();
            RebuildFeedTabs();
            _ = LoadPageAsync(append: false);
        };

        RebuildFeedTabs();
        if (initialPage != null) ShowPage(initialPage, 1, false);
        pageGrid.Loaded += (_, _) =>
        {
            if (focusSearch)
            {
                focusSearch = false;
                completedFirstPage = true;
                searchBox.Focus(FocusState.Programmatic);
                resultsScroll.Content = ParkKit.EmptyState("\uE721", L.Tr("在此站点搜索"), L.Tr("请先输入搜索关键词"));
                SetResultsHost(resultsScroll);
                return;
            }
            if (!completedFirstPage && !pageLoading) _ = LoadPageAsync(false);
        };
        pageGrid.Unloaded += (_, _) =>
        {
            WatchViewport(null);
            requestGeneration++;
            pageRequest?.Cancel();
            randomRequest?.Cancel();
            var interruptedAppend = pageLoading && currentPage > 0;
            pageLoading = false;
            if (interruptedAppend) RebuildFooter();
        };
        return pageGrid;
    }

    public static FrameworkElement CreateAggregateSearchView(string initialKeyword, WorkNavigationCallbacks callbacks, MainWindow window, string? category = null, bool metadataOnly = false)
    {
        var c = ParkTheme.Current;
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var stack = new StackPanel { Spacing = 18, Padding = new Thickness(24, 18, 24, 36) };

        stack.Children.Add(ParkKit.PageHeader($"{L.Tr("搜索")} · {initialKeyword}", 24));

        var resultsHost = new StackPanel { Spacing = 20 };
        stack.Children.Add(resultsHost);
        scroll.Content = stack;

        var searchable = AppHost.Instance.Sources.AllSources
            .Where(s => s.Enabled && s.Manifest.Capabilities.MetadataOnly == metadataOnly && !s.Manifest.Capabilities.RankingOnly
                && (s.Manifest.Capabilities.Search || metadataOnly && s.Manifest.Capabilities.MetadataSearch))
            .Where(s => category is null || s.Manifest.Category == category)
            .ToList();

        var slots = new SemaphoreSlim(4);
        if (searchable.Count == 0) resultsHost.Children.Add(ParkKit.PageHeader(L.Tr("没有结果"), 16));
        foreach (var src in searchable)
        {
            var groupBox = new StackPanel { Spacing = 8 };
            var statusTitle = new TextBlock
            {
                Text = $"{src.Manifest.Name} · …",
                FontFamily = ParkTheme.SansFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = c.OnSurface,
            };
            groupBox.Children.Add(statusTitle);
            var rowScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            groupBox.Children.Add(rowScroll);
            var reviewHost = new Grid();
            groupBox.Children.Add(reviewHost);
            resultsHost.Children.Add(groupBox);

            CancellationTokenSource? pending = null;
            bool complete = false;
            async Task LoadAsync()
            {
                if (pending != null || complete || !groupBox.IsLoaded) return;
                using var request = new CancellationTokenSource();
                pending = request;
                statusTitle.Text = $"{src.Manifest.Name} · …";
                rowScroll.Content = null;
                try
                {
                    await slots.WaitAsync(request.Token);
                    WorkPage page;
                    try
                    {
                        page = await AppHost.Instance.Sources.SearchSourceAsync(src.Key, initialKeyword, ct: request.Token, category: category,
                            review: (uri, replay, token) => SiteReview.ShowAsync(reviewHost, window, uri, replay, token, src.Key));
                    }
                    finally { slots.Release(); }
                    request.Token.ThrowIfCancellationRequested();
                    var visible = page.Items.Where(w => !AppHost.Instance.CurrentBlockEngine.IsBlocked(w)).Take(12).ToList();
                    statusTitle.Text = $"{src.Manifest.Name} ({visible.Count})";
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                    foreach (var item in visible)
                        row.Children.Add(metadataOnly
                            ? ParkKit.TonalButton(item.Title, onClick: () => callbacks.OpenWork(item, false))
                            : WorkCardBuilder.CreateCard(item, callbacks, width: 156));
                    row.Children.Add(ParkKit.TonalButton(L.Tr("全部"), onClick: () =>
                        window.OpenSource(src.Key, initialKeyword, initialPage: page, category: category)));
                    rowScroll.Content = row;
                    complete = true;
                }
                catch (Exception) when (request.IsCancellationRequested) { }
                catch (Exception)
                {
                    statusTitle.Text = $"{src.Manifest.Name} · {L.Tr("站点加载失败，请重试")}";
                    rowScroll.Content = ParkKit.TonalButton(L.Tr("重试"), onClick: () => _ = LoadAsync());
                }
                finally
                {
                    if (ReferenceEquals(pending, request))
                    {
                        pending = null;
                        reviewHost.Children.Clear();
                    }
                }
            }
            groupBox.Loaded += (_, _) => _ = LoadAsync();
            groupBox.Unloaded += (_, _) => { pending?.Cancel(); pending = null; reviewHost.Children.Clear(); };
        }

        return scroll;
    }

    public static FrameworkElement CreateReverseSearchView(MainWindow host) => new ReverseImageSearchView(host);

    public static FrameworkElement CreateRankingsView(WorkNavigationCallbacks callbacks)
    {
        var stack = new StackPanel { Spacing = 16, Padding = new Thickness(24, 18, 24, 36) };
        stack.Children.Add(ParkKit.PageHeader(L.Tr("排行榜"), 26));

        var rankingSources = AppHost.Instance.Sources.AllSources
            .Where(s => s.Enabled && s.Manifest.Capabilities.Rankings)
            .ToList();

        if (rankingSources.Count == 0)
        {
            stack.Children.Add(ParkKit.EmptyState("\uE8CB", L.Tr("排行榜"), L.Tr("没有结果")));
            return new ScrollViewer { Content = stack };
        }

        var rows = rankingSources.Select(s =>
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock
            {
                Text = $"{s.Manifest.Name} · {L.DomainDisplayName(s.Manifest.Category)}",
                VerticalAlignment = VerticalAlignment.Center,
            });
            var openBtn = ParkKit.TonalButton(L.Tr("详情"), onClick: () => callbacks.SearchTagInSource?.Invoke(s.Key, string.Empty, null));
            Grid.SetColumn(openBtn, 1);
            g.Children.Add(openBtn);
            return (UIElement)g;
        });

        stack.Children.Add(ParkKit.RowGroupCard(L.Tr("排行榜"), rows));
        return new ScrollViewer { Content = stack };
    }

    private static Button BuildSourceEntryTile(InstalledSourceRecord src, Action onClick)
    {
        var c = ParkTheme.Current;
        var brand = ParkTheme.SourceBrush(src.Manifest.Color, c.Primary);

        var row = new Grid { Width = 256, ColumnSpacing = 12, Padding = new Thickness(12, 10, 12, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = brand,
            Child = new TextBlock
            {
                Text = src.Manifest.Name[..1].ToUpperInvariant(),
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        info.Children.Add(new TextBlock
        {
            Text = src.Manifest.Name,
            FontFamily = ParkTheme.SansFont,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = c.OnSurface,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var sub = src.LastLatencyMs is { } ms and < 9000 ? $"{ms} ms · v{src.Manifest.Version}" : $"v{src.Manifest.Version}";
        info.Children.Add(new TextBlock
        {
            Text = sub,
            FontFamily = ParkTheme.MonoFont,
            FontSize = 11,
            Foreground = c.OnSurfaceVariant,
        });
        Grid.SetColumn(info, 1);
        row.Children.Add(info);

        var arrow = new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = 12,
            Foreground = c.OnSurfaceVariant,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(arrow, 2);
        row.Children.Add(arrow);

        var tile = new Button
        {
            Background = c.Card,
            BorderBrush = c.OutlineVariant,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(0),
            Content = row,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tile, src.Manifest.Name);
        tile.Click += (_, _) => onClick();
        return tile;
    }

    private static async Task PopulateContinueShelfAsync(StackPanel host, WorkNavigationCallbacks callbacks, HistoryDomainScope? scope, Action openHistory, DiscoveryTitles titles, int? restoreFocus = null)
    {
        var history = await AppHost.Instance.Library.GetHistoryAsync(limit: 12, scope: scope);
        host.DispatcherQueue.TryEnqueue(() =>
        {
            host.Children.Clear();
            if (history.Count == 0) return;
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            header.Children.Add(new TextBlock
            {
                Text = L.Tr("历史"),
                FontFamily = ParkTheme.SerifFont,
                FontSize = 19,
                FontWeight = FontWeights.SemiBold,
                Foreground = ParkTheme.Current.OnSurface,
            });
            header.Children.Add(ParkKit.TonalButton(L.Tr("查看全部"), onClick: openHistory));
            host.Children.Add(header);

            var hScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            foreach (var entry in history)
            {
                var card = WorkCardBuilder.CreateCard(entry.Item, callbacks, width: 152, bindTitle: titles.Bind);
                var index = row.Children.Count;
                var menu = (MenuFlyout)card.ContextFlyout;
                var remove = new MenuFlyoutItem { Text = L.Tr("移除"), Icon = new FontIcon { Glyph = "\uE74D" } };
                remove.Click += async (_, _) =>
                {
                    if (!remove.IsEnabled || card.XamlRoot is not { } root) return;
                    remove.IsEnabled = false;
                    try
                    {
                        var confirm = new ContentDialog
                        {
                            XamlRoot = root, Title = L.Tr("删除选中的历史记录？"), Content = entry.Item.Title,
                            PrimaryButtonText = L.Tr("删除"), CloseButtonText = L.Tr("取消"),
                            DefaultButton = ContentDialogButton.Close,
                        };
                        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
                        await AppHost.Instance.Library.RemoveHistoryAsync([entry]);
                        await PopulateContinueShelfAsync(host, callbacks, scope, openHistory, titles, index);
                    }
                    catch
                    {
                        if (card.IsLoaded)
                            await new ContentDialog { XamlRoot = root, Content = L.Tr("保存失败，请重试"), CloseButtonText = L.Tr("确定") }.ShowAsync();
                    }
                    finally { remove.IsEnabled = true; }
                };
                menu.Items.Add(new MenuFlyoutSeparator());
                menu.Items.Add(remove);
                if (restoreFocus is int target && index == Math.Min(target, history.Count - 1))
                {
                    void RestoreOnce(object sender, RoutedEventArgs args)
                    {
                        card.Loaded -= RestoreOnce;
                        card.Focus(FocusState.Keyboard);
                    }
                    card.Loaded += RestoreOnce;
                }
                row.Children.Add(card);
            }
            hScroll.Content = row;
            host.Children.Add(hScroll);
        });
    }

    private static List<string> FilterDomains(IReadOnlyList<string> domains, string dimension, string media)
    {
        return domains.Where(d =>
        {
            // 直播与在线游戏分区已按要求下线：来源与能力均不再对外暴露。
            if (d is "live" or "onlineGame") return false;
            var dimOk = dimension switch
            {
                "twoD" => PublicContract.TwoDDomains.Contains(d) || d is "other",
                "threeD" => PublicContract.ThreeDDomains.Contains(d) || d is "other",
                _ => true,
            };
            if (!dimOk) return false;

            return media switch
            {
                "image" => PublicContract.ImageMediaDomains.Contains(d),
                "video" => PublicContract.VideoMediaDomains.Contains(d),
                "other" => !PublicContract.ImageMediaDomains.Contains(d) && !PublicContract.VideoMediaDomains.Contains(d),
                _ => true,
            };
        }).ToList();
    }
}
