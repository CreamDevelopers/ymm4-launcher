using Microsoft.UI.Windowing;
using Windows.UI;
using YMM4Launcher.Core.Settings;

namespace YMM4Launcher.Services;

public static class WindowChrome
{
    public static ElementTheme ToElementTheme(AppTheme theme) => theme switch
    {
        AppTheme.Light => ElementTheme.Light,
        AppTheme.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    public static void SetIcon(AppWindow window) =>
        window.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

    // システムのタイトルバーはXAMLのテーマに追従しないため、テーマが変わるたびに色を設定し直す
    public static void ApplyTitleBarColors(AppWindow window, ElementTheme actualTheme)
    {
        var isDark = actualTheme == ElementTheme.Dark;
        var titleBar = window.TitleBar;
        var background = isDark ? Color.FromArgb(255, 0x30, 0x30, 0x30) : Color.FromArgb(255, 0xE5, 0xE5, 0xE5);
        var foreground = isDark ? Color.FromArgb(255, 0xF0, 0xF0, 0xF0) : Color.FromArgb(255, 0x14, 0x14, 0x14);
        var inactiveForeground = isDark ? Color.FromArgb(255, 0x9E, 0x9E, 0x9E) : Color.FromArgb(255, 0x6F, 0x6F, 0x6F);
        var hover = isDark ? Color.FromArgb(255, 0x42, 0x42, 0x42) : Color.FromArgb(255, 0xD1, 0xD1, 0xD1);
        var pressed = isDark ? Color.FromArgb(255, 0x59, 0x59, 0x59) : Color.FromArgb(255, 0xC2, 0xC2, 0xC2);
        titleBar.BackgroundColor = background;
        titleBar.InactiveBackgroundColor = background;
        titleBar.ForegroundColor = foreground;
        titleBar.InactiveForegroundColor = inactiveForeground;
        titleBar.ButtonBackgroundColor = background;
        titleBar.ButtonInactiveBackgroundColor = background;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonHoverForegroundColor = foreground;
        titleBar.ButtonPressedForegroundColor = foreground;
        titleBar.ButtonHoverBackgroundColor = hover;
        titleBar.ButtonPressedBackgroundColor = pressed;
        titleBar.ButtonInactiveForegroundColor = inactiveForeground;
    }
}
