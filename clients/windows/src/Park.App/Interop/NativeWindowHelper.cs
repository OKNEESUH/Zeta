using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.Security.Credentials.UI;
using WinRT.Interop;

namespace Park.App.Interop;

public static partial class NativeWindowHelper
{
    private const uint WDA_NONE = 0x00000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint hWnd, uint dwAffinity);

    public static nint GetHwnd(Window window) => WindowNative.GetWindowHandle(window);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDoubleClickTime();

    public static AppWindow GetAppWindow(Window window)
    {
        var hwnd = GetHwnd(window);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    /// <summary>
    /// Hardware-level anti-screenshot / screen-recording protection (Windows 10 2004+ / Windows 11).
    /// Equivalent to Android WindowManager.LayoutParams.FLAG_SECURE.
    /// </summary>
    public static bool ApplySecureScreen(Window window, bool enabled)
    {
        var hwnd = GetHwnd(window);
        if (hwnd == 0) return false;
        return SetWindowDisplayAffinity(hwnd, enabled ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    }

    public static void ConfigureCustomTitleBar(Window window, UIElement? dragElement, bool isDark)
    {
        var appWindow = GetAppWindow(window);
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;

        window.ExtendsContentIntoTitleBar = true;
        // 把整条标题栏 Grid 交给系统作为拖拽区；其中的交互控件由 SetTitleBarPassthroughRegions 排除。
        window.SetTitleBar(dragElement);

        var titleBar = appWindow.TitleBar;
        titleBar.ExtendsContentIntoTitleBar = true;
        titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var fg = isDark ? Windows.UI.Color.FromArgb(255, 236, 233, 227) : Windows.UI.Color.FromArgb(255, 31, 30, 28);
        var muted = isDark ? Windows.UI.Color.FromArgb(255, 163, 158, 148) : Windows.UI.Color.FromArgb(255, 98, 94, 87);
        var hoverBg = isDark ? Windows.UI.Color.FromArgb(24, 255, 255, 255) : Windows.UI.Color.FromArgb(20, 0, 0, 0);

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = fg;
        titleBar.ButtonInactiveForegroundColor = muted;
        titleBar.ButtonHoverBackgroundColor = hoverBg;
        titleBar.ButtonHoverForegroundColor = fg;
        titleBar.ButtonPressedBackgroundColor = hoverBg;
        titleBar.ButtonPressedForegroundColor = fg;
    }

    /// <summary>
    /// 把标题栏内的交互控件所在矩形标记为 Passthrough，保证按钮 / 搜索框照常接收输入；
    /// 标题栏其余区域由系统默认拖拽带负责移动窗口。
    /// </summary>
    public static void SetTitleBarPassthroughRegions(Window window, params UIElement[] interactive)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        if (window.Content?.XamlRoot is not { } xamlRoot) return;
        var appWindow = GetAppWindow(window);
        var scale = xamlRoot.RasterizationScale;
        var rects = new List<RectInt32>();
        foreach (var element in interactive)
        {
            if (element is not FrameworkElement fe) continue;
            if (fe.Visibility != Visibility.Visible) continue;
            if (fe.ActualWidth <= 0 || fe.ActualHeight <= 0) continue;
            try
            {
                var bounds = fe.TransformToVisual(null).TransformBounds(
                    new Windows.Foundation.Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
                if (bounds.Width <= 0 || bounds.Height <= 0) continue;
                rects.Add(new RectInt32(
                    (int)Math.Round(bounds.X * scale),
                    (int)Math.Round(bounds.Y * scale),
                    (int)Math.Round(bounds.Width * scale),
                    (int)Math.Round(bounds.Height * scale)));
            }
            catch
            {
                // 元素尚未进入可视树时跳过，等待下一次布局更新再算。
            }
        }
        InputNonClientPointerSource.GetForWindowId(appWindow.Id)
            .SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
    }

    public static void ResizeWindow(Window window, int width, int height)
    {
        var appWindow = GetAppWindow(window);
        appWindow.Resize(new SizeInt32(width, height));
    }

    public static bool ToggleCompactOverlay(Window window)
    {
        var appWindow = GetAppWindow(window);
        if (appWindow.Presenter.Kind == AppWindowPresenterKind.CompactOverlay)
        {
            appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            return false;
        }
        try
        {
            appWindow.SetPresenter(CompactOverlayPresenter.Create());
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ToggleFullScreen(Window window)
    {
        var appWindow = GetAppWindow(window);
        if (appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            return false;
        }
        appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        return true;
    }

    public static async Task<bool> IsWindowsHelloAvailableAsync()
    {
        try
        {
            var availability = await UserConsentVerifier.CheckAvailabilityAsync();
            return availability == UserConsentVerifierAvailability.Available;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> AuthenticateWindowsHelloAsync(Window owner, string reason)
    {
        try
        {
            var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(GetHwnd(owner), reason);
            return result == UserConsentVerificationResult.Verified;
        }
        catch
        {
            return false;
        }
    }
}
