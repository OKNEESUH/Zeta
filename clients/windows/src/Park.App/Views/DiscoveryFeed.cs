using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Park.App.Controls;
using Park.App.Services;
using Park.App.Theme;
using Park.Core.Configuration;
using Park.Core.Localization;

namespace Park.App.Views;

internal static class DiscoveryFeed
{
    internal static FrameworkElement Create(string source, WorkNavigationCallbacks actions, DiscoveryTitles titles, List<Func<Task>> reload)
    {
        var shelf = new StackPanel { MinHeight = 36, Spacing = 8 };
        CancellationTokenSource? pending = null;
        bool visible = false, loaded = false;
        async Task Load()
        {
            if (!shelf.IsLoaded || !visible || AppSettings.Instance.DataSavingMode || !AppSettings.Instance.ShowsHomeWorks(source)) return;
            pending?.Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            loaded = true;
            try
            {
                var record = AppHost.Instance.Sources.GetSource(source);
                if (record is null) return;
                var feedKeys = record.Manifest.Feeds.Select(feed => feed.Key)
                    .Prepend(record.Manifest.DefaultFeed ?? record.Manifest.Feeds.FirstOrDefault()?.Key ?? "latest")
                    .Distinct(StringComparer.Ordinal).ToArray();
                using var concurrency = new SemaphoreSlim(3);
                var pages = await Task.WhenAll(feedKeys.Select(async feedKey =>
                {
                    await concurrency.WaitAsync(request.Token);
                    try
                    {
                        return await AppHost.Instance.Sources.FetchFeedAsync(source, feedKey, ct: request.Token);
                    }
                    catch (OperationCanceledException) when (request.IsCancellationRequested) { throw; }
                    catch (Exception) { return null; }
                    finally { concurrency.Release(); }
                }));
                if (request.IsCancellationRequested) return;
                var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var items = pages.Where(page => page is not null)
                    .Select(page => page!.Items.Concat(page.Sections.SelectMany(section => section.Items))
                        .Where(work => !AppHost.Instance.CurrentBlockEngine.IsBlocked(work))
                        .DistinctBy(work => work.Id, StringComparer.Ordinal).ToArray())
                    .ToArray();
                if (items.Length == 0)
                    throw new InvalidOperationException("站点内容加载失败");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var index = 0; cards.Children.Count < 12; index++)
                {
                    var added = false;
                    foreach (var feedItems in items)
                    {
                        if (index >= feedItems.Length) continue;
                        var work = feedItems[index];
                        if (!seen.Add(work.Id)) continue;
                        cards.Children.Add(WorkCardBuilder.CreateCard(work, actions, width: 152, bindTitle: titles.Bind));
                        added = true;
                        if (cards.Children.Count == 12) break;
                    }
                    if (!added && items.All(feedItems => index >= feedItems.Length)) break;
                }
                shelf.Children.Clear();
                if (cards.Children.Count > 0) shelf.Children.Add(new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
                else shelf.Children.Add(new TextBlock { Text = L.Tr("没有结果") });
            }
            catch (Exception) when (request.IsCancellationRequested) { }
            catch
            {
                shelf.Children.Clear();
                shelf.Children.Add(new TextBlock { Text = L.Tr("加载失败") });
                shelf.Children.Add(ParkKit.TonalButton(L.Tr("重试"), onClick: () => _ = Load()));
            }
            finally { if (pending == request) pending = null; }
        }
        Task RefreshAsync() { if (visible) return Load(); loaded = false; return Task.CompletedTask; }
        shelf.EffectiveViewportChanged += (sender, e) =>
        {
            var rect = e.EffectiveViewport;
            visible = rect.Bottom > 0 && rect.Right > 0 && rect.Top < shelf.ActualHeight && rect.Left < shelf.ActualWidth;
            if (visible && !loaded) _ = Load();
        };
        shelf.Loaded += (_, _) => { reload.Add(RefreshAsync); if (visible && !loaded) _ = Load(); };
        shelf.Unloaded += (_, _) => { reload.Remove(RefreshAsync); pending?.Cancel(); loaded = false; };
        return shelf;
    }
}
