using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Services;

namespace YMM4Launcher;

public partial class App : Application
{
    private MainWindow? mainWindow;

    public App()
    {
        InitializeComponent();
        // UIの処理中の例外でアプリ全体が止まらないよう、記録してから続ける。続けられない例外はWinUIがそのまま終了させる
        UnhandledException += (_, args) =>
        {
            Log.Error("処理されていない例外", args.Exception);
            args.Handled = true;
        };
    }

    public static MainWindow? MainWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppServices.Initialize();
        mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Activate();
    }
}
