using System;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace DiskMap.Services;

internal static class TitleBarHelper
{
    private const uint DwmwaUseImmersiveDarkMode = 20;

    // 参照 WinUI Gallery：窗口运行中切换主题时，标题栏三键颜色不会自动更新，需手动设置
    public static void ApplySystemThemeToCaptionButtons(Window window, ElementTheme currentTheme)
    {
        if (window.AppWindow == null) return;

        Color foreground = currentTheme == ElementTheme.Dark ? Colors.White : Colors.Black;
        window.AppWindow.TitleBar.ButtonForegroundColor = foreground;
        window.AppWindow.TitleBar.ButtonHoverForegroundColor = foreground;

        Color hoverBackground = currentTheme == ElementTheme.Dark
            ? Color.FromArgb(24, 255, 255, 255)
            : Color.FromArgb(24, 0, 0, 0);
        window.AppWindow.TitleBar.ButtonHoverBackgroundColor = hoverBackground;

        // 告知 DWM 深色模式，否则最大化时窗口边框（顶部 1px）仍是系统白色
        IntPtr hwnd = new IntPtr(unchecked((long)window.AppWindow.Id.Value));
        int dark = currentTheme == ElementTheme.Dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, uint attribute, ref int value, int size);
}
