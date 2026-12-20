using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Storage;

namespace YMM4Launcher.Services;

public sealed class AppServices
{
    private AppServices(AppPaths paths)
    {
        Paths = paths;
        Instances = new InstanceRepository(paths.InstancesFile);
        Processes = new Ymm4ProcessService();
    }

    public static AppServices Current { get; private set; } = null!;

    public AppPaths Paths { get; }

    public InstanceRepository Instances { get; }

    public Ymm4ProcessService Processes { get; }

    public static AppServices Initialize()
    {
        var paths = AppPaths.CreateDefault();
        Directory.CreateDirectory(paths.DataDirectory);
        Log.Initialize(paths.LogDirectory);
        Log.Info($"起動しました: {Core.AppInfo.Name} {Core.AppInfo.Version}");
        Current = new AppServices(paths);
        return Current;
    }
}
