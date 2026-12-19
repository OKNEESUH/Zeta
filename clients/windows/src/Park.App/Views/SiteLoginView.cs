using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Park.App.Interop;
using Park.App.Services;
using Park.App.Shell;
using Park.App.Theme;
using Park.Core.Configuration;
using Park.Core.Localization;
using Park.Engine.Browser;
using Park.Engine.Network;
using Park.Engine.Sources;

namespace Park.App.Views;

/// <summary>网页登录：在独立窗口中打开插件声明的 loginUrl，完成登录后抓取 Cookie 与本地存储并交给插件校验。</summary>
internal static class SiteLoginView
{
    public static async Task<bool> ShowAsync(MainWindow owner, InstalledSourceRecord source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (owner.IsGated) return false;
        var manager = AppHost.Instance.Sources;
        var fingerprint = source.ScriptSha256;
        var manifest = await manager.ReadPluginManifestAsync(source, token);
        token.ThrowIfCancellationRequested();
        if (manifest.RawManifest["account"] is not JsonObject account) return false;
        var loginUri = TryHttpsUrl(account["loginUrl"]?.GetValue<string>());
        if (loginUri is null || !PublicAddressValidator.HostInDomains(loginUri.Host, manifest.Domains)) return false;
        var cookieUri = TryHttpsUrl(account["cookieUrl"]?.GetValue<string>()) ?? loginUri;
        if (!PublicAddressValidator.HostInDomains(cookieUri.Host, manifest.Domains)) return false;
        var requiredCookies = StringList(account["requiredCookies"]);
        var localStorageKeys = StringList(account["localStorageKeys"]);
        var loginDomains = StringList(account["loginDomains"]);
        bool InDomains(string host) =>
            PublicAddressValidator.HostInDomains(host, manifest.Domains) ||
            PublicAddressValidator.HostInDomains(host, loginDomains);
        bool Allowed(string address) => Uri.TryCreate(address, UriKind.Absolute, out var target) &&
            target.Scheme == "https" && target.IsDefaultPort && target.UserInfo.Length == 0 &&
            !System.Net.IPAddress.TryParse(target.Host, out _) &&
            !target.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && InDomains(target.Host);

        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var incognito = AppSettings.Instance.BrowserIncognito;
        var loginWindow = new Window { Title = source.Manifest.Name + " · " + L.Tr("登录") };
        var back = new Button { Content = L.Tr("返回"), IsEnabled = false };
        var finish = new Button { Content = L.Tr("完成") };
        var cancel = new Button { Content = L.Tr("取消") };
        var status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            Text = L.Tr(incognito ? "无痕启动：不保留浏览历史与缓存" : "正常启动：使用期间记录浏览历史，关闭 Zeta 时自动清理浏览器缓存和浏览历史"),
        };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bar.Children.Add(new TextBlock { Text = loginUri.IdnHost, VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(back);
        bar.Children.Add(finish);
        bar.Children.Add(cancel);
        var panel = new Grid { RowSpacing = 8, Padding = new Thickness(12), Background = ParkTheme.Current.Surface };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition());
        panel.Children.Add(bar);
        Grid.SetRow(status, 1);
        panel.Children.Add(status);
        var viewport = new Grid { MinHeight = 220 };
        Grid.SetRow(viewport, 2);
        panel.Children.Add(viewport);
        loginWindow.Content = panel;
        loginWindow.Activate();
        NativeWindowHelper.ResizeWindow(loginWindow, 960, 680);
        var hwnd = NativeWindowHelper.GetHwnd(loginWindow);

        CoreWebView2Controller? controller = null;
        void Layout(object? sender, object e)
        {
            if (owner.IsGated) { if (controller != null) controller.IsVisible = false; answer.TrySetResult(false); return; }
            if (controller == null || viewport.XamlRoot == null) return;
            var rect = viewport.TransformToVisual(loginWindow.Content).TransformBounds(
                new Windows.Foundation.Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight));
            var scale = viewport.XamlRoot.RasterizationScale;
            controller.Bounds = new System.Drawing.Rectangle((int)(rect.X * scale), (int)(rect.Y * scale),
                (int)(rect.Width * scale), (int)(rect.Height * scale));
            controller.IsVisible = rect.Width > 0 && rect.Height > 0;
        }
        viewport.LayoutUpdated += Layout;
        loginWindow.Closed += (_, _) => answer.TrySetResult(false);
        cancel.Click += (_, _) => answer.TrySetResult(false);
        back.Click += (_, _) => { if (!owner.IsGated && controller?.CoreWebView2 is { } web && web.CanGoBack) web.GoBack(); };
        finish.Click += async (_, _) =>
        {
            if (owner.IsGated || controller?.CoreWebView2 is not { } web) return;
            if (!Uri.TryCreate(web.Source, UriKind.Absolute, out var current) ||
                !PublicAddressValidator.HostInDomains(current.Host, manifest.Domains))
            {
                status.Text = L.Tr("尚未识别到登录，请确认网页显示账号后点击完成；如有验证提示，请先完成验证");
                return;
            }
            finish.IsEnabled = false;
            status.Text = "";
            try
            {
                var values = new Dictionary<string, string>();
                foreach (var cookie in await web.CookieManager.GetCookiesAsync(cookieUri.AbsoluteUri))
                {
                    var domain = cookie.Domain.TrimStart('.');
                    if (cookie.Name.Length > 0 && PublicAddressValidator.HostInDomains(domain, manifest.Domains))
                        values[cookie.Name] = cookie.Value;
                }
                var local = new JsonObject();
                if (localStorageKeys.Count > 0)
                {
                    var expr = "Object.fromEntries([" + string.Join(",",
                        localStorageKeys.Select(key => "[" + JsonSerializer.Serialize(key) + ", localStorage.getItem(" + JsonSerializer.Serialize(key) + ")]")) + "])";
                    var raw = await web.ExecuteScriptAsync(expr);
                    if (!string.IsNullOrEmpty(raw) && raw != "null" && JsonNode.Parse(raw) is JsonObject stored)
                        foreach (var (key, value) in stored)
                            if (value is JsonValue v && v.TryGetValue<string>(out var text)) local[key] = text;
                }
                var missing = requiredCookies.Where(key => !values.ContainsKey(key) && local[key] is null).ToArray();
                if (missing.Length > 0)
                {
                    status.Text = L.Tr("尚未识别到登录，请确认网页显示账号后点击完成；如有验证提示，请先完成验证");
                    return;
                }
                var checkedStatus = await manager.CompleteWebLoginAsync(source, fingerprint, values, local, CancellationToken.None);
                if (checkedStatus["loggedIn"] is JsonValue flag && flag.TryGetValue<bool>(out var ok) && ok)
                {
                    answer.TrySetResult(true);
                    return;
                }
                status.Text = L.Tr("尚未识别到登录，请确认网页显示账号后点击完成；如有验证提示，请先完成验证");
            }
            catch (Exception)
            {
                status.Text = L.Tr("操作失败，请重试");
            }
            finally { finish.IsEnabled = true; }
        };
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.Token.Register(() => answer.TrySetCanceled(token));
        try
        {
            await PublicAddressValidator.ResolveValidatedAddressesAsync(loginUri.IdnHost, false, token);
            var env = await AppHost.Instance.JsEngine.EnsureEnvironmentAsync();
            token.ThrowIfCancellationRequested();
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = incognito;
            options.ProfileName = (incognito ? "login_incognito_" : "login_") + source.Key;
            var created = await env.CreateCoreWebView2ControllerAsync(hwnd, options);
            if (answer.Task.IsCompleted || owner.IsGated) { created.Close(); answer.TrySetResult(false); return await answer.Task; }
            controller = created;
            BrowserRelay.RegisterInteractiveWebViewProfile(controller.CoreWebView2.Profile.ProfilePath);
            Layout(null, EventArgs.Empty);
            var web = controller.CoreWebView2;
            web.Settings.IsWebMessageEnabled = false;
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            web.NewWindowRequested += (_, e) => e.Handled = true;
            web.DownloadStarting += (_, e) => e.Cancel = true;
            web.FrameNavigationStarting += (_, e) => e.Cancel = !Allowed(e.Uri);
            web.NavigationStarting += (_, e) => e.Cancel = !Allowed(e.Uri);
            web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            web.WebResourceRequested += (_, e) =>
            {
                if (!Allowed(e.Request.Uri))
                    e.Response = env.CreateWebResourceResponse(null, 403, "Forbidden", "");
            };
            web.NavigationCompleted += (_, e) => back.IsEnabled = web.CanGoBack && !owner.IsGated;
            web.HistoryChanged += (_, _) => back.IsEnabled = web.CanGoBack && !owner.IsGated;
            web.Navigate(loginUri.AbsoluteUri);
            return await answer.Task;
        }
        catch (Exception) when (lifetime.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            viewport.LayoutUpdated -= Layout;
            controller?.Close();
            try { loginWindow.Close(); } catch { /* 窗口可能已被关闭 */ }
        }

        static Uri? TryHttpsUrl(string? raw) => Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
            uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 ? uri : null;

        static List<string> StringList(JsonNode? node) =>
            (node as JsonArray)?.OfType<JsonValue>().Select(value => value.ToString()).Where(s => s.Length > 0).ToList() ?? [];
    }
}
