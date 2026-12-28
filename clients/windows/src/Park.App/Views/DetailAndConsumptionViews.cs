using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Park.App.Controls;
using Park.App.Interop;
using Park.App.Services;
using Park.App.Shell;
using Park.App.Theme;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Core.Models;
using Park.Library;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;
using Windows.System;

namespace Park.App.Views;

internal sealed class ReaderSurface : Grid
{
    internal Action? RefreshLabels { get; set; }
    internal Microsoft.Win32.SafeHandles.SafeFileHandle? DisplayRequest { get; set; }
}

public static class WorkDetailAndReadersViews
{
    public static FrameworkElement CreateWorkDetailView(
        WorkItem initialWork,
        MainWindow hostWindow,
        WorkNavigationCallbacks callbacks,
        WorkDetail? openedDetail = null)
    {
        var record = AppHost.Instance.Sources.GetSource(initialWork.Source);
        if (record is not null && (record.Manifest.Capabilities.MetadataOnly ||
            record.Manifest.Capabilities is { RankingOnly: true, MetadataDetail: true }))
            return WorkInformation.Create(initialWork, record.Manifest, hostWindow);
        var c = ParkTheme.Current;
        var stageHost = new Grid { Padding = new Thickness(24, 18, 24, 32) };
        stageHost.Children.Add(new ProgressRing { IsActive = true, Width = 38, Height = 38 });

        var revealBlockedTemporarily = false;

        async Task LoadDetailAsync()
        {
            try
            {
                var srcRec = AppHost.Instance.Sources.GetSource(initialWork.Source);
                var detail = openedDetail ?? await AppHost.Instance.Sources.FetchDetailAsync(initialWork.Source, initialWork.Id, initialWork,
                    review: (page, replay, token) => SiteReview.ShowAsync(stageHost, hostWindow, page, replay, token, initialWork.Source));
                var isFav = await AppHost.Instance.Library.IsFavoriteAsync(detail.Item.Source, detail.Item.Id);
                var chProgress = await AppHost.Instance.Library.GetChapterProgressAsync(detail.Item.Source, detail.Item.Id);
                var recentHist = await AppHost.Instance.Library.GetWorkHistoryAsync(detail.Item);
                var tagLabels = await DetailTagMenu.ReadLabelsAsync(detail);

                stageHost.DispatcherQueue.TryEnqueue(() =>
                {
                    stageHost.Children.Clear();
                    if (!revealBlockedTemporarily && AppHost.Instance.CurrentBlockEngine.IsBlocked(detail))
                    {
                        var revealBtn = ParkKit.TonalButton(L.Tr("临时显示本页已屏蔽内容"), "\uE7B3", onClick: () =>
                        {
                            revealBlockedTemporarily = true;
                            _ = LoadDetailAsync();
                        });
                        stageHost.Children.Add(ParkKit.EmptyState("\uE7BA", L.Tr("已隐藏屏蔽内容"), detail.Item.Source, revealBtn));
                        return;
                    }

                    var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    var outer = new StackPanel { Spacing = 24, MaxWidth = 1220 };

                    const double coverWidth = 260;
                    const double columnSpacing = 28;
                    var heroGrid = new Grid { ColumnSpacing = columnSpacing };
                    heroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    heroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(coverWidth) });
                    heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var coverBox = new Grid
                    {
                        Width = coverWidth,
                        MinHeight = 340,
                        MaxHeight = 420,
                        CornerRadius = new CornerRadius(12),
                        Background = c.Card,
                        BorderBrush = c.OutlineVariant,
                        BorderThickness = new Thickness(1),
                    };
                    var phIcon = new FontIcon
                    {
                        Glyph = ParkKit.MediaSemanticGlyph(detail.Item.MediaKind),
                        FontSize = 40,
                        Foreground = c.OnSurfaceVariant,
                    };
                    var coverImg = new Image { Stretch = Stretch.Uniform };
                    coverBox.Children.Add(phIcon);
                    coverBox.Children.Add(coverImg);
                    if (!string.IsNullOrEmpty(detail.Item.Cover))
                        _ = WorkCardBuilder.LoadCoverIntoImageAsync(srcRec?.Manifest, detail.Item.Cover, coverImg, phIcon);
                    heroGrid.Children.Add(coverBox);

                    var rightCol = new StackPanel { Spacing = 14 };
                    // Full natural-wrapping serif title per DESIGN.md
                    rightCol.Children.Add(ParkKit.PageHeader(detail.Item.Title, 26));

                    if (!string.IsNullOrEmpty(detail.Item.Subtitle))
                    {
                        rightCol.Children.Add(new TextBlock
                        {
                            Text = detail.Item.Subtitle,
                            FontFamily = ParkTheme.SansFont,
                            FontSize = 14,
                            Foreground = c.OnSurfaceVariant,
                            TextWrapping = TextWrapping.Wrap,
                        });
                    }

                    var uploadedDate = WorkCardBuilder.FormatUploadedDate(
                        string.IsNullOrWhiteSpace(detail.Item.Uploaded) ? initialWork.Uploaded : detail.Item.Uploaded);
                    if (uploadedDate is not null)
                    {
                        rightCol.Children.Add(new TextBlock
                        {
                            Text = $"{L.Tr("上传日期")}  {uploadedDate}",
                            FontFamily = ParkTheme.SansFont,
                            FontSize = 12.5,
                            Foreground = c.OnSurfaceVariant,
                            TextWrapping = TextWrapping.Wrap,
                        });
                    }

                    // Primary + Secondary Action Bar
                    var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                    if (srcRec?.Manifest is { Category:"game",Capabilities.GameResources:true })
                        actionRow.Children.Add(ParkKit.TonalButton(L.Tr("查看游戏资源"), onClick:() =>
                            hostWindow.NavigatePrimary(() => new GameResourceView(detail.Item,hostWindow))));

                    var primaryLabel = detail.Item.MediaKind switch
                    {
                        "video" or "voice" => L.Tr("播放"),
                        "novel" => L.Tr("阅读"),
                        "article" => L.Tr("阅读"),
                        _ => L.Tr("阅读"),
                    };

                    if (detail.EffectiveChapters.Count > 0)
                    {
                        var target = PlaybackResolver.Resolve(detail, recentHist, chProgress);
                        var label = recentHist?.ChapterId == target.ChapterId && detail.Item.MediaKind is "comic" or "novel"
                            ? L.Tr("继续阅读") : primaryLabel;
                        actionRow.Children.Add(ParkKit.PrimaryButton(label, "\uE768", () =>
                            OpenConsumptionView(detail, target.ChapterId, target.ChapterTitle, target.Page, target.PositionSeconds, hostWindow)));
                    }
                    else if (detail.Item.MediaKind == "voice"
                        && detail.Item.RawJson["voiceRoot"] is System.Text.Json.Nodes.JsonObject directoryRoot
                        && directoryRoot["type"]?.GetValue<string>() == "directory")
                    {
                        // 目录型音声（作品本身就是一个目录，没有章节列表）主按钮直接进入目录浏览。
                        actionRow.Children.Add(ParkKit.PrimaryButton(primaryLabel, "\uE768", () =>
                            OpenConsumptionView(detail, "_", detail.Item.Title, 0, 0, hostWindow)));
                    }

                    if (detail.Item.MediaKind == "voice"
                        && detail.Item.RawJson["voiceRoot"] is System.Text.Json.Nodes.JsonObject browseRoot
                        && browseRoot["type"]?.GetValue<string>() == "directory"
                        && detail.EffectiveChapters.Count > 0)
                    {
                        actionRow.Children.Add(ParkKit.TonalButton(L.Tr("目录"), "\uE8B7", onClick: () =>
                            OpenConsumptionView(detail, "_", detail.Item.Title, 0, 0, hostWindow)));
                    }

                    var favBtn = ParkKit.TonalButton(L.Tr("收藏"), isFav ? "\uE735" : "\uE734", selected: isFav);
                    var favoriteStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
                    int favoriteRevision = 0;
                    async Task ReadFavoriteAsync()
                    {
                        int revision = ++favoriteRevision;
                        try
                        {
                            bool current = await AppHost.Instance.Library.IsFavoriteAsync(detail.Item.Source, detail.Item.Id);
                            if (!favBtn.IsLoaded || favoriteRevision != revision) return;
                            ParkKit.SetTonalButtonSelection(favBtn, current, current ? "\uE735" : "\uE734");
                        }
                        catch (Exception) { if (favBtn.IsLoaded) FavoriteError(); }
                    }
                    void FavoriteError()
                    {
                        favoriteStatus.Text = L.Tr("操作失败，请重试");
                        favoriteStatus.Visibility = Visibility.Visible;
                    }
                    void WorkChanged(string uid)
                    {
                        if (uid == detail.Item.Uid) favBtn.DispatcherQueue.TryEnqueue(() => _ = ReadFavoriteAsync());
                    }
                    favBtn.Loaded += (_, _) => { AppHost.Instance.Library.WorkChanged += WorkChanged; _ = ReadFavoriteAsync(); };
                    favBtn.Unloaded += (_, _) => { favoriteRevision++; AppHost.Instance.Library.WorkChanged -= WorkChanged; };
                    favBtn.Click += async (_, _) =>
                    {
                        if (!favBtn.IsEnabled) return;
                        favBtn.IsEnabled = false;
                        favoriteStatus.Visibility = Visibility.Collapsed;
                        try { await FavoriteCommand.ToggleAsync(favBtn, detail.Item, callbacks); }
                        catch (Exception) { if (favBtn.IsLoaded) FavoriteError(); }
                        finally { favBtn.IsEnabled = true; }
                    };
                    actionRow.Children.Add(favBtn);

                    bool descending = false;
                    var capabilities = srcRec?.Manifest.Capabilities;
                    if ((capabilities?.Chapter == true || capabilities?.TextChapter == true) && detail.EffectiveChapters.Count > 0)
                    {
                        actionRow.Children.Add(ParkKit.TonalButton(L.Tr("下载"), "\uE896", onClick: async () =>
                            await ChapterDirectory.ChooseAsync(hostWindow, detail, true, descending, () => Task.CompletedTask)));
                    }
                    else if (detail.Item.MediaKind == "video" && detail.EffectiveChapters.Count > 0)
                    {
                        actionRow.Children.Add(ParkKit.TonalButton(L.Tr("下载"), "\uE896", onClick: async () =>
                        {
                            var episodes = detail.EffectiveChapters.ToList();
                            var boxes = new List<(ChapterInfo Chapter, CheckBox Box)>();
                            var list = new StackPanel { Spacing = 8, Width = 420 };
                            foreach (var ep in episodes)
                            {
                                var box = new CheckBox { Content = ep.Title, IsChecked = episodes.Count == 1 };
                                boxes.Add((ep, box));
                                list.Children.Add(box);
                            }
                            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
                            var picker = new ContentDialog
                            {
                                XamlRoot = actionRow.XamlRoot,
                                Title = L.Tr("下载"),
                                Content = new StackPanel
                                {
                                    Spacing = 12,
                                    Children = { new ScrollViewer { Content = list, MaxHeight = 380 }, status },
                                },
                                PrimaryButtonText = L.Tr("下载"),
                                CloseButtonText = L.Tr("取消"),
                                DefaultButton = ContentDialogButton.Primary,
                            };
                            if (await picker.ShowAsync() != ContentDialogResult.Primary) return;
                            var picked = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Chapter).ToList();
                            if (picked.Count == 0) return;
                            try
                            {
                                var queued = 0;
                                foreach (var ep in picked)
                                {
                                    using var lines = await AppHost.Instance.Sources.DownloadLinesAsync(detail.Item, ep,
                                        CancellationToken.None);
                                    var options = lines.Options();
                                    if (options.Length == 0) throw new SourceError("NOT_FOUND", "此影片暂无可用播放地址");
                                    var index = VideoResolutionPicker.RecommendedIndex(options);
                                    if (options.Length > 1)
                                    {
                                        var combo = VideoResolutionPicker.CreateCombo(options);
                                        var linePicker = new ContentDialog
                                        {
                                            XamlRoot = actionRow.XamlRoot,
                                            Title = L.Tr("选择下载分辨率"),
                                            Content = combo,
                                            PrimaryButtonText = L.Tr("下载"),
                                            CloseButtonText = L.Tr("取消"),
                                            DefaultButton = ContentDialogButton.Primary,
                                        };
                                        if (await linePicker.ShowAsync() != ContentDialogResult.Primary) return;
                                        index = combo.SelectedIndex;
                                    }
                                    await AppHost.Instance.Downloads.EnqueueVideoAsync(detail.Item, [ep], lines, (uint)index);
                                    queued++;
                                }
                                if (queued > 0) status.Text = L.Tr("已加入下载队列");
                            }
                            catch (Exception error) { status.Text = error.Message; }
                        }));
                    }

                    if (!string.IsNullOrEmpty(detail.Url) && Uri.TryCreate(detail.Url, UriKind.Absolute, out var origUri))
                    {
                        actionRow.Children.Add(ParkKit.TonalButton("URL", "\uE8A7", onClick: () => _ = Launcher.LaunchUriAsync(origUri)));
                    }

                    rightCol.Children.Add(actionRow);
                    rightCol.Children.Add(favoriteStatus);

                    // Description
                    if (!string.IsNullOrWhiteSpace(detail.Description))
                    {
                        rightCol.Children.Add(new TextBlock
                        {
                            Text = detail.Description,
                            FontFamily = ParkTheme.SansFont,
                            FontSize = 13.5,
                            Foreground = c.OnSurface,
                            TextWrapping = TextWrapping.Wrap,
                            IsTextSelectionEnabled = true,
                        });
                    }

                    // 署名信息：无论插件有没有提供作者/上传者/角色，都在所有分区与子分区的详情页固定显示。
                    // 缺失时明确写“原站未标注”，而不是让用户误以为标签区里根本没有这些信息。
                    var creditPanel = new StackPanel { Spacing = 8 };
                    creditPanel.Children.Add(new TextBlock
                    {
                        Text = L.Tr("署名信息"),
                        FontFamily = ParkTheme.SansFont,
                        FontSize = 16,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = c.OnSurface,
                    });
                    var authorSearch = detail.Item.RawJson["authorSearch"] as System.Text.Json.Nodes.JsonObject;
                    AddCreditRow(creditPanel, L.Tr("作者"), detail.Item.Authors, author =>
                    {
                        var authorButton = ParkKit.TonalButton(author);
                        var status = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
                        DetailTagMenu.Attach(authorButton, status, detail.Item.Source, new TagEntry(author,
                            authorSearch?["keyword"]?.ToString() ?? author,
                            Filters: authorSearch?["filters"] as System.Text.Json.Nodes.JsonObject),
                            "", null, detail.CanSubscribe);
                        if (authorSearch?["url"]?.ToString() is { Length: > 0 } address)
                            return [ContentLink(address, author, authorButton, status)];
                        authorButton.Click += (_, _) => callbacks.SearchTagInSource?.Invoke(detail.Item.Source,
                            authorSearch?["keyword"]?.ToString() ?? author, authorSearch?["filters"] as System.Text.Json.Nodes.JsonObject);
                        return [authorButton, status];
                    });
                    IReadOnlyList<string> uploaders = string.IsNullOrWhiteSpace(detail.Item.Uploader)
                        ? Array.Empty<string>() : new[] { detail.Item.Uploader! };
                    AddCreditRow(creditPanel, L.Tr("上传者"), uploaders);
                    AddCreditRow(creditPanel, L.Tr("角色"), detail.Item.Characters);
                    if (detail.Item.Franchise.Count > 0)
                        AddCreditRow(creditPanel, L.Tr("作品系列"), detail.Item.Franchise);
                    rightCol.Children.Add(creditPanel);

                    var tagUpdates = new List<Action<Dictionary<(string,string),string>>>();
                    // Namespaced ActionTags
                    foreach (var group in detail.TagGroups)
                    {
                        var tagRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                        tagRow.Children.Add(new TextBlock
                        {
                            Text = $"{L.TranslatePlugin(srcRec?.Manifest.I18n, group.Label)}:",
                            FontSize = 12.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = c.OnSurfaceVariant,
                            VerticalAlignment = VerticalAlignment.Center,
                        });

                        var wrap = new GridView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = false };
                        var tagStatus = new TextBlock { Visibility=Visibility.Collapsed, TextWrapping=TextWrapping.Wrap };
                        foreach (var tag in group.Tags)
                        {
                            var label = tagLabels.GetValueOrDefault((group.Namespace,tag.Name));
                            var chip = ParkKit.TonalButton(label ?? tag.Name, onClick: () => callbacks.SearchTagInSource?.Invoke(detail.Item.Source, tag.Keyword, tag.Filters));
                            DetailTagMenu.Attach(chip,tagStatus,detail.Item.Source,tag,group.Namespace,label,detail.CanSubscribe);
                            tagUpdates.Add(labels =>
                            {
                                var translated = labels.GetValueOrDefault((group.Namespace,tag.Name));
                                ParkKit.SetTonalButtonLabel(chip, translated ?? tag.Name);
                                DetailTagMenu.Attach(chip,tagStatus,detail.Item.Source,tag,group.Namespace,translated,detail.CanSubscribe);
                            });
                            chip.MinHeight = 28;
                            chip.Padding = new Thickness(10, 3, 10, 3);
                            wrap.Items.Add(chip);
                        }
                        rightCol.Children.Add(tagRow);
                        rightCol.Children.Add(wrap);
                        rightCol.Children.Add(tagStatus);
                    }

                    if (tagUpdates.Count > 0 && DictionarySettings.Offered(detail.Item.Source,L.CurrentLocale))
                    {
                        var locale = L.CurrentLocale;
                        void OpenDictionary() => hostWindow.NavigatePrimary(() =>
                        {
                            var panel = new StackPanel { Spacing = 12, Padding = new Thickness(24) };
                            panel.Children.Add(new TextBlock { Text = L.Tr("翻译包管理"), FontSize = 22, FontWeight = FontWeights.SemiBold });
                            panel.Children.Add(new DictionarySettings(detail.Item.Source,locale));
                            return new ScrollViewer { Content = panel };
                        }, true, stageHost);
                        var guide = new DictionaryReminder(detail.Item.Source,locale,OpenDictionary,async () =>
                        {
                            var labels = await DetailTagMenu.ReadLabelsAsync(detail);
                            foreach (var refresh in tagUpdates) refresh(labels);
                        });
                        rightCol.Children.Add(guide);
                    }
                    Grid.SetColumn(rightCol, 1);
                    heroGrid.Children.Add(rightCol);
                    var textSettings = new Windows.UI.ViewManagement.UISettings();
                    void ArrangeHeader()
                    {
                        double width = heroGrid.ActualWidth;
                        if (width <= 0) return;
                        double actionWidth = (actionRow.Children.Count - 1) * actionRow.Spacing;
                        foreach (var button in actionRow.Children)
                        {
                            button.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                            actionWidth += button.DesiredSize.Width;
                        }
                        double sideWidth = width - coverWidth - columnSpacing;
                        bool sideBySide = width >= 960 && sideWidth >= Math.Max(actionWidth, 440 * textSettings.TextScaleFactor);
                        heroGrid.ColumnSpacing = sideBySide ? columnSpacing : 0;
                        heroGrid.RowSpacing = sideBySide ? 0 : 18;
                        heroGrid.ColumnDefinitions[0].Width = sideBySide ? new GridLength(coverWidth) : new GridLength(1, GridUnitType.Star);
                        heroGrid.ColumnDefinitions[1].Width = sideBySide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                        coverBox.Width = Math.Min(coverWidth, width);
                        Grid.SetColumn(rightCol, sideBySide ? 1 : 0);
                        Grid.SetRow(rightCol, sideBySide ? 0 : 1);
                        actionRow.Orientation = actionWidth <= (sideBySide ? sideWidth : width)
                            ? Orientation.Horizontal : Orientation.Vertical;
                    }
                    heroGrid.SizeChanged += (_, _) => ArrangeHeader();
                    outer.Children.Add(heroGrid);

                    // Article Sequential Blocks (for type: 'article' feed posts)
                    if (detail.Blocks.Count > 0)
                    {
                        var articleStack = new StackPanel { Spacing = 14, MaxWidth = 820 };
                        foreach (var blk in detail.Blocks)
                        {
                            if (blk.Type == "text" && !string.IsNullOrWhiteSpace(blk.Text))
                            {
                                articleStack.Children.Add(new TextBlock
                                {
                                    Text = blk.Text,
                                    FontFamily = ParkTheme.SansFont,
                                    FontSize = 15,
                                    LineHeight = 26,
                                    Foreground = c.OnSurface,
                                    TextWrapping = TextWrapping.Wrap,
                                    IsTextSelectionEnabled = true,
                                });
                            }
                            else if (blk.Type == "image" && !string.IsNullOrEmpty(blk.Url))
                            {
                                var blkImg = new Image { MaxHeight = 680, Stretch = Stretch.Uniform };
                                _ = WorkCardBuilder.LoadCoverIntoImageAsync(srcRec?.Manifest, blk.Url, blkImg);
                                articleStack.Children.Add(blkImg);
                            }
                            else if (blk.Type == "video" && !string.IsNullOrEmpty(blk.VideoId))
                            {
                                var videoId = blk.VideoId;
                                var videoCard = new Grid { MaxWidth = 820 };
                                if (!string.IsNullOrEmpty(blk.Preview))
                                {
                                    var poster = new Image { MaxHeight = 680, Stretch = Stretch.Uniform };
                                    _ = WorkCardBuilder.LoadCoverIntoImageAsync(srcRec?.Manifest, blk.Preview, poster);
                                    videoCard.Children.Add(poster);
                                }
                                var playBtn = ParkKit.PrimaryButton(L.Tr("播放"), "\uE768", () =>
                                    hostWindow.NavigatePrimary(() => CreateMediaPlayerView(detail, videoId, detail.Item.Title, 0, hostWindow)));
                                playBtn.HorizontalAlignment = HorizontalAlignment.Center;
                                playBtn.VerticalAlignment = VerticalAlignment.Center;
                                videoCard.Children.Add(playBtn);
                                articleStack.Children.Add(videoCard);
                            }
                        }
                        outer.Children.Add(articleStack);
                    }

                    // Chapters / Episodes List
                    if (detail.EffectiveChapters.Count > 0 && detail.Blocks.Count == 0)
                    {
                        var directory = new StackPanel { Spacing = 8 };
                        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                        var entries = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                        var sort = new Button();
                        void RenderDirectory()
                        {
                            sort.Content = L.Tr(descending ? "倒序" : "正序");
                            var ordered = descending ? detail.EffectiveChapters.Reverse() : detail.EffectiveChapters;
                            var chRows = ordered.Select(ch =>
                            {
                                chProgress.TryGetValue(ch.Id, out var snap);
                                var rowGrid = new Grid();
                                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                                var titleLbl = new TextBlock
                                {
                                    Text = snap?.Read == true ? $"✓ {ch.Title}" : ch.Title,
                                    FontFamily = ParkTheme.SansFont,
                                    Foreground = snap?.Read == true ? c.OnSurfaceVariant : c.OnSurface,
                                    VerticalAlignment = VerticalAlignment.Center,
                                };
                                rowGrid.Children.Add(titleLbl);

                                var capturedCh = ch;
                                var openChBtn = ParkKit.TonalButton(primaryLabel, "\uE768", onClick: () =>
                                {
                                    OpenConsumptionView(detail, capturedCh.Id, capturedCh.Title, snap?.LastPage ?? 0, snap?.Position ?? 0, hostWindow);
                                });
                                Grid.SetColumn(openChBtn, 1);
                                rowGrid.Children.Add(openChBtn);
                                return (UIElement)rowGrid;
                            });
                            entries.Content = ParkKit.RowGroupCard($"{detail.EffectiveChapters.Count}", chRows);
                        }
                        sort.Click += (_, _) => { descending = !descending; RenderDirectory(); };
                        controls.Children.Add(sort);
                        if (detail.Item.MediaKind != "video")
                        {
                            controls.Children.Add(ParkKit.TonalButton(L.Tr("管理章节"), onClick: async () =>
                                await ChapterDirectory.ChooseAsync(hostWindow, detail, false, descending, async () =>
                                {
                                    chProgress = await AppHost.Instance.Library.GetChapterProgressAsync(detail.Item.Source, detail.Item.Id);
                                    RenderDirectory();
                                })));
                        }
                        RenderDirectory();
                        directory.Children.Add(controls);
                        directory.Children.Add(entries);
                        outer.Children.Add(directory);
                    }

                    if (detail.Variants.Count > 0 || !string.IsNullOrWhiteSpace(detail.Item.WorkCode))
                    {
                        var editions = new List<UIElement>();
                        foreach (var variant in detail.Variants)
                        {
                            var labels = (variant.RawJson["editions"] as System.Text.Json.Nodes.JsonArray)?
                                .Select(entry => L.TranslatePlugin(srcRec?.Manifest.I18n, entry?.ToString() ?? string.Empty))
                                .Where(label => !string.IsNullOrWhiteSpace(label));
                            var label = string.Join(" · ", labels ?? []);
                            editions.Add(ParkKit.TonalButton(label.Length == 0 ? variant.Title : label,
                                onClick: () => callbacks.OpenWork(variant, false)));
                        }
                        if (detail.Item.WorkCode?.Trim() is { Length: > 0 } code && srcRec is not null)
                        {
                            if (srcRec.Manifest.Capabilities.Search)
                                editions.Add(ParkKit.TonalButton(L.Tr("站内查找版本"),
                                    onClick: () => callbacks.SearchTagInSource?.Invoke(detail.Item.Source, code, null)));
                            editions.Add(ParkKit.TonalButton(L.Tr("跨站查找版本"),
                                onClick: () => hostWindow.SearchAcrossSources(code, srcRec.Manifest.Category)));
                        }
                        if (editions.Count > 0) outer.Children.Add(ParkKit.RowGroupCard(L.Tr("其他版本"), editions));
                    }

                    if (detail.Item.MediaKind == "comic" && detail.EffectiveChapters.Count > 0 &&
                        (detail.Thumbnails.Count > 0 || detail.HasThumbnailPages && detail.ThumbnailTotal != 0))
                    {
                        var target = PlaybackResolver.Resolve(detail, recentHist, chProgress);
                        outer.Children.Add(DetailThumbnails.Create(detail, srcRec?.Manifest, page =>
                            OpenConsumptionView(detail, target.ChapterId, target.ChapterTitle, page, 0, hostWindow), ReviewSection));
                    }

                    // Related Works Shelf
                    if (detail.Related.Count > 0)
                    {
                        var relScroll = new ScrollViewer
                        {
                            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        };
                        var relRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                        foreach (var r in detail.Related.Where(w => !AppHost.Instance.CurrentBlockEngine.IsBlocked(w)))
                            relRow.Children.Add(WorkCardBuilder.CreateCard(r, callbacks, width: 162));
                        relScroll.Content = relRow;
                        outer.Children.Add(relScroll);
                    }

                    // 相关推荐兜底：详情没有相关作品且源未声明相关能力时，用首个标签搜索同源同类作品。
                    StackPanel? recommendRow = null;
                    var recommendPanel = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
                    if (detail.Related.Count == 0 && !detail.HasRelated)
                    {
                        recommendPanel.Children.Add(ParkKit.PageHeader(L.Tr("相关推荐"), 20));
                        recommendRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                        recommendPanel.Children.Add(new ScrollViewer
                        {
                            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                            Content = recommendRow,
                        });
                    }

                    FrameworkElement ContentLink(string address, string label, Button? control = null, TextBlock? feedback = null)
                    {
                        var button = control ?? ParkKit.TonalButton(label);
                        var status = feedback ?? new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
                        var panel = new StackPanel { Spacing = 4 };
                        panel.Children.Add(button);
                        panel.Children.Add(status);
                        CancellationTokenSource? pending = null;
                        button.Unloaded += (_, _) => pending?.Cancel();
                        button.Click += async (_, _) =>
                        {
                            using var request = new CancellationTokenSource();
                            pending = request;
                            button.IsEnabled = false;
                            status.Visibility = Visibility.Collapsed;
                            try
                            {
                                var target = await AppHost.Instance.Sources.ResolveContentLinkAsync(detail.Item.Source, address, request.Token, ReviewSection);
                                request.Token.ThrowIfCancellationRequested();
                                if (target.Kind == "search") hostWindow.OpenSource(target.Source, link: target.Target, returnView: stageHost);
                                else if (target.Kind == "work")
                                    hostWindow.OpenWork(WorkItem.FromJson(target.Source, new System.Text.Json.Nodes.JsonObject { ["id"] = target.Target, ["title"] = label }), returnView: stageHost);
                                else if (!await Launcher.LaunchUriAsync(new Uri(target.Target))) throw new InvalidOperationException();
                            }
                            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                            catch (Exception) { status.Text = L.Tr("无法打开原站"); status.Visibility = Visibility.Visible; }
                            finally { pending = null; button.IsEnabled = true; }
                        };
                        return panel;
                    }

                    Task<bool> ReviewSection(Uri page, bool replay, CancellationToken token) =>
                        SiteReview.ShowAsync(stageHost, hostWindow, page, replay, token, initialWork.Source);
                    if (detail.HasComments) outer.Children.Add(WorkDetailSection.Create(detail, srcRec?.Manifest, true, callbacks, ReviewSection, (address, label) => ContentLink(address, label)));
                    if (detail.HasRelated) outer.Children.Add(WorkDetailSection.Create(detail, srcRec?.Manifest, false, callbacks, ReviewSection, (address, label) => ContentLink(address, label)));
                    if (recommendRow is not null)
                    {
                        var row = recommendRow;
                        outer.Children.Add(recommendPanel);
                        var detailLifetime = new CancellationTokenSource();
                        scroll.Unloaded += (_, _) => detailLifetime.Cancel();
                        _ = LoadRecommendationsAsync();

                        async Task LoadRecommendationsAsync()
                        {
                            var items = await LoadRelatedWorksAsync(detail, (uri, replay, ct) =>
                                SiteReview.ShowAsync(stageHost, hostWindow, uri, replay, ct, initialWork.Source), detailLifetime.Token);
                            if (detailLifetime.IsCancellationRequested || items.Count == 0) return;
                            stageHost.DispatcherQueue.TryEnqueue(() =>
                            {
                                if (detailLifetime.IsCancellationRequested) return;
                                foreach (var item in items.Take(24))
                                    row.Children.Add(WorkCardBuilder.CreateCard(item, callbacks, width: 162));
                                if (row.Children.Count > 0) recommendPanel.Visibility = Visibility.Visible;
                            });
                        }
                    }
                    scroll.Content = outer;
                    stageHost.Children.Add(scroll);
                });
            }
            catch (Exception)
            {
                stageHost.DispatcherQueue.TryEnqueue(() =>
                {
                    stageHost.Children.Clear();
                    var retry = ParkKit.PrimaryButton(L.Tr("重试"), "\uE72C", () => _ = LoadDetailAsync());
                    stageHost.Children.Add(ParkKit.EmptyState("\uE783", L.Tr("加载失败"), $"{initialWork.Title} · {initialWork.Source}", retry));
                });
            }
        }

        _ = LoadDetailAsync();
        return stageHost;
    }

    internal static void OpenConsumptionView(
        WorkDetail detail,
        string chapterId,
        string chapterTitle,
        int startPage,
        int startPositionSec,
        MainWindow hostWindow)
    {
        if (detail.Item.MediaKind == "novel")
        {
            hostWindow.NavigatePrimary(() => CreateNovelReaderView(detail, chapterId, chapterTitle, hostWindow));
        }
        else if (detail.Item.MediaKind is "video" or "voice")
        {
            if (detail.Item.MediaKind == "voice"
                && (string.IsNullOrEmpty(chapterId) || chapterId == "_")
                && detail.Item.RawJson["voiceRoot"] is System.Text.Json.Nodes.JsonObject voiceRoot
                && voiceRoot["type"]?.GetValue<string>() == "directory")
            {
                var directory = voiceRoot["id"]?.GetValue<string>() ?? detail.Item.Id;
                hostWindow.NavigatePrimary(() => VoiceExplorerView.Create(detail, directory, hostWindow));
                return;
            }

            hostWindow.NavigatePrimary(() => CreateMediaPlayerView(detail, chapterId, chapterTitle, startPositionSec, hostWindow));
        }
        else
        {
            var local = AppHost.Instance.Downloads.Snapshot().FirstOrDefault(task =>
                task.Status == DownloadStatus.Completed && task.Work.Source == detail.Item.Source &&
                task.Work.Id == detail.Item.Id && task.ChapterId == chapterId);
            hostWindow.NavigatePrimary(() => CreateComicReaderView(detail.Item, chapterId, chapterTitle, startPage, hostWindow, local, detail.EffectiveChapters));
        }
    }

    public static FrameworkElement CreateComicReaderView(
        WorkItem item,
        string chapterId,
        string chapterTitle,
        int initialPage,
        MainWindow hostWindow, DownloadTaskItem? offline=null, IReadOnlyList<ChapterInfo>? directory=null)
    {
        var c = ParkTheme.Current;
        var srcManifest = AppHost.Instance.Sources.GetSource(item.Source)?.Manifest;
        var root = new ReaderSurface
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 11, 10, 9)),
            IsTabStop = true,
        };

        var canvasHost = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), IsDoubleTapEnabled = true };
        root.Children.Add(canvasHost);

        var dimLayer = new Border { IsHitTestVisible = false };
        var warmLayer = new Border { IsHitTestVisible = false };
        root.Children.Add(dimLayer);
        root.Children.Add(warmLayer);

        // Floating Acrylic ReaderChrome (never reflows underlying comic image!)
        var pageBadge = new TextBlock
        {
            Text = "…",
            FontFamily = ParkTheme.MonoFont,
            FontSize = 13,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 236, 233, 227)),
            VerticalAlignment = VerticalAlignment.Center,
        };

        bool UseDualPages() => AppSettings.Instance.ReaderDual switch
        {
            "always" => true,
            "landscape" => root.ActualWidth > root.ActualHeight,
            _ => false,
        };
        var lifetime = new CancellationTokenSource();
        var library = AppHost.Instance.Library;
        ReaderPageMode? workMode = null;
        var effectiveMode = AppSettings.Instance.ReaderMode;
        var verticalMode = effectiveMode == ReaderPageMode.Vertical;
        var modeRevision = 0;
        var modeReady = false;
        ComicStrip? strip = null;
        ScrollViewer? pagedViewport = null;
        int? recorded = null;
        var pages = new List<ChapterPage>();
        var widePages = new HashSet<int>();
        bool secondHalf = false;
        var currentIndex = Math.Max(0, initialPage);

        var chromeBar = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(24, 0, 24, 22),
            Padding = new Thickness(18, 10, 18, 10),
            CornerRadius = new CornerRadius(18),
            Background = c.ContainerHigh,
            BorderBrush = c.OutlineVariant,
            BorderThickness = new Thickness(1),
        };

        var chromeStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var prevBtn = ParkKit.TonalButton("←");
        var nextBtn = ParkKit.TonalButton("→");
        var progressButton = new Button { Content = pageBadge, IsEnabled = false };
        var dualBtn = ParkKit.TonalButton(L.Tr("双页并排"), selected: UseDualPages());
        var displayBtn = ParkKit.TonalButton(L.Tr("阅读设置"), "\uE713");
        root.RefreshLabels = () =>
        {
            ToolTipService.SetToolTip(progressButton, L.Tr("阅读进度"));
            ParkKit.SetTonalButtonLabel(dualBtn, L.Tr("双页并排"));
            ParkKit.SetTonalButtonLabel(displayBtn, L.Tr("阅读设置"));
        };
        var fullBtn = ParkKit.TonalButton("F11", "\uE740", onClick: () => NativeWindowHelper.ToggleFullScreen(hostWindow));

        directory ??= ChapterInfo.ReadDirectory(item.RawJson);
        int at = directory?.ToList().FindIndex(ch => ch.Id == chapterId) ?? -1;
        ChapterInfo? previous = at > 0 ? directory![at - 1] : null;
        ChapterInfo? next = at >= 0 && at + 1 < directory!.Count ? directory[at + 1] : null;
        var switchingChapter = false;
        var chapterError = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
        async Task OpenChapter(ChapterInfo? target)
        {
            if (target is null || switchingChapter || !root.IsLoaded) return;
            switchingChapter = true;
            try
            {
                var positions = await library.GetChapterProgressAsync(item.Source, item.Id, lifetime.Token);
                if (!root.IsLoaded || lifetime.IsCancellationRequested) return;
                var saved = positions.GetValueOrDefault(target.Id)?.LastPage ?? 0;
                var local = AppHost.Instance.Downloads.Snapshot().FirstOrDefault(task => task.Status == DownloadStatus.Completed &&
                    task.Work.Source == item.Source && task.Work.Id == item.Id && task.ChapterId == target.Id);
                hostWindow.NavigatePrimary(() => CreateComicReaderView(item, target.Id, target.Title, saved, hostWindow, local, directory), recordHistory: false);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception)
            {
                chapterError.Text = L.Tr("加载失败");
                chapterError.Visibility = Visibility.Visible;
            }
            finally { switchingChapter = false; }
        }
        if (previous is not null || next is not null)
        {
            var chapters = new MenuFlyout();
            foreach (var (label, target) in new[] { ("上一章", previous), ("下一章", next) })
            {
                var entry = new MenuFlyoutItem { Text = L.Tr(label), IsEnabled = target is not null };
                entry.Click += async (_, _) => await OpenChapter(target);
                chapters.Items.Add(entry);
            }
            chromeStack.Children.Add(new DropDownButton { Content = L.Tr("章节"), Flyout = chapters });
        }
        chromeStack.Children.Add(prevBtn);
        ToolTipService.SetToolTip(progressButton, L.Tr("阅读进度"));
        chromeStack.Children.Add(progressButton);
        chromeStack.Children.Add(nextBtn);
        chromeStack.Children.Add(dualBtn);
        chromeStack.Children.Add(displayBtn);
        chromeStack.Children.Add(fullBtn);
        chromeBar.Child = new StackPanel { Children = { chromeStack, chapterError } };
        root.Children.Add(chromeBar);

        var counter = new TextBlock { Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) };
        var counterFrame = new Border
        {
            Child = counter, IsHitTestVisible = false, Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(185, 0, 0, 0)),
        };
        root.Children.Add(counterFrame);
        var prefs = AppSettings.Instance;
        var rotation = new ReaderRotation();
        void SyncDisplayRequest()
        {
            if (!rotation.Update(root.IsLoaded && hostWindow.IsActiveWindow, prefs.ReaderOrientation))
            {
                chapterError.Text = L.Tr("当前窗口的方向由系统管理");
                chapterError.Visibility = chromeBar.Visibility = Visibility.Visible;
            }
            if (root.IsLoaded && hostWindow.IsActiveWindow && prefs.KeepScreenOn)
            {
                root.DisplayRequest ??= ReadingDisplayRequest.Acquire(L.Tr("阅读时保持屏幕常亮"));
                return;
            }
            root.DisplayRequest?.Dispose();
            root.DisplayRequest = null;
        }
        void WindowActivity(object sender, WindowActivatedEventArgs args) => SyncDisplayRequest();
        void ApplyAppearance()
        {
            var background = prefs.ReaderBackground switch { "white" => (byte)255, "gray" => (byte)48, _ => (byte)0 };
            root.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, background, background, background));
            dimLayer.Background = new SolidColorBrush(Windows.UI.Color.FromArgb((byte)Math.Round(prefs.ReaderDim * 255), 0, 0, 0));
            warmLayer.Background = new SolidColorBrush(Windows.UI.Color.FromArgb((byte)Math.Round(prefs.ReaderWarm * 255), 255, 152, 0));
            counterFrame.Visibility = prefs.ReaderShowPageNumber && chromeBar.Visibility == Visibility.Collapsed
                ? Visibility.Visible : Visibility.Collapsed;
        }
        void ApplyMode()
        {
            var mode = workMode ?? prefs.ReaderMode;
            if (mode == effectiveMode) return;
            effectiveMode = mode;
            secondHalf = false;
            verticalMode = mode == ReaderPageMode.Vertical;
            strip = null;
            RenderCurrentSpread();
        }
        async Task RefreshMode()
        {
            var revision = ++modeRevision;
            var mode = await library.ReadWorkReaderModeAsync(item);
            if (revision != modeRevision) return;
            workMode = mode;
            modeReady = true;
            ApplyMode();
        }
        void WorkModeChanged(string uid)
        {
            if (uid == item.Uid) root.DispatcherQueue.TryEnqueue(async () =>
            {
                try { await RefreshMode(); }
                catch (Exception) { modeReady = false; }
            });
        }
        void DisplaySettingChanged(SettingsDomain domain, string key)
        {
            if (domain == SettingsDomain.Reader && key is "keepScreenOn" or "readerOrientation") root.DispatcherQueue.TryEnqueue(SyncDisplayRequest);
            if (domain == SettingsDomain.Reader && key is "readerDual" or "readerCoverSingle")
                root.DispatcherQueue.TryEnqueue(() => { secondHalf = false; if (!verticalMode) RenderCurrentSpread(); });
            if (domain == SettingsDomain.Reader && key == "readerSplitWide")
                root.DispatcherQueue.TryEnqueue(() => { secondHalf = false; RenderCurrentSpread(); });
            if (domain == SettingsDomain.Reader && key is "readerGrayscale" or "readerInvert" or "readerGap" or "readerCrop")
                root.DispatcherQueue.TryEnqueue(() => { strip = null; RenderCurrentSpread(); });
            if (domain == SettingsDomain.Reader && key == "readerMode")
                root.DispatcherQueue.TryEnqueue(ApplyMode);
            if (domain == SettingsDomain.Reader && key is "readerBackground" or "readerDim" or "readerWarm" or "readerShowPageNumber")
                root.DispatcherQueue.TryEnqueue(ApplyAppearance);
        }
        root.Loaded += (_, _) =>
        {
            prefs.Changed += DisplaySettingChanged;
            library.ReaderModeChanged += WorkModeChanged;
            hostWindow.Activated += WindowActivity;
            SyncDisplayRequest();
            ApplyAppearance();
        };
        root.Unloaded += (_, _) =>
        {
            prefs.Changed -= DisplaySettingChanged;
            library.ReaderModeChanged -= WorkModeChanged;
            modeRevision++;
        };
        var displayFlyout = new Flyout();
        displayFlyout.Opening += (_, _) =>
        {
            var fields = new StackPanel { Spacing = 10, MinWidth = 220 };
            var modes = new ComboBox { Header = L.Tr("阅读模式（仅本作）"), IsEnabled = modeReady };
            foreach (var label in new[] { "上下滚动（条漫）", "左右翻页（从左到右）", "左右翻页（日漫，从右到左）" })
                modes.Items.Add(L.Tr(label));
            modes.SelectedIndex = (int)(workMode ?? prefs.ReaderMode);
            var promote = new Button { Content = L.Tr("设为默认"), IsEnabled = workMode.HasValue && workMode != prefs.ReaderMode };
            var follow = new Button { Content = L.Tr("跟随默认"), IsEnabled = workMode.HasValue };
            var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            async Task SaveMode(ReaderPageMode? selected)
            {
                modes.IsEnabled = promote.IsEnabled = follow.IsEnabled = false;
                try
                {
                    await library.SetWorkReaderModeAsync(item, selected);
                    await RefreshMode();
                    displayFlyout.Hide();
                }
                catch (Exception)
                {
                    feedback.Text = L.Tr("保存失败，请重试");
                    feedback.Visibility = Visibility.Visible;
                    modes.IsEnabled = true;
                    promote.IsEnabled = workMode.HasValue && workMode != prefs.ReaderMode;
                    follow.IsEnabled = workMode.HasValue;
                }
            }
            modes.SelectionChanged += async (_, _) =>
            {
                if (modes.SelectedIndex >= 0) await SaveMode((ReaderPageMode)modes.SelectedIndex);
            };
            promote.Click += async (_, _) =>
            {
                if (workMode is not { } mode) return;
                try
                {
                    prefs.ReaderMode = mode;
                    await prefs.FlushAsync();
                    displayFlyout.Hide();
                }
                catch (Exception)
                {
                    feedback.Text = L.Tr("保存失败，请重试");
                    feedback.Visibility = Visibility.Visible;
                }
            };
            follow.Click += async (_, _) => await SaveMode(null);
            fields.Children.Add(modes);
            fields.Children.Add(promote);
            fields.Children.Add(follow);
            fields.Children.Add(feedback);
            if (!verticalMode)
            {
                var policies = new[] { "off", "landscape", "always" };
                var spreads = new ComboBox { Header = L.Tr("双页显示") };
                foreach (var label in new[] { "关闭", "横屏时", "总是" }) spreads.Items.Add(L.Tr(label));
                spreads.SelectedIndex = Array.IndexOf(policies, prefs.ReaderDual);
                var cover = new CheckBox { Content = L.Tr("首页单独显示"), IsChecked = prefs.ReaderCoverSingle, IsEnabled = prefs.ReaderDual != "off" };
                spreads.SelectionChanged += (_, _) =>
                {
                    if (spreads.SelectedIndex < 0) return;
                    prefs.ReaderDual = policies[spreads.SelectedIndex];
                    cover.IsEnabled = prefs.ReaderDual != "off";
                };
                cover.Click += (_, _) => prefs.ReaderCoverSingle = cover.IsChecked == true;
                fields.Children.Add(spreads);
                fields.Children.Add(cover);
            }
            var background = new ComboBox { Header = L.Tr("背景颜色") };
            foreach (var label in new[] { "黑", "灰", "白" }) background.Items.Add(L.Tr(label));
            background.SelectedIndex = prefs.ReaderBackground switch { "gray" => 1, "white" => 2, _ => 0 };
            background.SelectionChanged += (_, _) => prefs.ReaderBackground = background.SelectedIndex switch { 1 => "gray", 2 => "white", _ => "black" };
            fields.Children.Add(background);
            void AddSlider(string label, double value, double maximum, Action<double> save, double step = 0.05)
            {
                var slider = new Slider { Header = L.Tr(label), Minimum = 0, Maximum = maximum, StepFrequency = step, Value = value };
                slider.ValueChanged += (_, e) => save(e.NewValue);
                fields.Children.Add(slider);
            }
            CheckBox AddToggle(string label, bool initial, Action<bool> save)
            {
                var toggle = new CheckBox { Content = L.Tr(label), IsChecked = initial };
                toggle.Click += (_, _) => save(toggle.IsChecked == true);
                fields.Children.Add(toggle);
                return toggle;
            }
            AddToggle("翻页动画", prefs.ReaderAnimate, value => prefs.ReaderAnimate = value);
            AddToggle("阅读时保持屏幕常亮", prefs.KeepScreenOn, value => prefs.KeepScreenOn = value);
            if (ReaderRotation.Available)
            {
                var orientation = new ComboBox { Header = L.Tr("屏幕方向"), HorizontalAlignment = HorizontalAlignment.Stretch };
                foreach (var label in new[] { "跟随系统", "竖屏", "横屏" }) orientation.Items.Add(L.Tr(label));
                orientation.SelectedIndex = prefs.ReaderOrientation switch { "portrait" => 1, "landscape" => 2, _ => 0 };
                orientation.SelectionChanged += (_, _) => prefs.ReaderOrientation = orientation.SelectedIndex switch
                    { 1 => "portrait", 2 => "landscape", _ => "auto" };
                fields.Children.Add(orientation);
            }
            AddSlider("页间距", prefs.ReaderGap, 32, value => prefs.ReaderGap = value, 1);
            AddToggle("裁剪白边", prefs.ReaderCrop, value => prefs.ReaderCrop = value);
            AddToggle("拆分宽页", prefs.ReaderSplitWide, value => prefs.ReaderSplitWide = value);
            var tap = AddToggle("点击翻页", prefs.TapToPage, value => prefs.TapToPage = value);
            var zones = new ComboBox { Header = L.Tr("点击区域"), IsEnabled = prefs.TapToPage };
            foreach (var label in new[] { "自动（随阅读模式）", "左右分区", "L 形", "Kindle 式", "边缘", "已关闭" })
                zones.Items.Add(L.Tr(label));
            zones.SelectedIndex = prefs.ReaderTapLayout;
            zones.SelectionChanged += (_, _) => { if (zones.SelectedIndex >= 0) prefs.ReaderTapLayout = zones.SelectedIndex; };
            fields.Children.Add(zones);
            var invertH = AddToggle("左右反转点击区域", prefs.ReaderTapInvertH, value => prefs.ReaderTapInvertH = value);
            var invertV = AddToggle("上下反转点击区域", prefs.ReaderTapInvertV, value => prefs.ReaderTapInvertV = value);
            invertH.IsEnabled = invertV.IsEnabled = prefs.TapToPage;
            tap.Click += (_, _) => zones.IsEnabled = invertH.IsEnabled = invertV.IsEnabled = prefs.TapToPage;
            AddSlider("调暗", prefs.ReaderDim, 0.75, value => prefs.ReaderDim = value);
            AddSlider("护眼（暖色）", prefs.ReaderWarm, 0.6, value => prefs.ReaderWarm = value);
            var numbers = new CheckBox { Content = L.Tr("显示页码"), IsChecked = prefs.ReaderShowPageNumber };
            numbers.Click += (_, _) => prefs.ReaderShowPageNumber = numbers.IsChecked == true;
            fields.Children.Add(numbers);
            var grayscale = new CheckBox { Content = L.Tr("灰度"), IsChecked = prefs.ReaderGrayscale };
            grayscale.Click += (_, _) => prefs.ReaderGrayscale = grayscale.IsChecked == true;
            fields.Children.Add(grayscale);
            var invert = new CheckBox { Content = L.Tr("反色"), IsChecked = prefs.ReaderInvert };
            invert.Click += (_, _) => prefs.ReaderInvert = invert.IsChecked == true;
            fields.Children.Add(invert);
            var reset = new Button { Content = L.Tr("重置滤镜") };
            reset.Click += (_, _) =>
            {
                prefs.ReaderDim = prefs.ReaderWarm = 0;
                prefs.ReaderGrayscale = prefs.ReaderInvert = false;
                displayFlyout.Hide();
            };
            fields.Children.Add(reset);
            displayFlyout.Content = new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(180, root.ActualHeight - 100) };
        };
        displayBtn.Flyout = displayFlyout;

        root.Unloaded+=(_,_)=>{
            lifetime.Cancel();
            hostWindow.Activated -= WindowActivity;
            rotation.Release();
            root.DisplayRequest?.Dispose();
            root.DisplayRequest = null;
        };
        async Task ShowImageAsync(ChapterPage page,Image target,TextBlock error)
        {
            try
            {
                bool? rightHalf = !verticalMode && !UseDualPages() && prefs.ReaderSplitWide
                    ? (effectiveMode == ReaderPageMode.RightToLeft) != secondHalf : null;
                using var stream = await OpenPageStreamAsync(page);
                var image = await ComicPageColors.DecodeAsync(stream, prefs.ReaderGrayscale, prefs.ReaderInvert, prefs.ReaderCrop, lifetime.Token,
                    rightHalf, wide => { if (wide) widePages.Add(page.Index); else widePages.Remove(page.Index); });
                if(!lifetime.IsCancellationRequested) target.Source=image;
            }
            catch(OperationCanceledException) when(lifetime.IsCancellationRequested) { }
            catch(Exception) when (!lifetime.IsCancellationRequested) { error.Text=L.Tr(offline is null ? "加载失败" : "离线文件不可用，请检查存储位置后重试"); }
            catch(Exception) when (lifetime.IsCancellationRequested) { }
        }

        async Task<IRandomAccessStream> OpenPageStreamAsync(ChapterPage page)
        {
            if (offline is not null)
            {
                return await Task.Run(() =>
                {
                    // 下载按内容嗅探保存真实扩展名（.webp/.jpg 等），旧版才固定存成 .img；
                    // 离线阅读必须按序号匹配任意图片扩展名，不能只认 .img。
                    var dir = offline.DirectoryPath;
                    var path = Directory.Exists(dir)
                        ? Directory.EnumerateFiles(dir, $"{page.Index:D4}.*")
                            .FirstOrDefault(p => !p.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        : null;
                    if (path is null) throw new FileNotFoundException(null, Path.Combine(dir, $"{page.Index:D4}.img"));
                    if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                    return File.OpenRead(path).AsRandomAccessStream();
                }, lifetime.Token);
            }
            var (pageUrl, pageHeaders) = await AppHost.Instance.Sources.ResolvePageImageAsync(item.Source, item.Id, chapterId, page, lifetime.Token);
            var bytes = await AppHost.Instance.Images.FetchImageBytesAsync(srcManifest, pageUrl, pageHeaders, lifetime.Token);
            if (page.Transform is { Type: "unscramble-strips", Segments: > 1 })
                bytes = await UnscramblePageAsync(bytes, page.Transform.Segments, lifetime.Token);
            return new MemoryStream(bytes, writable: false).AsRandomAccessStream();
        }

        static async Task<byte[]> UnscramblePageAsync(byte[] encoded, int segments, CancellationToken ct)
        {
            using var input = new InMemoryRandomAccessStream();
            await input.WriteAsync(encoded.AsBuffer());
            input.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(input).AsTask(ct);
            var width = (int)decoder.PixelWidth;
            var height = (int)decoder.PixelHeight;
            if (width <= 0 || height <= 0 || (long)width * height * 4 > 64_000_000L) return encoded;
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask(ct);
            var pixels = new byte[width * height * 4];
            bitmap.CopyToBuffer(pixels.AsBuffer());
            var reassembled = Park.Engine.Images.ImagePipeline.UnscrambleBgraStrips(pixels, width, height, segments);
            using var resultBitmap = SoftwareBitmap.CreateCopyFromBuffer(reassembled.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output).AsTask(ct);
            encoder.SetSoftwareBitmap(resultBitmap);
            await encoder.FlushAsync().AsTask(ct);
            output.Seek(0);
            var result = new byte[(int)output.Size];
            await output.ReadAsync(result.AsBuffer(), (uint)result.Length, InputStreamOptions.None);
            return result;
        }

        MenuFlyout PageMenu(ChapterPage page) => ComicPageMenu.Create(page, hostWindow, OpenPageStreamAsync, lifetime.Token, message =>
        {
            chapterError.Text = message;
            chapterError.Visibility = chromeBar.Visibility = Visibility.Visible;
            ApplyAppearance();
        });

        Grid PageView(ChapterPage page)
        {
            var panel = new Grid { ContextFlyout = PageMenu(page) };
            var image = new Image { Stretch = Stretch.Uniform };
            var error = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(image);
            panel.Children.Add(error);
            _ = ShowImageAsync(page, image, error);
            return panel;
        }

        void RecordPage(int index)
        {
            currentIndex=Math.Clamp(index,0,pages.Count-1);
            counter.Text = pageBadge.Text = $"{currentIndex+1} / {pages.Count}";
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(progressButton, $"{L.Tr("阅读进度")} {pageBadge.Text}");
            if(recorded==currentIndex)return;
            recorded=currentIndex;
            _=AppHost.Instance.Library.RecordReadingProgressAsync(item,chapterId,chapterTitle,currentIndex,pages.Count,currentIndex==pages.Count-1);
        }
        int SpreadStart(int index)
        {
            if (!UseDualPages()) return index;
            int firstPair = prefs.ReaderCoverSingle ? 1 : 0;
            return index < firstPair ? index : firstPair + (index - firstPair) / 2 * 2;
        }
        void RenderCurrentSpread(bool animate = false)
        {
            dualBtn.IsEnabled = !verticalMode;
            if(pages.Count==0)return;
            RecordPage(currentIndex);
            if(verticalMode)
            {
                pagedViewport = null;
                if(strip==null){
                    strip=new ComicStrip(pages,currentIndex,ShowImageAsync,RecordPage,PageMenu);
                    if (next is not null) strip.Footer = ParkKit.TonalButton(L.Tr("下一章"), onClick: async () => await OpenChapter(next));
                    canvasHost.Children.Clear();
                    canvasHost.Children.Add(strip);
                } else strip.MoveTo(currentIndex);
                return;
            }
            canvasHost.Children.Clear();
            var start = SpreadStart(currentIndex);
            var dualMode = UseDualPages();
            var showSingleCover = dualMode && AppSettings.Instance.ReaderCoverSingle && start == 0;
            Grid pageContent;
            if (!dualMode || showSingleCover || start + 1 >= pages.Count)
            {
                pageContent = PageView(pages[start]);
            }
            else
            {
                var spreadGrid = new Grid { ColumnSpacing = prefs.ReaderGap, HorizontalAlignment = HorizontalAlignment.Center };
                spreadGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                spreadGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var rtl = effectiveMode == ReaderPageMode.RightToLeft;
                var leftPage = rtl ? pages[start + 1] : pages[start];
                var rightPage = rtl ? pages[start] : pages[start + 1];

                var leftImg = PageView(leftPage);
                var rightImg = PageView(rightPage);
                Grid.SetColumn(leftImg, 0);
                Grid.SetColumn(rightImg, 1);
                spreadGrid.Children.Add(leftImg);
                spreadGrid.Children.Add(rightImg);
                pageContent = spreadGrid;
            }
            var viewport = new ScrollViewer { Content = pageContent, ZoomMode = ZoomMode.Enabled, MinZoomFactor = 1,
                MaxZoomFactor = 4, HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
            viewport.SizeChanged += (_, size) =>
            {
                pageContent.Width = size.NewSize.Width;
                pageContent.Height = size.NewSize.Height;
            };
            pagedViewport = viewport;
            canvasHost.Children.Add(viewport);
            if (animate && prefs.ReaderAnimate && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            {
                var fade = new DoubleAnimation { From = 0.35, To = 1, Duration = TimeSpan.FromMilliseconds(160) };
                Storyboard.SetTarget(fade, viewport);
                Storyboard.SetTargetProperty(fade, "Opacity");
                var transition = new Storyboard();
                transition.Children.Add(fade);
                transition.Begin();
            }
            WarmAdjacentAsync(currentIndex);
        }

        // 预取下一页(们)的图片字节进磁盘缓存，翻页即时显示；纯 best-effort，失败静默。
        void WarmAdjacentAsync(int fromIndex)
        {
            if (offline is not null) return;
            var n = pages.Count;
            for (var i = 1; i <= 3 && fromIndex + i < n; i++)
                _ = WarmPageAsync(pages[fromIndex + i]);
        }

        async Task WarmPageAsync(ChapterPage pg)
        {
            try
            {
                var (pageUrl, pageHeaders) = await AppHost.Instance.Sources.ResolvePageImageAsync(item.Source, item.Id, chapterId, pg, lifetime.Token);
                await AppHost.Instance.Images.FetchImageBytesAsync(srcManifest, pageUrl, pageHeaders, lifetime.Token);
            }
            catch { /* prefetch is best-effort */ }
        }

        var progressFlyout = new Flyout();
        progressFlyout.Opening += (_, _) =>
        {
            var slider = new Slider
            {
                Header = L.Tr("阅读进度"), Minimum = 1, Maximum = pages.Count,
                StepFrequency = 1, SmallChange = 1, LargeChange = 1,
                Width = 220, Value = currentIndex + 1,
            };
            slider.ValueChanged += (_, change) =>
            {
                var index = (int)Math.Round(change.NewValue) - 1;
                if (index == currentIndex) return;
                secondHalf = false;
                currentIndex = index;
                RenderCurrentSpread();
            };
            progressFlyout.Content = slider;
        };
        progressButton.Flyout = progressFlyout;

        void StepPages(int delta)
        {
            if (pages.Count == 0) return;
            if (!verticalMode && !UseDualPages() && prefs.ReaderSplitWide && widePages.Contains(pages[currentIndex].Index) &&
                secondHalf == (delta < 0))
            {
                secondHalf = !secondHalf;
                RenderCurrentSpread(animate: true);
                return;
            }
            int target = currentIndex + delta;
            if (!verticalMode && UseDualPages())
            {
                int start = SpreadStart(currentIndex);
                int stride = prefs.ReaderCoverSingle && start == 0 ? 1 : 2;
                target = delta > 0 ? start + stride : SpreadStart(Math.Max(0, start - 1));
            }
            if (target >= pages.Count) { _ = OpenChapter(next); return; }
            if (target < 0) { _ = OpenChapter(previous); return; }
            secondHalf = delta < 0;
            currentIndex = target;
            RenderCurrentSpread(animate: true);
        }

        prevBtn.Click += (_, _) => StepPages(-1);
        nextBtn.Click += (_, _) => StepPages(1);
        dualBtn.Click += (_, _) => prefs.ReaderDual = UseDualPages() ? "off" : "always";
        root.SizeChanged += (_, e) =>
        {
            if (verticalMode || prefs.ReaderDual != "landscape") return;
            if ((e.PreviousSize.Width > e.PreviousSize.Height) != (e.NewSize.Width > e.NewSize.Height))
                RenderCurrentSpread();
        };

        root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.PageDown or VirtualKey.PageUp)
            {
                var direction = e.Key == VirtualKey.PageDown ? 1 : -1;
                if (verticalMode) strip?.ScrollViewport(direction);
                else StepPages(direction);
            }
            else if (e.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.A or VirtualKey.D)
            {
                var right = e.Key is VirtualKey.Right or VirtualKey.D;
                var rtl = effectiveMode == ReaderPageMode.RightToLeft;
                StepPages(right == rtl ? -1 : 1);
            }
            else if (e.Key == VirtualKey.Space && e.OriginalSource is not Button) StepPages(1);
            else if (e.Key == VirtualKey.F11) NativeWindowHelper.ToggleFullScreen(hostWindow);
            else return;
            e.Handled = true;
        };

        var singleTap = root.DispatcherQueue.CreateTimer();
        singleTap.IsRepeating = false;
        singleTap.Interval = TimeSpan.FromMilliseconds(NativeWindowHelper.GetDoubleClickTime());
        Windows.Foundation.Point tapPoint = default;
        void HandleTap()
        {
            if (!root.IsLoaded) return;
            int delta = 0;
            if (chromeBar.Visibility == Visibility.Collapsed && prefs.TapToPage && canvasHost.ActualWidth > 0 && canvasHost.ActualHeight > 0)
                delta = ReaderTapDelta(tapPoint.X / canvasHost.ActualWidth, tapPoint.Y / canvasHost.ActualHeight,
                    prefs.ReaderTapLayout, verticalMode, (effectiveMode == ReaderPageMode.RightToLeft) != prefs.ReaderTapInvertH, prefs.ReaderTapInvertV);
            if (delta == 0)
            {
                chromeBar.Visibility = chromeBar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                ApplyAppearance();
            }
            else StepPages(delta);
        }
        singleTap.Tick += (_, _) => HandleTap();
        root.Unloaded += (_, _) => singleTap.Stop();
        bool IsCanvasGesture(object source)
        {
            for (var element = source as DependencyObject; element != null && element != canvasHost; element = VisualTreeHelper.GetParent(element))
                if (element is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or Microsoft.UI.Xaml.Controls.Primitives.ScrollBar) return false;
            return true;
        }
        canvasHost.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) =>
        {
            if (!IsCanvasGesture(e.OriginalSource)) return;
            tapPoint = e.GetPosition(canvasHost);
            if (pagedViewport is null) HandleTap();
            else { singleTap.Stop(); singleTap.Start(); }
            e.Handled = true;
        }), true);
        canvasHost.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler((_, e) =>
        {
            if (pagedViewport is not { } viewport || !IsCanvasGesture(e.OriginalSource)) return;
            singleTap.Stop();
            var point = e.GetPosition(viewport);
            var zoom = viewport.ZoomFactor > 1.01f ? 1f : 2f;
            double scale = zoom / viewport.ZoomFactor;
            viewport.ChangeView((viewport.HorizontalOffset + point.X) * scale - point.X,
                (viewport.VerticalOffset + point.Y) * scale - point.Y, zoom, true);
            e.Handled = true;
        }), true);

        _ = Task.Run(async () =>
        {
            try
            {
                var initialMode = await library.ReadWorkReaderModeAsync(item, lifetime.Token);
                IReadOnlyList<ChapterPage> loaded;
                if(offline!=null)
                {
                    var manifest=Path.Combine(offline.DirectoryPath,"pages.json");
                    if(File.GetAttributes(manifest).HasFlag(FileAttributes.ReparsePoint))throw new IOException();
                    using var pagesFile=File.OpenRead(manifest);
                    using var doc=await System.Text.Json.JsonDocument.ParseAsync(pagesFile,cancellationToken:lifetime.Token);
                    var count=doc.RootElement.GetProperty("count").GetInt32();
                    if(!doc.RootElement.GetProperty("completed").GetBoolean() || count<=0 || count>100000)throw new InvalidDataException();
                    loaded=Enumerable.Range(0,count).Select(i=>new ChapterPage(i,null,null,null,[],null,null,null)).ToList();
                }
                else loaded=await AppHost.Instance.Sources.FetchChapterPagesAsync(item.Source,item.Id,chapterId,lifetime.Token);
                root.DispatcherQueue.TryEnqueue(() =>
                {
                    if(lifetime.IsCancellationRequested)return;
                    if (!modeReady) workMode = initialMode;
                    modeReady = true;
                    effectiveMode = workMode ?? prefs.ReaderMode;
                    verticalMode = effectiveMode == ReaderPageMode.Vertical;
                    pages.AddRange(loaded);
                    progressButton.IsEnabled = pages.Count > 1;
                    RenderCurrentSpread();
                    root.Focus(FocusState.Programmatic);
                });
            }
            catch (Exception)
            {
                root.DispatcherQueue.TryEnqueue(() =>
                {
                    if(!lifetime.IsCancellationRequested) canvasHost.Children.Add(ParkKit.EmptyState("\uE783",L.Tr(offline==null?"加载失败":"离线文件不可用，请检查存储位置后重试"),item.Title));
                });
            }
        });

        return root;
    }

    private static int ReaderTapDelta(double x, double y, int layout, bool vertical, bool mirrorX, bool mirrorY)
    {
        if (mirrorX) x = 1 - x;
        if (mirrorY) y = 1 - y;
        if (layout == 0) layout = vertical ? 2 : 1;
        const double third = 1.0 / 3;
        bool middleX = x >= third && x <= 2 * third;
        bool middleY = y >= third && y <= 2 * third;
        return layout switch
        {
            1 => middleX ? 0 : x < third ? -1 : 1,
            2 when middleX && middleY => 0,
            2 => y < third || (x < third && y <= 2 * third) ? -1 : 1,
            3 => y < third ? 0 : x < third ? -1 : 1,
            4 => !middleX ? 1 : y > 2 * third ? -1 : 0,
            _ => 0,
        };
    }

    public static FrameworkElement CreateNovelReaderView(
        WorkDetail detail,
        string chapterId,
        string chapterTitle,
        MainWindow hostWindow)
    {
        var c = ParkTheme.Current;
        var twoCol = AppSettings.Instance.NovelTwoColumn;
        SpeechSynthesizer? synth = null;
        var ttsAudioHost = new MediaPlayerElement { Width = 0, Height = 0 };
        var speechAudio = new DesktopAudio(ttsAudioHost, hostWindow);

        var outer = new ReaderSurface { Padding = new Thickness(28, 16, 28, 20), RowSpacing = 14 };
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var colToggle = ParkKit.TonalButton(twoCol ? L.Tr("双栏书页") : L.Tr("单栏限宽"), "\uE8FD");
        var ttsBtn = ParkKit.TonalButton(L.Tr("朗读本章"), "\uE767");
        outer.RefreshLabels = () =>
        {
            ParkKit.SetTonalButtonLabel(colToggle, L.Tr(twoCol ? "双栏书页" : "单栏限宽"));
            ParkKit.SetTonalButtonLabel(ttsBtn, L.Tr("朗读本章"));
        };
        toolbar.Children.Add(ParkKit.PageHeader(chapterTitle, 20));
        toolbar.Children.Add(colToggle);
        toolbar.Children.Add(ttsBtn);
        toolbar.Children.Add(ttsAudioHost);
        outer.Children.Add(toolbar);

        var bodyHost = new Border
        {
            Background = c.Card,
            BorderBrush = c.OutlineVariant,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(32, 26, 32, 26),
        };
        Grid.SetRow(bodyHost, 1);
        outer.Children.Add(bodyHost);

        TextChapterData? loadedText = null;

        int sourceOffset = 0;
        void RenderNovel()
        {
            if (loadedText is null) return;
            var length = loadedText.FullText.Length;
            bodyHost.Child = new NovelTextView(loadedText, twoCol, sourceOffset, updated =>
            {
                sourceOffset = updated;
                _ = AppHost.Instance.Library.RecordReadingProgressAsync(
                    detail.Item, chapterId, chapterTitle, updated, length + 1, updated == length);
            });
        }

        colToggle.Click += (_, _) =>
        {
            twoCol = !twoCol;
            AppSettings.Instance.NovelTwoColumn = twoCol;
            ParkKit.SetTonalButtonLabel(colToggle, L.Tr(twoCol ? "双栏书页" : "单栏限宽"));
            RenderNovel();
        };

        ttsBtn.Click += async (_, _) =>
        {
            if (loadedText is null) return;
            if (synth is not null)
            {
                ttsAudioHost.MediaPlayer?.Pause();
                synth.Dispose();
                synth = null;
                return;
            }
            try
            {
                var current = synth = new SpeechSynthesizer();
                var textSample = loadedText.FullText.Length > 4000 ? loadedText.FullText[..4000] : loadedText.FullText;
                var speechStream = await synth.SynthesizeTextToStreamAsync(textSample);
                if (synth != current || hostWindow.IsGated) { speechStream.Dispose(); return; }
                speechAudio.Player.Source = MediaSource.CreateFromStream(speechStream, speechStream.ContentType);
                speechAudio.Play();
            }
            catch { /* TTS voice unavailable on stripped OS */ }
        };

        var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        outer.Unloaded += (_, _) =>
        {
            lifetime.Cancel();
            synth?.Dispose();
            synth = null;
            speechAudio.Dispose();
        };

        _ = LoadNovel();
        async Task LoadNovel()
        {
            try
            {
                var host = AppHost.Instance;
                var data = await host.Sources.FetchNovelChapterAsync(detail.Item.Source, detail.Item.Id, chapterId, token);
                var positions = await host.Library.GetChapterProgressAsync(detail.Item.Source, detail.Item.Id, token);
                token.ThrowIfCancellationRequested();
                if (positions.TryGetValue(chapterId, out var existing) && (existing.ProgressUpdatedAt != null || existing.PageCount > 0))
                    sourceOffset = Math.Clamp(existing.LastPage, 0, data.FullText.Length);
                else
                    await host.Library.RecordReadingProgressAsync(detail.Item, chapterId, chapterTitle, 0, data.FullText.Length + 1, false, token);
                token.ThrowIfCancellationRequested();
                loadedText = data;
                RenderNovel();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested) bodyHost.Child = ParkKit.EmptyState("\uE783", ex.Message, chapterTitle);
            }
        }

        return outer;
    }

    /// <summary>
    /// 相关推荐数据：优先详情自带的相关作品；没有时用第一个标签搜索同源同类作品。
    /// </summary>
    private static async Task<IReadOnlyList<WorkItem>> LoadRelatedWorksAsync(
        WorkDetail detail,
        Func<Uri, bool, CancellationToken, Task<bool>>? review,
        CancellationToken token)
    {
        var blocker = AppHost.Instance.CurrentBlockEngine;
        var items = detail.Related.Where(work => !blocker.IsBlocked(work)).ToList();
        if (items.Count > 0) return items;
        if (AppHost.Instance.Sources.GetSource(detail.Item.Source)?.Manifest.Capabilities.Search != true) return items;
        var tag = detail.TagGroups.SelectMany(group => group.Tags)
            .FirstOrDefault(tag => !string.IsNullOrWhiteSpace(tag.Keyword) || tag.Filters?.Count > 0);
        if (tag is null) return items;
        try
        {
            var page = await AppHost.Instance.Sources.SearchSourceAsync(detail.Item.Source, tag.Keyword ?? "", 1, null,
                tag.Filters, token, review is null ? null : (uri, replay, ct) => review(uri, replay, ct));
            return page.Items
                .Where(work => !(work.Source == detail.Item.Source && work.Id == detail.Item.Id) && !blocker.IsBlocked(work))
                .ToList();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return items; }
        catch (Exception error)
        {
            Park.Core.Diagnostics.AppLog.Instance.Error(error, site: detail.Item.Source, action: "search");
            return items;
        }
    }

    public static FrameworkElement CreateMediaPlayerView(
        WorkDetail detail,
        string episodeId,
        string episodeTitle,
        int startPositionSec,
        MainWindow hostWindow, bool offline = false)
    {
        var c = ParkTheme.Current;
        var rootGrid = new ReaderSurface { ColumnSpacing = 18, Padding = new Thickness(20, 14, 20, 20), IsTabStop = true };
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });

        var leftScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var leftStack = new StackPanel { Spacing = 14 };
        var stageCol = new Grid { RowSpacing = 12 };
        stageCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        stageCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var playerElement = new MediaPlayerElement
        {
            AreTransportControlsEnabled = true,
            AutoPlay = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        var audio = new DesktopAudio(playerElement, hostWindow);
        var settings = AppSettings.Instance;
        audio.Player.Volume = settings.PlayerVolume;
        audio.Player.IsMuted = settings.PlayerMuted;
        var videoFrame = new Border
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0)),
            CornerRadius = new CornerRadius(12),
            Child = playerElement,
        };
        stageCol.Children.Add(videoFrame);

        var controlsBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        controlsBar.Children.Add(ParkKit.PageHeader($"{detail.Item.Title} · {episodeTitle}", 18));

        var pipBtn = ParkKit.TonalButton(L.Tr("置顶画中画"), "\uE8A7", onClick: () => hostWindow.TogglePlayerOverlay(videoFrame));
        var theaterBtn = ParkKit.TonalButton(L.Tr("剧场宽屏"), "\uE740", onClick: () =>
        {
            rootGrid.ColumnDefinitions[1].Width = rootGrid.ColumnDefinitions[1].Width.Value > 0
                ? new GridLength(0)
                : new GridLength(280);
        });
        controlsBar.Children.Add(pipBtn);
        controlsBar.Children.Add(theaterBtn);
        Grid.SetRow(controlsBar, 1);
        stageCol.Children.Add(controlsBar);

        var uploadedDate = WorkCardBuilder.FormatUploadedDate(detail.Item.Uploaded);
        TextBlock? uploadedMeta = null;
        if (uploadedDate is not null)
        {
            stageCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            uploadedMeta = new TextBlock
            {
                Text = $"{L.Tr("上传日期")}  {uploadedDate}",
                FontFamily = ParkTheme.SansFont,
                FontSize = 12.5,
                Foreground = c.OnSurfaceVariant,
                TextWrapping = TextWrapping.Wrap,
            };
            Grid.SetRow(uploadedMeta, 2);
            stageCol.Children.Add(uploadedMeta);
        }
        leftStack.Children.Add(stageCol);
        leftScroll.Content = leftStack;
        leftScroll.SizeChanged += (_, _) =>
        {
            if (leftScroll.ActualHeight > 0)
                stageCol.Height = Math.Max(320, leftScroll.ActualHeight - 2);
        };
        rootGrid.Children.Add(leftScroll);

        // 播放页下方：署名信息、标签（点击即按该标签筛选）与相关推荐
        var callbacks = hostWindow.CreateCallbacks();
        var sourceRecord = AppHost.Instance.Sources.GetSource(detail.Item.Source);
        var playerCredits = new StackPanel { Spacing = 8 };
        playerCredits.Children.Add(ParkKit.PageHeader(L.Tr("署名信息"), 20));
        AddCreditRow(playerCredits, L.Tr("作者"), detail.Item.Authors);
        IReadOnlyList<string> playerUploaders = string.IsNullOrWhiteSpace(detail.Item.Uploader)
            ? Array.Empty<string>() : new[] { detail.Item.Uploader! };
        AddCreditRow(playerCredits, L.Tr("上传者"), playerUploaders);
        AddCreditRow(playerCredits, L.Tr("角色"), detail.Item.Characters);
        if (detail.Item.Franchise.Count > 0)
            AddCreditRow(playerCredits, L.Tr("作品系列"), detail.Item.Franchise);
        leftStack.Children.Add(playerCredits);
        if (detail.TagGroups.Count > 0)
        {
            var tagsPanel = new StackPanel { Spacing = 6 };
            tagsPanel.Children.Add(ParkKit.PageHeader(L.Tr("标签"), 18));
            var tagStatus = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
            var tagChips = new List<(Button Button, string Namespace, TagEntry Tag)>();
            foreach (var group in detail.TagGroups)
            {
                var tagRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                tagRow.Children.Add(new TextBlock
                {
                    Text = $"{L.TranslatePlugin(sourceRecord?.Manifest.I18n, group.Label)}:",
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = c.OnSurfaceVariant,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                var wrap = new GridView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = false };
                foreach (var tag in group.Tags)
                {
                    var chip = ParkKit.TonalButton(tag.Name, onClick: () =>
                        callbacks.SearchTagInSource?.Invoke(detail.Item.Source, tag.Keyword, tag.Filters));
                    DetailTagMenu.Attach(chip, tagStatus, detail.Item.Source, tag, group.Namespace, tag.Name, detail.CanSubscribe);
                    chip.MinHeight = 28;
                    chip.Padding = new Thickness(10, 3, 10, 3);
                    wrap.Items.Add(chip);
                    tagChips.Add((chip, group.Namespace, tag));
                }
                tagsPanel.Children.Add(tagRow);
                tagsPanel.Children.Add(wrap);
            }
            tagsPanel.Children.Add(tagStatus);
            if (DictionarySettings.Offered(detail.Item.Source, L.CurrentLocale))
            {
                var locale = L.CurrentLocale;
                void OpenDictionary() => hostWindow.NavigatePrimary(() =>
                {
                    var panel = new StackPanel { Spacing = 12, Padding = new Thickness(24) };
                    panel.Children.Add(new TextBlock { Text = L.Tr("翻译包管理"), FontSize = 22, FontWeight = FontWeights.SemiBold });
                    panel.Children.Add(new DictionarySettings(detail.Item.Source, locale));
                    return new ScrollViewer { Content = panel };
                }, true, rootGrid);
                tagsPanel.Children.Add(new DictionaryReminder(detail.Item.Source, locale, OpenDictionary,
                    () => RefreshTagLabelsAsync()));
            }
            leftStack.Children.Add(tagsPanel);
            _ = RefreshTagLabelsAsync();

            async Task RefreshTagLabelsAsync()
            {
                try
                {
                    var labels = await DetailTagMenu.ReadLabelsAsync(detail);
                    if (labels.Count == 0) return;
                    rootGrid.DispatcherQueue.TryEnqueue(() =>
                    {
                        foreach (var (button, ns, tag) in tagChips)
                        {
                            if (labels.GetValueOrDefault((ns, tag.Name)) is not { Length: > 0 } translated) continue;
                            ParkKit.SetTonalButtonLabel(button, translated);
                            DetailTagMenu.Attach(button, tagStatus, detail.Item.Source, tag, ns, translated, detail.CanSubscribe);
                        }
                    });
                }
                catch (Exception) { }
            }
        }

        var relatedCancellation = new CancellationTokenSource();
        var relatedPanel = new StackPanel { Spacing = 8 };
        relatedPanel.Children.Add(ParkKit.PageHeader(L.Tr("相关推荐"), 20));
        var relatedRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        relatedPanel.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = relatedRow,
        });
        relatedPanel.Visibility = Visibility.Collapsed;
        leftStack.Children.Add(relatedPanel);
        _ = LoadPlayerRecommendationsAsync();

        async Task LoadPlayerRecommendationsAsync()
        {
            var items = await LoadRelatedWorksAsync(detail, (uri, replay, ct) =>
                SiteReview.ShowAsync(rootGrid, hostWindow, uri, replay, ct, detail.Item.Source), relatedCancellation.Token);
            if (relatedCancellation.IsCancellationRequested || items.Count == 0) return;
            rootGrid.DispatcherQueue.TryEnqueue(() =>
            {
                if (relatedCancellation.IsCancellationRequested) return;
                foreach (var item in items.Take(24))
                    relatedRow.Children.Add(WorkCardBuilder.CreateCard(item, callbacks, width: 162));
                if (relatedRow.Children.Count > 0) relatedPanel.Visibility = Visibility.Visible;
            });
        }

        // Right Episode Sidebar
        var epRows = detail.EffectiveChapters.Select(ep =>
        {
            var captured = ep;
            return (UIElement)ParkKit.TonalButton(
                ep.Title,
                selected: ep.Id == episodeId,
                onClick: async () =>
                {
                    if (captured.Id == episodeId) return;
                    try
                    {
                        var progress = await AppHost.Instance.Library.GetChapterProgressAsync(detail.Item.Source, detail.Item.Id);
                        if (rootGrid.IsLoaded)
                            hostWindow.NavigatePrimary(() => CreateMediaPlayerView(detail, captured.Id, captured.Title,
                                progress.GetValueOrDefault(captured.Id)?.Position ?? 0, hostWindow, offline), recordHistory: false);
                    }
                    catch (Exception error) { Park.Core.Diagnostics.AppLog.Instance.Error(error, action: "videos"); }
                });
        });

        // 下载卡片：把当前播放的影片（可多选分集）加入本地下载队列，资源经插件 videos 钩子解析。
        var downloadStatus = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Foreground = c.OnSurfaceVariant,
            Visibility = Visibility.Collapsed,
        };
        var downloadPanel = new StackPanel { Spacing = 8 };
        Button? downloadBtn = null;
        if (!offline)
        {
            downloadBtn = ParkKit.TonalButton(L.Tr("下载"), "\uE896", onClick: async () =>
            {
                if (downloadBtn is null || !downloadBtn.IsEnabled) return;
                downloadBtn.IsEnabled = false;
                downloadStatus.Text = string.Empty;
                downloadStatus.Visibility = Visibility.Collapsed;
                try
                {
                    var queued = await QueueVideoDownloadsAsync(detail, detail.EffectiveChapters.ToList(), episodeId,
                        rootGrid.XamlRoot);
                    if (queued > 0) downloadStatus.Text = L.Tr("已加入下载队列");
                }
                catch (Exception error)
                {
                    Park.Core.Diagnostics.AppLog.Instance.Error(error, site: detail.Item.Source, action: "videos");
                    var message = error is SourceError se
                        ? L.TranslatePlugin(AppHost.Instance.Sources.GetSource(detail.Item.Source)?.Manifest.I18n,
                            se.RawMessage, se.Params)
                        : error.Message;
                    downloadStatus.Text = string.IsNullOrWhiteSpace(message) ? L.Tr("下载失败") : message;
                }
                finally
                {
                    downloadStatus.Visibility = Visibility.Visible;
                    if (downloadBtn is not null) downloadBtn.IsEnabled = true;
                }
            });
            downloadPanel.Children.Add(downloadBtn);
        }
        downloadPanel.Children.Add(downloadStatus);

        var sidebarPanel = new StackPanel { Spacing = 12 };
        if (downloadBtn is not null)
            sidebarPanel.Children.Add(ParkKit.RowGroupCard(null, new UIElement[] { downloadPanel }));
        var playIndex = sidebarPanel.Children.Count;
        sidebarPanel.Children.Add(ParkKit.RowGroupCard(L.Tr("播放"), epRows));
        var epSidebar = new ScrollViewer { Content = sidebarPanel };
        rootGrid.RefreshLabels = () =>
        {
            if (uploadedMeta is not null && uploadedDate is not null)
                uploadedMeta.Text = $"{L.Tr("上传日期")}  {uploadedDate}";
            ParkKit.SetTonalButtonLabel(pipBtn, L.Tr("置顶画中画"));
            ParkKit.SetTonalButtonLabel(theaterBtn, L.Tr("剧场宽屏"));
            if (downloadBtn is not null) ParkKit.SetTonalButtonLabel(downloadBtn, L.Tr("下载"));
            var replacement = ParkKit.RowGroupCard(L.Tr("播放"), epRows);
            sidebarPanel.Children.RemoveAt(playIndex);
            sidebarPanel.Children.Insert(playIndex, replacement);
        };
        Grid.SetColumn(epSidebar, 1);
        rootGrid.Children.Add(epSidebar);

        Park.Native.VideoPlayback? playback = null;
        double savedPlaybackRate = 1.0;
        uint? speedPointer = null;

        // Desktop video shortcuts: Space/K play/pause, Left/Right 10s seek, Up/Down 5% volume, M mute, F fullscreen, Hold Right/Pointer 2x speed
        rootGrid.KeyDown += (_, e) =>
        {
            var mp = playerElement.MediaPlayer;
            if (mp is null) return;
            switch (e.Key)
            {
                case VirtualKey.Space or VirtualKey.K:
                    e.Handled = true;
                    if (mp.PlaybackSession.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Playing) mp.Pause();
                    else audio.Play();
                    break;
                case VirtualKey.Right:
                    e.Handled = true;
                    mp.PlaybackSession.Position += TimeSpan.FromSeconds(10);
                    break;
                case VirtualKey.Left:
                    e.Handled = true;
                    var nextPos = mp.PlaybackSession.Position - TimeSpan.FromSeconds(10);
                    mp.PlaybackSession.Position = nextPos < TimeSpan.Zero ? TimeSpan.Zero : nextPos;
                    break;
                case VirtualKey.Up:
                    e.Handled = true;
                    mp.Volume = Math.Clamp(mp.Volume + 0.05, 0.0, 1.0);
                    settings.PlayerVolume = mp.Volume;
                    break;
                case VirtualKey.Down:
                    e.Handled = true;
                    mp.Volume = Math.Clamp(mp.Volume - 0.05, 0.0, 1.0);
                    settings.PlayerVolume = mp.Volume;
                    break;
                case VirtualKey.M:
                    e.Handled = true;
                    mp.IsMuted = !mp.IsMuted;
                    settings.PlayerMuted = mp.IsMuted;
                    break;
                case VirtualKey.F:
                    e.Handled = true;
                    NativeWindowHelper.ToggleFullScreen(hostWindow);
                    break;
            }
        };

        void EndTemporarySpeed()
        {
            if (speedPointer is null) return;
            speedPointer = null;
            if (playerElement.MediaPlayer is { } mp) mp.PlaybackSession.PlaybackRate = savedPlaybackRate;
            videoFrame.ReleasePointerCaptures();
        }
        videoFrame.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (speedPointer is null && e.GetCurrentPoint(videoFrame).Properties.IsRightButtonPressed &&
                playerElement.MediaPlayer is { } mp && mp.PlaybackSession.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Playing &&
                videoFrame.CapturePointer(e.Pointer))
            {
                speedPointer = e.Pointer.PointerId;
                savedPlaybackRate = mp.PlaybackSession.PlaybackRate;
                mp.PlaybackSession.PlaybackRate = 2.0;
                e.Handled = true;
            }
        }),true);
        void EndPointer(object sender, PointerRoutedEventArgs args)
        {
            if (args.Pointer.PointerId == speedPointer) EndTemporarySpeed();
        }
        videoFrame.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler(EndPointer),true);
        videoFrame.PointerCaptureLost += EndPointer;
        videoFrame.PointerCanceled += EndPointer;

        var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        audio.Player.VolumeChanged += (_, _) =>
        {
            var volume = audio.Player.Volume;
            rootGrid.DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested) settings.PlayerVolume = volume;
            });
        };
        var opened = false;
        audio.Player.MediaOpened += (sender, _) => rootGrid.DispatcherQueue.TryEnqueue(() =>
        {
            if (token.IsCancellationRequested) return;
            opened = true;
            if (startPositionSec > 0 && sender.PlaybackSession.CanSeek)
                sender.PlaybackSession.Position = TimeSpan.FromSeconds(startPositionSec);
            audio.Play();
        });
        void SavePosition()
        {
            if (opened && playerElement.MediaPlayer is { } mp)
            {
                var posSec = (int)mp.PlaybackSession.Position.TotalSeconds;
                var durSec = (int)mp.PlaybackSession.NaturalDuration.TotalSeconds;
                Park.Core.Lifecycle.PendingDisposals.Instance.Add(AppHost.Instance.Library.RecordPlaybackPositionAsync(detail.Item, episodeId, episodeTitle, posSec, durSec, false));
            }
        }
        void PlaybackWindowActivity(object sender, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) return;
            EndTemporarySpeed();
            SavePosition();
            settings.PlayerMuted = audio.Player.IsMuted;
            settings.PlayerVolume = audio.Player.Volume;
        }
        rootGrid.Loaded += (_, _) => hostWindow.Activated += PlaybackWindowActivity;
        rootGrid.Unloaded += (_, _) =>
        {
            cancellation.Cancel();
            relatedCancellation.Cancel();
            hostWindow.Activated -= PlaybackWindowActivity;
            EndTemporarySpeed();
            SavePosition();
            settings.PlayerMuted = audio.Player.IsMuted;
            settings.PlayerVolume = audio.Player.Volume;
            audio.Dispose();
            playback?.Dispose();
        };

        _ = Task.Run(async () =>
        {
            try
            {
                var session = offline
                    ? await Park.Native.VideoPlayback.OpenOfflineAsync(AppPaths.DatabaseFile,
                        new Park.Native.Bindings.ChapterKey(detail.Item.Source, detail.Item.Id, episodeId), token)
                    : await AppHost.Instance.Sources.OpenVideoAsync(detail.Item.Source, detail.Item.Id, episodeId, token);
                if (!rootGrid.DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested) { session.Dispose(); return; }
                    playback = session;
                    audio.Player.Source = MediaSource.CreateFromUri(session.Address);
                    rootGrid.Focus(FocusState.Programmatic);
                })) session.Dispose();
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Park.Core.Diagnostics.AppLog.Instance.Error(ex, site: detail.Item.Source, action: "videos");
                var message = ex is SourceError se
                    ? L.TranslatePlugin(AppHost.Instance.Sources.GetSource(detail.Item.Source)?.Manifest.I18n, se.RawMessage, se.Params)
                    : "";
                if (string.IsNullOrWhiteSpace(message)) message = L.Tr("加载失败");
                rootGrid.DispatcherQueue.TryEnqueue(() =>
                {
                    if (!token.IsCancellationRequested)
                    {
                        var errorPanel = new StackPanel
                        {
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            Spacing = 12,
                        };
                        errorPanel.Children.Add(new TextBlock
                        {
                            Text = message,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            TextWrapping = TextWrapping.Wrap,
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(24),
                        });
                        if (!offline && AppHost.Instance.Sources.GetSource(detail.Item.Source) is { } source &&
                            (source.RequiresVerification || string.Equals(source.Manifest.Type, "video", StringComparison.Ordinal)))
                        {
                            errorPanel.Children.Add(SourceVerification.CreateButton(source, rootGrid,
                                () => hostWindow.NavigatePrimary(() => CreateMediaPlayerView(detail, episodeId, episodeTitle,
                                    startPositionSec, hostWindow, offline), recordHistory: false)));
                        }
                        videoFrame.Child = errorPanel;
                    }
                });
            }
        });

        return rootGrid;
    }

    /// <summary>
    /// 播放器右侧「下载」：多集时勾选分集，逐集经插件 videos 钩子解析线路并加入下载队列。
    /// </summary>
    private static async Task<int> QueueVideoDownloadsAsync(WorkDetail detail, List<ChapterInfo> episodes,
        string currentEpisodeId, XamlRoot xamlRoot)
    {
        if (episodes.Count == 0) return 0;
        var picked = episodes;
        if (episodes.Count > 1)
        {
            var boxes = new List<(ChapterInfo Chapter, CheckBox Box)>();
            var list = new StackPanel { Spacing = 8, Width = 420 };
            foreach (var ep in episodes)
            {
                var box = new CheckBox { Content = ep.Title, IsChecked = ep.Id == currentEpisodeId };
                boxes.Add((ep, box));
                list.Children.Add(box);
            }
            var picker = new ContentDialog
            {
                XamlRoot = xamlRoot,
                Title = L.Tr("下载"),
                Content = new ScrollViewer { Content = list, MaxHeight = 380 },
                PrimaryButtonText = L.Tr("下载"),
                CloseButtonText = L.Tr("取消"),
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await picker.ShowAsync() != ContentDialogResult.Primary) return 0;
            picked = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Chapter).ToList();
            if (picked.Count == 0) return 0;
        }

        var queued = 0;
        foreach (var ep in picked)
        {
            using var lines = await AppHost.Instance.Sources.DownloadLinesAsync(detail.Item, ep,
                CancellationToken.None);
            var options = lines.Options();
            if (options.Length == 0) throw new SourceError("NOT_FOUND", "此影片暂无可用播放地址");
            var index = VideoResolutionPicker.RecommendedIndex(options);
            if (options.Length > 1)
            {
                var combo = VideoResolutionPicker.CreateCombo(options);
                var linePicker = new ContentDialog
                {
                    XamlRoot = xamlRoot,
                    Title = L.Tr("选择下载分辨率"),
                    Content = combo,
                    PrimaryButtonText = L.Tr("下载"),
                    CloseButtonText = L.Tr("取消"),
                    DefaultButton = ContentDialogButton.Primary,
                };
                if (await linePicker.ShowAsync() != ContentDialogResult.Primary) return queued;
                index = combo.SelectedIndex;
            }
            await AppHost.Instance.Downloads.EnqueueVideoAsync(detail.Item, [ep], lines, (uint)index);
            queued++;
        }
        return queued;
    }

    /// <summary>
    /// 详情页与播放页共用的署名行：固定显示标签；数据缺失时使用明确的“原站未标注”，
    /// 不猜测、不把标签冒充作者，也不隐藏整行。
    /// </summary>
    private static void AddCreditRow(StackPanel panel, string label, IReadOnlyList<string> names,
        Func<string, IEnumerable<FrameworkElement>>? build = null)
    {
        var c = ParkTheme.Current;
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = ParkTheme.SansFont,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = c.OnSurfaceVariant,
            VerticalAlignment = VerticalAlignment.Top,
        });
        var content = new StackPanel { Spacing = 6 };
        var cleaned = names.Select(name => name?.Trim() ?? string.Empty)
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (cleaned.Count == 0)
        {
            content.Children.Add(new TextBlock
            {
                Text = L.Tr("原站未标注"),
                FontFamily = ParkTheme.SansFont,
                FontSize = 13,
                Foreground = c.OnSurfaceVariant,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        else if (build is not null)
        {
            foreach (var name in cleaned)
                foreach (var element in build(name))
                    content.Children.Add(element);
        }
        else
        {
            content.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", cleaned),
                FontFamily = ParkTheme.SansFont,
                FontSize = 13.5,
                Foreground = c.OnSurface,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });
        }
        Grid.SetColumn(content, 1);
        row.Children.Add(content);
        panel.Children.Add(row);
    }
}
