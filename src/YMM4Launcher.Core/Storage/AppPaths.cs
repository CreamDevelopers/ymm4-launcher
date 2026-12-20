namespace YMM4Launcher.Core.Storage;

public sealed class AppPaths
{
    public const string DataDirectoryEnvironmentVariable = "YMM4LAUNCHER_DATA_DIR";

    public AppPaths(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
    }

    public string DataDirectory { get; }

    public string InstancesFile => Path.Combine(DataDirectory, "instances.json");

    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public string CacheDirectory => Path.Combine(DataDirectory, "cache");

    public string IndexCacheFile => Path.Combine(CacheDirectory, "index.json");

    public string IndexCacheMetadataFile => Path.Combine(CacheDirectory, "index.meta.json");

    public string DownloadDirectory => Path.Combine(CacheDirectory, "downloads");

    public string LogDirectory => Path.Combine(DataDirectory, "logs");

    public static AppPaths CreateDefault()
    {
        var overridden = Environment.GetEnvironmentVariable(DataDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return new AppPaths(overridden);
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(localAppData, "YMM4Launcher"));
    }
}
