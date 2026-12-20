using YMM4Launcher.Services;

namespace YMM4Launcher;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Page.HostWindow = this;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 700));
        WindowChrome.SetIcon(AppWindow);
        Page.ActualThemeChanged += (_, _) => WindowChrome.ApplyTitleBarColors(AppWindow, Page.ActualTheme);
        WindowChrome.ApplyTitleBarColors(AppWindow, Page.ActualTheme);
    }

    public Views.MainPage MainPage => Page;

    public void SetTheme(ElementTheme theme)
    {
        Page.RequestedTheme = theme;
        WindowChrome.ApplyTitleBarColors(AppWindow, Page.ActualTheme);
    }
}
