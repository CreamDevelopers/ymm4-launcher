using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Services;

namespace YMM4Launcher;

public partial class App : Application
{
    private MainWindow? mainWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) => Log.Error("処理されていない例外", args.Exception);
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
