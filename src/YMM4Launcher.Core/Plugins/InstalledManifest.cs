using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Storage;

namespace YMM4Launcher.Core.Plugins;

public sealed record InstalledManifest
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public IReadOnlyList<InstalledPluginRecord> Plugins { get; init; } = [];

    public InstalledPluginRecord? Find(string id) =>
        Plugins.FirstOrDefault(plugin => string.Equals(plugin.Id, id, StringComparison.OrdinalIgnoreCase));

    public InstalledManifest With(InstalledPluginRecord record) => this with
    {
        Plugins = Plugins
            .Where(plugin => !string.Equals(plugin.Id, record.Id, StringComparison.OrdinalIgnoreCase))
            .Append(record)
            .OrderBy(plugin => plugin.Id, StringComparer.Ordinal)
            .ToArray(),
    };

    public InstalledManifest Without(string id) => this with
    {
        Plugins = Plugins.Where(plugin => !string.Equals(plugin.Id, id, StringComparison.OrdinalIgnoreCase)).ToArray(),
    };
}

public sealed record InstalledPluginRecord
{
    public required string Id { get; init; }

    public string? Name { get; init; }

    public string? Version { get; init; }

    public PluginSource Source { get; init; }

    public string? Repository { get; init; }

    public string? PageUrl { get; init; }

    public string? AssetName { get; init; }

    public string? Sha256 { get; init; }

    // user\plugin からの相対パス
    public IReadOnlyList<string> Files { get; init; } = [];

    public DateTimeOffset InstalledAt { get; init; }

    public bool Pinned { get; init; }

    public bool Disabled { get; init; }
}

// ランチャーが user\plugin の中に作るものの場所。名前を . で始めて、プラグインのフォルダと区別する
public static class PluginFolders
{
    public const string ManifestFileName = ".ymm4launcher.json";
    public const string BackupDirectoryName = ".ymm4launcher-backup";
    public const string DisabledDirectoryName = ".ymm4launcher-disabled";
    public const string StagingDirectoryName = ".ymm4launcher-staging";

    public static string GetPluginDirectory(string instancePath) => Ymm4Folder.GetPluginDirectory(instancePath);

    public static string GetManifestPath(string instancePath) => Path.Combine(GetPluginDirectory(instancePath), ManifestFileName);

    public static string GetBackupRoot(string instancePath) => Path.Combine(GetPluginDirectory(instancePath), BackupDirectoryName);

    public static string GetBackupDirectory(string instancePath, string id) => Path.Combine(GetBackupRoot(instancePath), id);

    public static string GetDisabledRoot(string instancePath) => Path.Combine(GetPluginDirectory(instancePath), DisabledDirectoryName);

    public static string GetStagingRoot(string instancePath) => Path.Combine(GetPluginDirectory(instancePath), StagingDirectoryName);

    public static string GetInstallDirectory(string instancePath, string id, bool disabled = false)
    {
        if (!PluginSourceInfo.IsValidId(id))
        {
            throw new LauncherException($"プラグインのIDが正しくありません: {id}");
        }

        return Path.Combine(disabled ? GetDisabledRoot(instancePath) : GetPluginDirectory(instancePath), id);
    }

    public static bool IsLauncherEntry(string name) => name.StartsWith(".ymm4launcher", StringComparison.OrdinalIgnoreCase);
}

public static class InstalledManifestStore
{
    public static async Task<InstalledManifest> LoadAsync(string instancePath, CancellationToken cancellationToken = default)
    {
        var path = PluginFolders.GetManifestPath(instancePath);
        var manifest = await JsonFileStore.ReadAsync<InstalledManifest>(path, cancellationToken).ConfigureAwait(false);
        if (manifest is null)
        {
            return new InstalledManifest();
        }

        if (manifest.SchemaVersion > InstalledManifest.CurrentSchemaVersion)
        {
            throw new LauncherException($"インストールの記録が新しい形式のため読めません。YMM4 Launcherを更新してください: {path}");
        }

        return manifest with { Plugins = manifest.Plugins.Where(plugin => PluginSourceInfo.IsValidId(plugin.Id)).ToArray() };
    }

    public static Task SaveAsync(string instancePath, InstalledManifest manifest, CancellationToken cancellationToken = default)
    {
        return JsonFileStore.WriteAsync(PluginFolders.GetManifestPath(instancePath), manifest, cancellationToken);
    }
}
