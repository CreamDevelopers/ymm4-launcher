using System.Diagnostics;
using YMM4Launcher.Core.Diagnostics;

namespace YMM4Launcher.Core.Plugins;

public sealed record InstalledPlugin
{
    // 管理下のものはID、管理外のものはフォルダ名かファイル名
    public required string Key { get; init; }

    public required string DisplayName { get; init; }

    public string? Version { get; init; }

    public bool IsManaged => Record is not null;

    public bool IsDisabled { get; init; }

    // 記録はあるがフォルダが消えている
    public bool IsMissing { get; init; }

    public bool IsFile { get; init; }

    public required string Path { get; init; }

    public InstalledPluginRecord? Record { get; init; }
}

public static class PluginInventory
{
    public static async Task<IReadOnlyList<InstalledPlugin>> ScanAsync(string instancePath, CancellationToken cancellationToken = default)
    {
        var manifest = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
        return Scan(instancePath, manifest);
    }

    public static IReadOnlyList<InstalledPlugin> Scan(string instancePath, InstalledManifest manifest)
    {
        var result = new List<InstalledPlugin>();
        var managedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var record in manifest.Plugins)
        {
            managedIds.Add(record.Id);
            var path = PluginFolders.GetInstallDirectory(instancePath, record.Id, record.Disabled);
            result.Add(new InstalledPlugin
            {
                Key = record.Id,
                DisplayName = string.IsNullOrWhiteSpace(record.Name) ? record.Id : record.Name,
                Version = record.Version,
                IsDisabled = record.Disabled,
                IsMissing = !Directory.Exists(path),
                Path = path,
                Record = record,
            });
        }

        var pluginDirectory = PluginFolders.GetPluginDirectory(instancePath);
        if (!Directory.Exists(pluginDirectory))
        {
            return result;
        }

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(pluginDirectory))
            {
                var name = System.IO.Path.GetFileName(directory);
                if (name.StartsWith('.') || managedIds.Contains(name))
                {
                    continue;
                }

                result.Add(new InstalledPlugin
                {
                    Key = name,
                    DisplayName = name,
                    Version = ReadFolderVersion(directory, name),
                    Path = directory,
                });
            }

            foreach (var file in Directory.EnumerateFiles(pluginDirectory, "*.dll"))
            {
                var name = System.IO.Path.GetFileName(file);
                result.Add(new InstalledPlugin
                {
                    Key = name,
                    DisplayName = name,
                    Version = ReadFileVersion(file),
                    Path = file,
                    IsFile = true,
                });
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"プラグインのフォルダを読めませんでした: {pluginDirectory}", exception);
        }

        return result
            .OrderBy(plugin => plugin.IsManaged ? 0 : 1)
            .ThenBy(plugin => plugin.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    // 管理外のプラグインは、フォルダと同じ名前のDLLがあればそのバージョンを表示する
    private static string? ReadFolderVersion(string directory, string name)
    {
        var dll = System.IO.Path.Combine(directory, name + ".dll");
        return File.Exists(dll) ? ReadFileVersion(dll) : null;
    }

    private static string? ReadFileVersion(string file)
    {
        try
        {
            var version = FileVersionInfo.GetVersionInfo(file).FileVersion;
            return string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
