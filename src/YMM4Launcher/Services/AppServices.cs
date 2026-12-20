using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Net;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Core.Settings;
using YMM4Launcher.Core.Storage;

namespace YMM4Launcher.Services;

public sealed class AppServices
{
    private static readonly string UserAgent = $"YMM4Launcher/{AppInfo.Version} (+{AppInfo.RepositoryUrl})";

    private readonly HttpClient downloadHttp;
    private readonly HttpClient apiHttp;

    private AppServices(AppPaths paths)
    {
        Paths = paths;
        Instances = new InstanceRepository(paths.InstancesFile);
        Processes = new Ymm4ProcessService();
        Settings = new SettingsStore(paths.SettingsFile);
        downloadHttp = FileDownloader.CreateHttpClient(UserAgent);
        apiHttp = GitHubClient.CreateHttpClient(UserAgent, TimeSpan.FromSeconds(30));
        IndexClient = new PluginIndexClient(PluginIndexClient.CreateHttpClient(UserAgent), paths);
        Downloader = new PackageDownloader(new FileDownloader(downloadHttp), paths.DownloadDirectory);
        Installer = new PluginInstaller(Processes);
    }

    public static AppServices Current { get; private set; } = null!;

    public AppPaths Paths { get; }

    public InstanceRepository Instances { get; }

    public Ymm4ProcessService Processes { get; }

    public SettingsStore Settings { get; }

    public PluginIndexClient IndexClient { get; }

    public PackageDownloader Downloader { get; }

    public PluginInstaller Installer { get; }

    // トークンは設定画面で変わるため、使うたびに資格情報マネージャーから読む
    public GitHubClient CreateGitHubClient() => new(apiHttp, CredentialStore.ReadGitHubToken());

    public static AppServices Initialize()
    {
        var paths = AppPaths.CreateDefault();
        Directory.CreateDirectory(paths.DataDirectory);
        Log.Initialize(paths.LogDirectory);
        Log.Info($"起動しました: {AppInfo.Name} {AppInfo.Version}");
        Current = new AppServices(paths);
        return Current;
    }
}
