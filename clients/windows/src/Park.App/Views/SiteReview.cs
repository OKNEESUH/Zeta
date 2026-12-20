using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Park.App.Services;
using Park.App.Interop;
using Park.App.Shell;
using Park.Core.Localization;
using Park.Engine.Network;

namespace Park.App.Views;

internal static class SiteReview
{
    public static async Task<bool> ShowAsync(Grid host, MainWindow window, Uri page, bool replay, CancellationToken token, string? sourceKey = null)
    {
        token.ThrowIfCancellationRequested();
        if (!host.IsLoaded || window.IsGated) return false;
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var visit = new Button { Content = L.Tr("打开原站") };
        var finish = new Button { Content = L.Tr(replay ? "重新读取原内容" : "完成"), IsEnabled = false };
        var back = new Button { Content = L.Tr("返回"), IsEnabled = false };
        var cancel = new Button { Content = L.Tr("取消") };
        var status = new TextBlock { Text = L.Tr("站点验证暂未完成"), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bar.Children.Add(new TextBlock { Text = page.IdnHost, VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(back);
        bar.Children.Add(visit);
        bar.Children.Add(cancel);
        bar.Children.Add(status);
        var panel = new Grid { RowSpacing = 8 };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition());
        panel.Children.Add(bar);
        var previous = host.Children.Select(child => (Child: child, Visibility: child.Visibility)).ToArray();
        foreach (var item in previous) item.Child.Visibility = Visibility.Collapsed;
        Grid.SetRowSpan(panel, Math.Max(1, host.RowDefinitions.Count));
        Canvas.SetZIndex(panel, 1000);
        host.Children.Add(panel);
        var viewport = new Grid { MinHeight = 220 };
        Grid.SetRow(viewport, 1);
        panel.Children.Add(viewport);
        CoreWebView2Controller? controller = null;
        void Layout(object? sender, object e)
        {
            if (window.IsGated) { if (controller != null) controller.IsVisible = false; answer.TrySetResult(false); return; }
            if (controller == null || viewport.XamlRoot == null) return;
            var rect = viewport.TransformToVisual(window.Content).TransformBounds(
                new Windows.Foundation.Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight));
            var scale = viewport.XamlRoot.RasterizationScale;
            controller.Bounds = new System.Drawing.Rectangle((int)(rect.X * scale), (int)(rect.Y * scale),
                (int)(rect.Width * scale), (int)(rect.Height * scale));
            controller.IsVisible = rect.Width > 0 && rect.Height > 0;
        }
        viewport.LayoutUpdated += Layout;
        bool Allowed(string address) => Uri.TryCreate(address, UriKind.Absolute, out var target) &&
            target.Scheme == page.Scheme && target.Authority == page.Authority && target.UserInfo.Length == 0;
        bool AllowedResource(string address) => Allowed(address) ||
            (Uri.TryCreate(address, UriKind.Absolute, out var target) && target.Scheme == "https" &&
             target.IsDefaultPort && target.UserInfo.Length == 0 &&
             target.IdnHost.Equals("challenges.cloudflare.com", StringComparison.OrdinalIgnoreCase));
        cancel.Click += (_, _) => answer.TrySetResult(false);
        finish.Click += async (_, _) =>
        {
            if (!finish.IsEnabled || window.IsGated) { answer.TrySetResult(false); return; }
            if (controller?.CoreWebView2 is not { } currentWeb) return;
            try
            {
                var challenged = await currentWeb.ExecuteScriptAsync("""
                    (() => !!document.querySelector('#challenge-form, #challenge-running, .cf-browser-verification, #cf-please-wait') ||
                      /just a moment|checking your browser|verify you are human/i.test(document.title || ''))()
                    """);
                status.Visibility = challenged == "true" ? Visibility.Visible : Visibility.Collapsed;
                if (challenged == "true") return;
            }
            catch { return; }
            if (sourceKey is not null && controller?.CoreWebView2 is { } finishedWeb)
            {
                try
                {
                    var found = await finishedWeb.CookieManager.GetCookiesAsync(page.AbsoluteUri);
                    var host = page.IdnHost;
                    var values = new Dictionary<string, string>();
                    foreach (var cookie in found)
                    {
                        var domain = cookie.Domain.TrimStart('.');
                        if (cookie.Name.Length > 0 && (string.Equals(domain, host, StringComparison.OrdinalIgnoreCase) ||
                            host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)))
                            values[cookie.Name] = cookie.Value;
                    }
                    if (values.Count > 0)
                        await AppHost.Instance.Sources.ImportSiteCookiesAsync(sourceKey, page, values, CancellationToken.None);
                }
                catch { }
            }
            answer.TrySetResult(replay && !window.IsGated);
        };
        visit.Click += async (_, _) =>
        {
            visit.IsEnabled = false;
            try
            {
                await PublicAddressValidator.ResolveValidatedAddressesAsync(page.IdnHost, false, token);
                var env = await AppHost.Instance.JsEngine.EnsureEnvironmentAsync();
                if (answer.Task.IsCompleted) return;
                var options = env.CreateCoreWebView2ControllerOptions();
                options.ProfileName = "review_" + Guid.NewGuid().ToString("N");
                options.IsInPrivateModeEnabled = true;
                var created = await env.CreateCoreWebView2ControllerAsync(NativeWindowHelper.GetHwnd(window), options);
                if (answer.Task.IsCompleted || window.IsGated) { created.Close(); answer.TrySetResult(false); return; }
                controller = created;
                Layout(null, EventArgs.Empty);
                var web = controller.CoreWebView2;
                if (!web.Profile.IsInPrivateModeEnabled || web.Profile.ProfileName != options.ProfileName)
                    throw new InvalidOperationException();
                web.Settings.IsWebMessageEnabled = false;
                web.Settings.AreHostObjectsAllowed = false;
                web.Settings.AreDevToolsEnabled = false;
                web.Settings.AreDefaultContextMenusEnabled = false;
                web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                web.NewWindowRequested += (_, e) => e.Handled = true;
                web.DownloadStarting += (_, e) => e.Cancel = true;
                web.FrameNavigationStarting += (_, e) => e.Cancel = !AllowedResource(e.Uri);
                web.NavigationStarting += (_, e) =>
                {
                    finish.IsEnabled = false;
                    e.Cancel = !Allowed(e.Uri);
                };
                web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                web.WebResourceRequested += (_, e) =>
                {
                    if (!AllowedResource(e.Request.Uri))
                        e.Response = env.CreateWebResourceResponse(null, 403, "Forbidden", "");
                };
                web.NavigationCompleted += (_, e) =>
                {
                    finish.IsEnabled =
                        e.IsSuccess && e.HttpStatusCode is >= 200 and < 300 && Allowed(web.Source);
                    back.IsEnabled = web.CanGoBack && !window.IsGated;
                };
                web.HistoryChanged += (_, _) => back.IsEnabled = web.CanGoBack && !window.IsGated;
                back.Click += (_, _) => { if (!window.IsGated && web.CanGoBack) web.GoBack(); };
                bar.Children.Remove(visit);
                bar.Children.Insert(1, finish);
                web.Navigate(page.AbsoluteUri);
            }
            catch (Exception) { answer.TrySetResult(false); }
        };
        void Left(object sender, RoutedEventArgs e) => answer.TrySetResult(false);
        host.Unloaded += Left;
        using var cancellation = token.Register(() => answer.TrySetCanceled(token));
        try { return await answer.Task; }
        finally
        {
            host.Unloaded -= Left;
            viewport.LayoutUpdated -= Layout;
            controller?.Close();
            host.Children.Remove(panel);
            foreach (var item in previous)
                if (host.Children.Contains(item.Child)) item.Child.Visibility = item.Visibility;
        }
    }
}
