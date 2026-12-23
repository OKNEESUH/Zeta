using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Park.App.Controls;
using Park.App.Services;
using Park.App.Theme;
using Park.Core.Configuration;
using Park.Core.Diagnostics;
using Park.Core.Localization;
using Park.Core.Models;

namespace Park.App.Views;

internal static class DiscoveryFeed
{
    private sealed record FeedResult(WorkPage? Page, string? Code, string? Message);

    internal static FrameworkElement Create(string source, WorkNavigationCallbacks actions, DiscoveryTitles titles, List<Func<Task>> reload)
    {
        var shelf = new StackPanel { MinHeight = 36, Spacing = 8 };
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = Visibility.Collapsed };
        var results = new StackPanel();
        shelf.Children.Add(status);
        shelf.Children.Add(results);
        CancellationTokenSource? pending = null;
        bool visible = false, loaded = false, hasCards = false;

        async Task Load()
        {
            if (!shelf.IsLoaded || !visible || AppSettings.Instance.DataSavingMode || !AppSettings.Instance.ShowsHomeWorks(source)) return;
            pending?.Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            loaded = true;
            status.Children.Clear();
            status.Visibility = Visibility.Visible;
            if (!hasCards)
                status.Children.Add(new ProgressRing { IsActive = true, Width = 18, Height = 18 });
            status.Children.Add(new TextBlock
            {
                Text = L.Tr(hasCards ? "正在刷新…" : "加载中…"),
                VerticalAlignment = VerticalAlignment.Center,
            });

            try
            {
                var record = AppHost.Instance.Sources.GetSource(source);
                if (record is null)
                {
                    SetFailure(L.Tr("站点加载失败，请重试"), "CONFIG");
                    return;
                }
                var feedKeys = record.Manifest.Feeds.Select(feed => feed.Key)
                    .Prepend(record.Manifest.DefaultFeed ?? record.Manifest.Feeds.FirstOrDefault()?.Key ?? "latest")
                    .Distinct(StringComparer.Ordinal).ToArray();
                using var concurrency = new SemaphoreSlim(3);
                var pages = await Task.WhenAll(feedKeys.Select(async feedKey =>
                {
                    var started = Environment.TickCount64;
                    await concurrency.WaitAsync(request.Token);
                    try
                    {
                        var page = await AppHost.Instance.Sources.FetchFeedAsync(source, feedKey, ct: request.Token);
                        RecordTiming(source, "home_feed", "success", Environment.TickCount64 - started,
                            page.Items.Count + page.Sections.Sum(section => section.Items.Count));
                        return new FeedResult(page, null, null);
                    }
                    catch (OperationCanceledException) when (request.IsCancellationRequested) { throw; }
                    catch (SourceError error)
                    {
                        RecordTiming(source, "home_feed", "failure", Environment.TickCount64 - started, 0, error.Code);
                        return new FeedResult(null, error.Code,
                            L.TranslatePlugin(record.Manifest.I18n, error.RawMessage, error.Params));
                    }
                    catch (Exception)
                    {
                        RecordTiming(source, "home_feed", "failure", Environment.TickCount64 - started, 0, "UNKNOWN");
                        return new FeedResult(null, "UNKNOWN", L.Tr("加载失败"));
                    }
                    finally { concurrency.Release(); }
                }));
                if (request.IsCancellationRequested) return;

                var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var items = pages.Where(result => result.Page is not null)
                    .Select(result => result.Page!.Items.Concat(result.Page.Sections.SelectMany(section => section.Items))
                        .Where(work => !AppHost.Instance.CurrentBlockEngine.IsBlocked(work))
                        .DistinctBy(work => work.Id, StringComparer.Ordinal).ToArray())
                    .ToArray();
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

                var allFailed = pages.All(result => result.Code is not null);
                if (!allFailed)
                {
                    results.Children.Clear();
                    if (cards.Children.Count > 0)
                    {
                        results.Children.Add(new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
                        hasCards = true;
                    }
                    else hasCards = false;
                }

                var failures = pages.Where(result => result.Code is not null).ToArray();
                var loginRequired = failures.Any(result => result.Code == "LOGIN_REQUIRED");
                if (failures.Length == 0)
                {
                    if (!hasCards) ShowStatus(L.Tr("没有结果"));
                    else HideStatus();
                }
                else if (failures.Length == pages.Length && !hasCards)
                {
                    var first = failures[0];
                    SetFailure(first.Message ?? L.Tr("加载失败"), first.Code);
                }
                else
                {
                    status.Children.Clear();
                    status.Visibility = Visibility.Visible;
                    status.Children.Add(new TextBlock
                    {
                        Text = L.Tr("部分内容加载失败（{count} 个分区）", new Dictionary<string, object?> { ["count"] = failures.Length }),
                        VerticalAlignment = VerticalAlignment.Center,
                    });
                    status.Children.Add(ParkKit.TonalButton(L.Tr("重试"), onClick: () => _ = Load()));
                }

                if (loginRequired)
                {
                    status.Visibility = Visibility.Visible;
                    status.Children.Add(new TextBlock { Text = L.Tr("需要登录"), VerticalAlignment = VerticalAlignment.Center });
                    if (record.Manifest.RawManifest["account"] is System.Text.Json.Nodes.JsonObject)
                        status.Children.Add(ParkKit.TonalButton(L.Tr("登录"), onClick: async () =>
                        {
                            if (shelf.XamlRoot is { } root) await SiteAccountDialog.ShowAsync(root, record);
                            _ = Load();
                        }));
                }
            }
            catch (Exception) when (request.IsCancellationRequested) { }
            catch
            {
                if (!hasCards) results.Children.Clear();
                SetFailure(L.Tr("站点加载失败，请重试"), "UNKNOWN");
            }
            finally { if (pending == request) pending = null; }

            void ShowStatus(string text)
            {
                status.Children.Clear();
                status.Visibility = Visibility.Visible;
                status.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            }

            void HideStatus()
            {
                status.Children.Clear();
                status.Visibility = Visibility.Collapsed;
            }

            void SetFailure(string message, string? code)
            {
                status.Children.Clear();
                status.Visibility = Visibility.Visible;
                status.Children.Add(new TextBlock { Text = message, VerticalAlignment = VerticalAlignment.Center });
                if (!string.IsNullOrWhiteSpace(code))
                    status.Children.Add(new TextBlock { Text = code, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                status.Children.Add(ParkKit.TonalButton(L.Tr("重试"), onClick: () => _ = Load()));
            }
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

    private static void RecordTiming(string source, string action, string outcome, long elapsedMs, int items, string? code = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["event"] = "source", ["level"] = "debug", ["site"] = source, ["action"] = action,
            ["outcome"] = outcome, ["elapsedMs"] = Math.Max(0, elapsedMs), ["items"] = Math.Max(0, items),
        };
        if (code is not null) fields["code"] = code;
        AppLog.Instance.Record(fields);
    }
}
