using Windows.UI;

namespace YMM4Launcher;

public sealed partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 700));
        RootGrid.ActualThemeChanged += (_, _) => ApplyCaptionButtonColors();
        ApplyCaptionButtonColors();
    }

    public void SetTheme(ElementTheme theme)
    {
        RootGrid.RequestedTheme = theme;
        ApplyCaptionButtonColors();
    }

    // システムのタイトルバーはXAMLのテーマに追従しないため、テーマが変わるたびに色を設定し直す
    private void ApplyCaptionButtonColors()
    {
        var isDark = RootGrid.ActualTheme == ElementTheme.Dark;
        var titleBar = AppWindow.TitleBar;
        var background = isDark ? Color.FromArgb(255, 0x30, 0x30, 0x30) : Color.FromArgb(255, 0xE5, 0xE5, 0xE5);
        titleBar.BackgroundColor = background;
        titleBar.InactiveBackgroundColor = background;
        titleBar.ForegroundColor = isDark ? Color.FromArgb(255, 0xF0, 0xF0, 0xF0) : Color.FromArgb(255, 0x14, 0x14, 0x14);
        titleBar.InactiveForegroundColor = isDark ? Color.FromArgb(255, 0x9E, 0x9E, 0x9E) : Color.FromArgb(255, 0x6F, 0x6F, 0x6F);
        var foreground = isDark ? Color.FromArgb(255, 0xF0, 0xF0, 0xF0) : Color.FromArgb(255, 0x14, 0x14, 0x14);
        var hover = isDark ? Color.FromArgb(255, 0x42, 0x42, 0x42) : Color.FromArgb(255, 0xD1, 0xD1, 0xD1);
        var pressed = isDark ? Color.FromArgb(255, 0x59, 0x59, 0x59) : Color.FromArgb(255, 0xC2, 0xC2, 0xC2);
        titleBar.ButtonBackgroundColor = background;
        titleBar.ButtonInactiveBackgroundColor = background;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonHoverForegroundColor = foreground;
        titleBar.ButtonPressedForegroundColor = foreground;
        titleBar.ButtonHoverBackgroundColor = hover;
        titleBar.ButtonPressedBackgroundColor = pressed;
        titleBar.ButtonInactiveForegroundColor = isDark ? Color.FromArgb(255, 0x7A, 0x7A, 0x7A) : Color.FromArgb(255, 0x9A, 0x9A, 0x9A);
    }
}
