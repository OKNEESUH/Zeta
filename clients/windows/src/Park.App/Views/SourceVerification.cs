using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Park.App.Services;
using Park.App.Theme;
using Park.Core.Localization;
using Park.Engine.Sources;

namespace Park.App.Views;

/// <summary>「去验证」按钮：打开可见浏览器完成 Cloudflare 挑战/年龄确认，并把 Cookie 回灌到源分区。</summary>
internal static class SourceVerification
{
    private static int _running;
    private static Flyout? _notice;

    public static Button CreateButton(InstalledSourceRecord source, FrameworkElement host, Action? onVerified = null)
    {
        var button = ParkKit.TonalButton(L.Tr("去验证"), "\uE72E");
        button.VerticalAlignment = VerticalAlignment.Stretch;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{L.Tr("去验证")} · {source.Manifest.Name}");
        button.Click += async (_, _) => await RunAsync(source, button, host, onVerified);
        return button;
    }

    private static async Task RunAsync(InstalledSourceRecord source, Button button, FrameworkElement host, Action? onVerified)
    {
        if (!button.IsEnabled) return;
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            ShowNotice(button, L.Tr("已有站点正在验证，请先完成当前操作"));
            return;
        }
        button.IsEnabled = false;
        ParkKit.SetTonalButtonLabel(button, L.Tr("正在验证…"));
        using var request = new CancellationTokenSource();
        var unloaded = new RoutedEventHandler((_, _) => request.Cancel());
        host.Unloaded += unloaded;
        try
        {
            ShowNotice(button, L.Tr("正在打开站点，验证通常会自动完成；如出现勾选框请点一下"));
            var ok = await AppHost.Instance.Sources.VerifySiteAsync(source, request.Token);
            if (request.IsCancellationRequested) return;
            ShowNotice(button, ok
                ? L.Tr("验证完成")
                : L.Tr("站点验证未能自动完成，请稍后重试或检查网络与代理设置"), autoHide: ok);
            if (ok) onVerified?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (!request.IsCancellationRequested)
                ShowNotice(button, L.Tr("站点验证未能自动完成，请稍后重试或检查网络与代理设置"));
        }
        finally
        {
            host.Unloaded -= unloaded;
            ParkKit.SetTonalButtonLabel(button, L.Tr("去验证"));
            button.IsEnabled = true;
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private static void ShowNotice(Button anchor, string text, bool autoHide = false)
    {
        if (!anchor.IsLoaded) return;
        _notice?.Hide();
        var flyout = new Flyout
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        };
        _notice = flyout;
        flyout.ShowAt(anchor);
        if (!autoHide) return;
        var dispatcher = anchor.DispatcherQueue;
        _ = Task.Delay(2500).ContinueWith(_ => dispatcher.TryEnqueue(() =>
        {
            if (!ReferenceEquals(_notice, flyout)) return;
            flyout.Hide();
            _notice = null;
        }));
    }
}
