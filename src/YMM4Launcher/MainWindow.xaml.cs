using Windows.UI;

namespace YMM4Launcher;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Page.HostWindow = this;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 700));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        Page.ActualThemeChanged += (_, _) => ApplyTitleBarColors();
        ApplyTitleBarColors();
    }

    public Views.MainPage MainPage => Page;

    public void SetTheme(ElementTheme theme)
    {
        Page.RequestedTheme = theme;
        ApplyTitleBarColors();
    }

    // システムのタイトルバーはXAMLのテーマに追従しないため、テーマが変わるたびに色を設定し直す
    private void ApplyTitleBarColors()
    {
        var isDark = Page.ActualTheme == ElementTheme.Dark;
        var titleBar = AppWindow.TitleBar;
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
