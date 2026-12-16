using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Park.App.Services;
using Park.App.Shell;
using Park.App.Theme;
using Park.Core.Localization;
using Park.Core.Models;

namespace Park.App.Views;

/// <summary>
/// 目录型音声源（<c>voiceRoot.type == "directory"</c>，如 asmrmoon）的文件夹浏览：
/// 逐层列出目录与文件，目录可继续下钻，音频/视频文件直接用播放器打开。
/// </summary>
internal static class VoiceExplorerView
{
    private const string SubtitleGlyph = "\uE8D2";
    private const string FolderGlyph = "\uE8B7";
    private const string AudioGlyph = "\uE8D6";
    private const string VideoGlyph = "\uE714";
    private const string FileGlyph = "\uE7C3";

    public static FrameworkElement Create(WorkDetail detail, string directory, MainWindow window)
    {
        var work = detail.Item;
        var c = ParkTheme.Current;
        var root = new Grid { Padding = new Thickness(24, 18, 24, 18), RowSpacing = 14 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.Children.Add(ParkKit.TonalButton(L.Tr("返回"), "\uE72B", false, window.NavigateBackFromView));

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(ParkKit.SerifHeader(work.Title, 20));
        titles.Children.Add(new TextBlock
        {
            Text = directory.Length <= 1 ? L.Tr("根目录") : directory,
            FontSize = 12,
            Foreground = c.OnSurfaceVariant,
            TextWrapping = TextWrapping.Wrap,
        });
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        root.Children.Add(header);

        var body = new StackPanel { Spacing = 8 };
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var cts = new CancellationTokenSource();
        scroll.Unloaded += (_, _) => cts.Cancel();

        var page = 0;
        var loading = false;
        long generation = 0;
        Button? moreButton = null;

        async void LoadPageAsync(bool append)
        {
            if (loading) return;
            loading = true;
            var current = ++generation;
            var next = append ? page + 1 : 1;
            try
            {
                var result = await AppHost.Instance.Sources.VoiceDirectoryAsync(
                    work.Source, work.Id, directory, next, cts.Token);
                if (current != generation) return;

                if (moreButton is not null)
                {
                    moreButton.Visibility = Visibility.Collapsed;
                    moreButton = null;
                }
                if (!append)
                {
                    body.Children.Clear();
                    if (result.Items.Count == 0)
                    {
                        body.Children.Add(ParkKit.EmptyState(FolderGlyph, L.Tr("暂无内容"), directory.Length <= 1 ? L.Tr("根目录") : directory));
                        return;
                    }
                }

                page = next;
                foreach (var item in result.Items)
                    body.Children.Add(BuildRow(detail, item, window, cts.Token));

                if (result.HasNext)
                {
                    moreButton = ParkKit.TonalButton(L.Tr("加载更多"), "\uE74C", false, () => LoadPageAsync(true));
                    body.Children.Add(moreButton);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (current != generation) return;
                body.Children.Clear();
                body.Children.Add(ParkKit.EmptyState("\uEA39", L.Tr("暂无内容"),
                    string.IsNullOrWhiteSpace(ex.Message) ? directory : ex.Message,
                    ParkKit.TonalButton(L.Tr("重试"), null, false, () => LoadPageAsync(false))));
            }
            finally
            {
                if (current == generation) loading = false;
            }
        }

        body.Children.Add(new ProgressRing
        {
            IsActive = true,
            Width = 24,
            Height = 24,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        LoadPageAsync(false);
        return root;
    }

    private static Button BuildRow(WorkDetail detail, WorkItem item, MainWindow window, CancellationToken ct)
    {
        var work = detail.Item;
        var kind = item.RawJson["voiceNodeType"]?.GetValue<string>() ?? string.Empty;
        var isDirectory = kind == "directory";
        var glyph = isDirectory
            ? FolderGlyph
            : kind switch
            {
                "audio" => AudioGlyph,
                "video" => VideoGlyph,
                "subtitle" => SubtitleGlyph,
                _ => FileGlyph,
            };

        var row = ParkKit.TonalButton(item.Title, glyph, false, null);
        row.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.HorizontalContentAlignment = HorizontalAlignment.Left;

        if (isDirectory)
        {
            row.Click += (_, _) => window.NavigatePrimary(() => Create(detail, item.Id, window));
            return row;
        }

        if (kind == "subtitle")
        {
            row.IsEnabled = false;
            return row;
        }

        row.Click += async (_, _) =>
        {
            try
            {
                // 目录型音声源有两类：文件节点本身可作为作品详情（如 asmrmoon 的
                // createVoiceArchive，用 "_" 播放）；或文件节点只是作品下的轨道号
                // （如 hentaiasmr 的 rjxxxx/t/xxx，需要带父作品详情的轨道 id 才能播放）。
                try
                {
                    var fileDetail = await AppHost.Instance.Sources.FetchDetailAsync(item.Source, item.Id, item, ct);
                    WorkDetailAndReadersViews.OpenConsumptionView(fileDetail, "_", item.Title, 0, 0, window);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    WorkDetailAndReadersViews.OpenConsumptionView(detail, item.Id, item.Title, 0, 0, window);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                window.NavigatePrimary(() => ParkKit.EmptyState("\uEA39", L.Tr("暂无内容"),
                    string.IsNullOrWhiteSpace(ex.Message) ? item.Title : ex.Message));
            }
        };
        return row;
    }
}
