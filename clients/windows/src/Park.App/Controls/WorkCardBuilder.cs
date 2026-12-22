using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Park.App.Services;
using Park.App.Theme;
using Park.App.Views;
using Park.Core.Configuration;
using Park.Core.Diagnostics;
using Park.Core.Localization;
using Park.Core.Models;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Core;

namespace Park.App.Controls;

public sealed record WorkNavigationCallbacks(
    Action<WorkItem, bool> OpenWork,
    Action<WorkItem> OpenInNewWindow,
    Action<string, string, JsonObject?>? SearchTagInSource = null);

public static class WorkCardBuilder
{
    private static readonly Regex UploadedDatePattern = new(@"^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})", RegexOptions.Compiled);

    /// <summary>把插件返回的上传日期文字归一为 yyyy-MM-dd；无法识别时保留原文。</summary>
    public static string? FormatUploadedDate(string? uploaded)
    {
        if (string.IsNullOrWhiteSpace(uploaded)) return null;
        var value = uploaded.Trim();
        var match = UploadedDatePattern.Match(value);
        if (!match.Success) return value;
        var month = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var day = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        if (month is < 1 or > 12 || day is < 1 or > 31) return value;
        return $"{match.Groups[1].Value}-{month:00}-{day:00}";
    }

    // Every poster/list entry names its credits explicitly: a bare value such as
    // "Byoru" does not tell the user whether it is the author, uploader or character.
    private static List<(string Label, string Value)> CreditRows(WorkItem item)
    {
        static List<string> Clean(IEnumerable<string>? names)
        {
            var result = new List<string>();
            if (names is null) return result;
            foreach (var name in names)
            {
                var trimmed = name?.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                if (result.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) continue;
                result.Add(trimmed);
            }
            return result;
        }

        var rows = new List<(string Label, string Value)>();
        var authors = Clean(item.Authors);
        var uploader = string.IsNullOrWhiteSpace(item.Uploader) ? null : item.Uploader.Trim();
        if (authors.Count > 0) rows.Add((L.Tr("作者"), string.Join("、", authors)));
        if (uploader is not null && !authors.Contains(uploader, StringComparer.OrdinalIgnoreCase))
            rows.Add((L.Tr("上传者"), uploader));
        var characters = Clean(item.Characters);
        if (characters.Count > 0) rows.Add((L.Tr("角色"), string.Join("、", characters)));
        // 作品系列往往包含整季标题、版本和特典清单，只适合在详情页展示；
        // 放进列表卡片会把卡片撑得很长并挤占浏览空间。这里仅保留用于辨识发布者/角色的署名。
        // Never leave the user guessing whether a missing name was simply hidden.
        if (authors.Count == 0 && uploader is null) rows.Add((L.Tr("作者"), L.Tr("原站未标注")));
        return rows;
    }

    private static TextBlock CreditLine((string Label, string Value) row, double fontSize)
    {
        var c = ParkTheme.Current;
        var line = new TextBlock
        {
            FontFamily = ParkTheme.SansFont,
            FontSize = fontSize,
            Foreground = c.OnSurfaceVariant,
            TextWrapping = TextWrapping.Wrap,
        };
        line.Inlines.Add(new Run
        {
            Text = $"{row.Label}: ",
            FontWeight = FontWeights.SemiBold,
            Foreground = c.OnSurface,
        });
        line.Inlines.Add(new Run { Text = row.Value });
        return line;
    }

    public static FrameworkElement CreateCard(WorkItem item, WorkNavigationCallbacks callbacks, double width = 186,
        bool showSource = true, string? shelfStatus = null, Action<Button, TextBlock>? bindTitle = null)
    {
        var c = ParkTheme.Current;
        var srcManifest = AppHost.Instance.Sources.GetSource(item.Source)?.Manifest;
        var isLive = srcManifest?.Category == "live";
        var fallbackAspect = isLive || item.MediaKind is "video" or "live" ? 16.0 / 9.0 : 0.735;
        var coverAspect = item.CoverAspect is > 0.1 and < 5
            ? Math.Clamp(item.CoverAspect.Value, 0.5, 2.4)
            : fallbackAspect;
        double CoverHeight(double coverWidth) => Math.Round(coverWidth / coverAspect);

        var coverHost = new Grid
        {
            Width = width,
            Height = CoverHeight(width),
            Background = c.ContainerHigh,
            CornerRadius = new CornerRadius(10),
            BorderBrush = c.OutlineVariant,
            BorderThickness = new Thickness(1),
        };
        if (double.IsNaN(width))
            coverHost.SizeChanged += (_, args) =>
            {
                var height = CoverHeight(args.NewSize.Width);
                if (height > 0 && coverHost.Height != height) coverHost.Height = height;
            };

        // Semantic icon placeholder per DESIGN.md (never broken-image icon)
        var placeholderIcon = new FontIcon
        {
            Glyph = ParkKit.MediaSemanticGlyph(item.MediaKind),
            FontSize = 28,
            Foreground = c.OnSurfaceVariant,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        coverHost.Children.Add(placeholderIcon);

        var img = new Image
        {
            Stretch = Stretch.Uniform,
            Opacity = (AppSettings.Instance.BlurCovers || item.CoverBlurred) ? 0.18 : 1.0,
        };
        coverHost.Children.Add(img);

        if (!string.IsNullOrEmpty(item.Cover))
        {
            _ = LoadCoverIntoImageAsync(srcManifest, item.Cover, img, placeholderIcon);
        }

        // Single badge layer on cover (omitted on live cards)
        if (!isLive && (!string.IsNullOrEmpty(item.Language) || !string.IsNullOrEmpty(item.Badge)))
        {
            var badgeText = !string.IsNullOrEmpty(item.Language) ? item.Language.ToUpperInvariant() : item.Badge;
            coverHost.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(8),
                Padding = new Thickness(6, 2, 6, 2),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(185, 17, 16, 15)),
                Child = new TextBlock
                {
                    Text = badgeText,
                    FontFamily = ParkTheme.SansFont,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 245, 243, 239)),
                },
            });
        }

        var rootStack = new StackPanel { Width = width, Spacing = 6 };
        rootStack.Children.Add(coverHost);

        // Live cards stay compact, but still disclose who is publishing the stream.
        TextBlock? title = null;
        if (!isLive)
        {
            title = new TextBlock
            {
                Text = item.Title,
                FontFamily = ParkTheme.SansFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = c.OnSurface,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.Wrap,
            };
            rootStack.Children.Add(title);
        }

        foreach (var row in CreditRows(item))
            rootStack.Children.Add(CreditLine(row, 11.5));

        if (!isLive)
        {
            var metaParts = new List<string>();
            if (showSource) metaParts.Add(srcManifest?.Name ?? item.Source);
            if (!string.IsNullOrEmpty(shelfStatus)) metaParts.Add(shelfStatus);
            if (item.Pages is > 0) metaParts.Add(L.Tr("{count} 页", new Dictionary<string, object?> { ["count"] = item.Pages }));
            if (!string.IsNullOrEmpty(item.Duration)) metaParts.Add(item.Duration);
            if (FormatUploadedDate(item.Uploaded) is { } uploaded) metaParts.Add(uploaded);
            if (!string.IsNullOrEmpty(item.WorkCode)) metaParts.Add(item.WorkCode);

            if (metaParts.Count > 0)
            {
                rootStack.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", metaParts),
                    FontFamily = ParkTheme.SansFont,
                    FontSize = 11.5,
                    Foreground = c.OnSurfaceVariant,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
        }

        var button = WorkButton(item, callbacks, rootStack, card: true);
        if (title is not null) bindTitle?.Invoke(button, title);
        return button;
    }

    public static FrameworkElement CreateListRow(WorkItem item, WorkNavigationCallbacks callbacks,
        bool showSource = true, string? shelfStatus = null)
    {
        var c = ParkTheme.Current;
        var srcManifest = AppHost.Instance.Sources.GetSource(item.Source)?.Manifest;
        var noCoverTextList = item.MediaKind == "novel" && string.IsNullOrEmpty(item.Cover);

        var grid = new Grid { ColumnSpacing = 14, Padding = new Thickness(12, 10, 12, 10) };
        if (!noCoverTextList)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        }
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var textCol = 0;
        if (!noCoverTextList)
        {
            textCol = 1;
            var thumbBox = new Grid
            {
                Width = 72,
                Height = 98,
                CornerRadius = new CornerRadius(8),
                Background = c.ContainerHigh,
                BorderBrush = c.OutlineVariant,
                BorderThickness = new Thickness(1),
            };
            var icon = new FontIcon
            {
                Glyph = ParkKit.MediaSemanticGlyph(item.MediaKind),
                FontSize = 20,
                Foreground = c.OnSurfaceVariant,
            };
            var img = new Image
            {
                Stretch = Stretch.Uniform,
                Opacity = (AppSettings.Instance.BlurCovers || item.CoverBlurred) ? 0.18 : 1.0,
            };
            thumbBox.Children.Add(icon);
            thumbBox.Children.Add(img);
            if (!string.IsNullOrEmpty(item.Cover))
                _ = LoadCoverIntoImageAsync(srcManifest, item.Cover, img, icon);

            Grid.SetColumn(thumbBox, 0);
            grid.Children.Add(thumbBox);
        }

        var info = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontFamily = item.MediaKind is "article" or "novel" ? ParkTheme.SerifFont : ParkTheme.SansFont,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = c.OnSurface,
            TextWrapping = TextWrapping.Wrap,
        });

        if (!string.IsNullOrEmpty(item.Subtitle))
        {
            info.Children.Add(new TextBlock
            {
                Text = item.Subtitle,
                FontFamily = ParkTheme.SansFont,
                FontSize = 12.5,
                Foreground = c.OnSurfaceVariant,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var meta = new List<string>();
        if (showSource) meta.Add(srcManifest?.Name ?? item.Source);
        if (!string.IsNullOrEmpty(shelfStatus)) meta.Add(shelfStatus);
        if (!string.IsNullOrEmpty(item.Language)) meta.Add(item.Language);
        foreach (var row in CreditRows(item)) meta.Add($"{row.Label}: {row.Value}");
        if (item.Pages is > 0) meta.Add(L.Tr("{count} 页", new Dictionary<string, object?> { ["count"] = item.Pages }));
        if (!string.IsNullOrEmpty(item.Duration)) meta.Add(item.Duration);
        if (item.Rating is > 0) meta.Add(L.Tr("评分 {rating}", new Dictionary<string, object?> { ["rating"] = $"{item.Rating:F1}" }));
        if (FormatUploadedDate(item.Uploaded) is { } uploaded) meta.Add(uploaded);

        if (meta.Count > 0)
        {
            info.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", meta),
                FontFamily = ParkTheme.SansFont,
                FontSize = 12,
                Foreground = c.OnSurfaceVariant,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        Grid.SetColumn(info, textCol);
        grid.Children.Add(info);

        return WorkButton(item, callbacks, grid, card: false);
    }

    private static Button WorkButton(WorkItem item, WorkNavigationCallbacks callbacks, UIElement content, bool card)
    {
        var colors = ParkTheme.Current;
        var button = new Button
        {
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(card ? 6 : 0),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(card ? 0 : 1),
            BorderBrush = colors.OutlineVariant,
            Background = card ? new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)) : colors.Card,
        };
        button.ContextFlyout = BuildContextMenu(button, item, callbacks);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, item.Title);
        ToolTipService.SetToolTip(button, item.Title);
        button.Click += (_, _) =>
        {
            var control = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
            callbacks.OpenWork(item, control.HasFlag(CoreVirtualKeyStates.Down));
        };
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsMiddleButtonPressed) return;
            e.Handled = true;
            callbacks.OpenWork(item, true);
        }), true);
        return button;
    }

    // 封面加载并发闸：防止“加载更多”一次性触发数百个封面抓取+解码，把 UI 线程/连接池/线程池打满，
    // 进而拖累下载和其它页面。封面显示只须 480px 宽即可，解码缩小到该尺寸大幅降低 CPU/内存。
    private static readonly SemaphoreSlim CoverSlots = new(16, 16);

    public static async Task LoadCoverIntoImageAsync(SourceManifest? source, string url, Image targetImage, UIElement? placeholderToHide = null)
    {
        await CoverSlots.WaitAsync();
        try
        {
            var bytes = await AppHost.Instance.Images.FetchImageBytesAsync(source, url);
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);

            var bmp = new BitmapImage { DecodePixelWidth = 480 };
            await bmp.SetSourceAsync(stream);
            targetImage.Source = bmp;
            if (placeholderToHide is not null)
                placeholderToHide.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            // Keep clean semantic icon placeholder on failure, but record the reason.
            var u = url ?? "<null>";
            if (u.Length > 50) u = u[..50];
            var m = ex.Message ?? "";
            if (m.Length > 60) m = m[..60];
            var d = source?.ImageDecrypt?.Type ?? "none";
            var h = source?.ImageHeaders?.TryGetValue("User-Agent", out var ua) == true ? "ua=yes" : "ua=no";
            AppLog.Instance.Error(
                new Exception($"{ex.GetType().Name}:{m} [decrypt={d},{h}] @ {u}", ex),
                site: source?.Key ?? "?", action: "cover");
        }
        finally
        {
            CoverSlots.Release();
        }
    }

    private static MenuFlyout BuildContextMenu(Button anchor, WorkItem item, WorkNavigationCallbacks callbacks)
    {
        var menu = new MenuFlyout();

        var openTab = new MenuFlyoutItem
        {
            Text = L.Tr("在新标签页中打开"),
            Icon = new FontIcon { Glyph = "\uE8A7" },
        };
        openTab.Click += (_, _) => callbacks.OpenWork(item, true);
        menu.Items.Add(openTab);

        var openWin = new MenuFlyoutItem
        {
            Text = L.Tr("在独立窗口中打开"),
            Icon = new FontIcon { Glyph = "\uE78B" },
        };
        openWin.Click += (_, _) => callbacks.OpenInNewWindow(item);
        menu.Items.Add(openWin);

        menu.Items.Add(new MenuFlyoutSeparator());

        bool isFavorite = false;
        var favItem = new MenuFlyoutItem
        {
            Text = L.Tr("收藏"),
            Icon = new FontIcon { Glyph = "\uE734" },
        };
        favItem.Click += async (_, _) =>
        {
            if (!favItem.IsEnabled) return;
            favItem.IsEnabled = false;
            try { await FavoriteCommand.ToggleAsync(anchor, item, callbacks, !isFavorite); }
            catch (Exception)
            {
                if (anchor.XamlRoot is { } root)
                    await new ContentDialog { XamlRoot = root, Content = L.Tr("操作失败，请重试"), CloseButtonText = L.Tr("确定") }.ShowAsync();
            }
            finally { favItem.IsEnabled = true; }
        };
        menu.Items.Add(favItem);

        var categories = new MenuFlyoutItem { Text = L.Tr("设置分类"), Visibility = Visibility.Collapsed };
        categories.Click += async (_, _) =>
        {
            if (anchor.XamlRoot is not { } root) return;
            try { await CategoryManagerDialog.EditFavoriteAsync(root, AppHost.Instance.Library, item); }
            catch { await new ContentDialog { XamlRoot = root, Content = L.Tr("操作失败，请重试"), CloseButtonText = L.Tr("确定") }.ShowAsync(); }
        };
        menu.Items.Add(categories);
        var site = new MenuFlyoutItem { Text = L.Tr("原站互动"), Visibility = Visibility.Collapsed };
        site.Click += async (_, _) =>
        {
            if (anchor.XamlRoot is { } root) await SiteInteractionDialog.ShowAsync(root, item);
        };
        menu.Items.Add(site);
        int revision = 0;
        menu.Opening += async (_, _) =>
        {
            var opening = ++revision;
            site.Visibility = AppHost.Instance.Sources.GetSource(item.Source) is { Enabled: true, Manifest.Capabilities.Interaction: true }
                ? Visibility.Visible : Visibility.Collapsed;
            favItem.IsEnabled = false;
            categories.Visibility = Visibility.Collapsed;
            try
            {
                var current = await AppHost.Instance.Library.IsFavoriteAsync(item.Source, item.Id);
                if (opening != revision) return;
                isFavorite = current;
                favItem.Text = L.Tr(current ? "取消收藏" : "收藏");
                categories.Visibility = current ? Visibility.Visible : Visibility.Collapsed;
                favItem.IsEnabled = true;
            }
            catch { if (opening == revision) favItem.Text = L.Tr("加载失败"); }
        };
        menu.Closed += (_, _) => revision++;

        foreach (bool author in new[] { false, true })
        {
            var action = new MenuFlyoutItem { Text = L.Tr(author ? "屏蔽作者" : "屏蔽作品") };
            action.Click += async (_, _) =>
            {
                if (anchor.XamlRoot is not { } root || !action.IsEnabled) return;
                action.IsEnabled = false;
                try
                {
                    string? selected = null;
                    if (author)
                    {
                        var authors = Park.Core.Filtering.BlockRuleEngine.AuthorsOf(item);
                        if (authors.Count == 0)
                        {
                            var detail = await AppHost.Instance.Sources.FetchDetailAsync(item.Source, item.Id, item);
                            authors = Park.Core.Filtering.BlockRuleEngine.AuthorsOf(detail.Item, detail);
                        }
                        if (authors.Count == 0)
                        {
                            await new ContentDialog { XamlRoot = root, Content = L.Tr("本站未提供作者信息"), CloseButtonText = L.Tr("确定") }.ShowAsync();
                            return;
                        }
                        var picker = new ComboBox { ItemsSource = authors, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
                        var prompt = new ContentDialog { XamlRoot = root, Title = action.Text, Content = picker, PrimaryButtonText = L.Tr("确定"), CloseButtonText = L.Tr("取消") };
                        if (await prompt.ShowAsync() != ContentDialogResult.Primary) return;
                        selected = (string)picker.SelectedItem;
                    }
                    await Park.Core.Configuration.AppSettings.Instance.BlockIdentityAsync(item, selected);
                    await new ContentDialog { XamlRoot = root, Title = L.Tr(author ? "已屏蔽作者" : "已屏蔽作品"), Content = selected ?? item.Title, CloseButtonText = L.Tr("确定") }.ShowAsync();
                }
                catch
                {
                    await new ContentDialog { XamlRoot = root, Content = L.Tr("操作失败，请重试"), CloseButtonText = L.Tr("确定") }.ShowAsync();
                }
                finally { action.IsEnabled = true; }
            };
            menu.Items.Add(action);
        }

        var copyId = new MenuFlyoutItem
        {
            Text = L.Tr("复制"),
            Icon = new FontIcon { Glyph = "\uE8C8" },
        };
        copyId.Click += (_, _) =>
        {
            var pkg = new DataPackage();
            pkg.SetText(item.WorkCode ?? item.Title);
            Clipboard.SetContent(pkg);
        };
        menu.Items.Add(copyId);

        return menu;
    }
}
