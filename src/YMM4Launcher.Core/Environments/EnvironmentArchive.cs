using System.IO.Compression;
using System.Text.Json;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.FileSystem;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Core.Storage;

namespace YMM4Launcher.Core.Environments;

public sealed record EnvironmentNode(string RelativePath, string Name, bool IsDirectory, long Size, IReadOnlyList<EnvironmentNode> Children);

public sealed record ExportOptions
{
    public required IReadOnlyList<string> SelectedPaths { get; init; }

    // GitHubから同じ版を取り直せるプラグインは、ファイルを入れずに記録だけ残す
    public bool RedownloadGitHubPlugins { get; init; } = true;

    // BOOTHや手動で入れたものなど、取り直せないプラグインのファイルも入れる
    public bool IncludeOtherPlugins { get; init; }
}

public readonly record struct ArchiveProgress(int Files, int TotalFiles, string CurrentPath);

public sealed record RestorePlan(EnvironmentManifest Manifest, IReadOnlyList<string> Files, IReadOnlyList<string> Overwrites);

public sealed record RestoreFilesResult(int Written, string? BackupDirectory);

// .ymm4env は manifest.json と、YMM4のフォルダからの相対パスで user/ 以下を入れた zip
public static class EnvironmentArchive
{
    public const string UserDirectoryName = "user";
    public const string RestoreBackupDirectoryName = ".ymm4launcher-restore-backup";
    public const long MaxExtractedBytes = 16L * 1024 * 1024 * 1024;

    private const int TreeDepth = 3;
    private static readonly string PluginPrefix = $"{UserDirectoryName}/plugin/";

    public static EnvironmentNode BuildTree(string instancePath)
    {
        var user = Path.Combine(instancePath, UserDirectoryName);
        if (!Directory.Exists(user))
        {
            throw new LauncherException($"user フォルダがありません: {user}");
        }

        return BuildNode(new DirectoryInfo(user), UserDirectoryName, 1);
    }

    // user\setting には暗号化されたAPIキーなどが入るため、書き出すときに注意を出す
    public static bool ContainsSettings(IEnumerable<string> selectedPaths) =>
        selectedPaths.Select(Normalize).Any(path =>
            path == UserDirectoryName || path == $"{UserDirectoryName}/setting" || path.StartsWith($"{UserDirectoryName}/setting/", StringComparison.OrdinalIgnoreCase));

    public static async Task<EnvironmentManifest> ExportAsync(
        string instancePath,
        string? sourceName,
        string? ymm4Version,
        ExportOptions options,
        string destination,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Ymm4Folder.IsYmm4Folder(instancePath))
        {
            throw new LauncherException($"YMM4のフォルダが見つかりません: {instancePath}");
        }

        var selected = options.SelectedPaths.Select(Normalize).Where(path => path.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (selected.Count == 0)
        {
            throw new LauncherException("書き出すものを1つ以上選んでください。");
        }

        if (selected.Any(path => !IsUserPath(path)))
        {
            throw new LauncherException("user フォルダの外は書き出せません。");
        }

        var manifest = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
        var plan = PlanExport(instancePath, manifest, selected, options);
        var temporary = destination + ".part";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            long total = 0;
            await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                for (var index = 0; index < plan.Files.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relative = plan.Files[index];
                    var source = Path.Combine(instancePath, relative.Replace('/', Path.DirectorySeparatorChar));
                    var entry = archive.CreateEntry(relative, CompressionLevel.Optimal);
                    entry.LastWriteTime = File.GetLastWriteTime(source);
                    await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true))
                    await using (var output = entry.Open())
                    {
                        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                        total += input.Length;
                    }

                    progress?.Report(new ArchiveProgress(index + 1, plan.Files.Count, relative));
                }

                var result = new EnvironmentManifest
                {
                    CreatedAt = DateTimeOffset.Now,
                    LauncherVersion = AppInfo.Version,
                    SourceName = sourceName,
                    Ymm4Version = ymm4Version,
                    Paths = selected,
                    Plugins = plan.Plugins,
                    FileCount = plan.Files.Count,
                    TotalBytes = total,
                };
                var manifestEntry = archive.CreateEntry(EnvironmentManifest.FileName, CompressionLevel.Optimal);
                await using (var output = manifestEntry.Open())
                {
                    await JsonSerializer.SerializeAsync(output, result, JsonFileStore.Options, cancellationToken).ConfigureAwait(false);
                }

                plan = plan with { Result = result };
            }

            File.Move(temporary, destination, overwrite: true);
            Log.Info($"環境を書き出しました: {destination}（{plan.Files.Count} ファイル）");
            return plan.Result!;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            throw new LauncherException($"書き出せませんでした。保存先と空き容量を確認してください: {exception.Message}", exception);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    public static async Task<EnvironmentManifest> ReadManifestAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var entry = archive.GetEntry(EnvironmentManifest.FileName)
                ?? throw new LauncherException($"{EnvironmentManifest.Extension} の形式ではありません（{EnvironmentManifest.FileName} がありません）。");
            await using var stream = entry.Open();
            var manifest = await JsonSerializer.DeserializeAsync<EnvironmentManifest>(stream, JsonFileStore.Options, cancellationToken).ConfigureAwait(false)
                ?? throw new LauncherException($"{EnvironmentManifest.FileName} が空です。");
            if (manifest.SchemaVersion > EnvironmentManifest.CurrentSchemaVersion)
            {
                throw new LauncherException("新しい形式で書き出されたファイルです。YMM4 Launcherを更新してください。");
            }

            return manifest with { Plugins = manifest.Plugins.Where(plugin => PluginSourceInfo.IsValidId(plugin.Id)).ToArray() };
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            throw new LauncherException($"ファイルが壊れているか、{EnvironmentManifest.Extension} の形式ではありません。", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LauncherException($"ファイルを読めませんでした: {exception.Message}", exception);
        }
    }

    public static async Task<RestorePlan> PlanRestoreAsync(string archivePath, string instancePath, CancellationToken cancellationToken = default)
    {
        var manifest = await ReadManifestAsync(archivePath, cancellationToken).ConfigureAwait(false);
        using var archive = ZipFile.OpenRead(archivePath);
        var files = new List<string>();
        var overwrites = new List<string>();
        foreach (var entry in archive.Entries)
        {
            if (!IsRestorableEntry(entry))
            {
                continue;
            }

            var relative = Normalize(entry.FullName);
            files.Add(relative);
            if (File.Exists(ResolveTarget(instancePath, relative)))
            {
                overwrites.Add(relative);
            }
        }

        return new RestorePlan(manifest, files, overwrites);
    }

    // 上書きするファイルは先に YMM4 のフォルダの .ymm4launcher-restore-backup にコピーしてから書く
    public static async Task<RestoreFilesResult> RestoreFilesAsync(
        string archivePath,
        string instancePath,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Ymm4Folder.IsYmm4Folder(instancePath))
        {
            throw new LauncherException($"YMM4のフォルダが見つかりません: {instancePath}");
        }

        string? backupRoot = null;
        var written = 0;
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var entries = archive.Entries.Where(IsRestorableEntry).ToList();
            if (entries.Sum(entry => entry.Length) > MaxExtractedBytes)
            {
                throw new LauncherException("展開後のサイズが大きすぎるため中止しました。");
            }

            for (var index = 0; index < entries.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = entries[index];
                var relative = Normalize(entry.FullName);
                var target = ResolveTarget(instancePath, relative);
                if (File.Exists(target))
                {
                    backupRoot ??= Path.Combine(instancePath, RestoreBackupDirectoryName, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    var backup = Path.Combine(backupRoot, relative.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Copy(target, backup, overwrite: true);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var temporary = target + ".ymm4launcher-part";
                await using (var input = entry.Open())
                await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                }

                File.Move(temporary, target, overwrite: true);
                File.SetLastWriteTime(target, entry.LastWriteTime.LocalDateTime);
                written++;
                progress?.Report(new ArchiveProgress(index + 1, entries.Count, relative));
            }
        }
        catch (InvalidDataException exception)
        {
            throw new LauncherException($"ファイルが壊れているか、{EnvironmentManifest.Extension} の形式ではありません。", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LauncherException(
                $"復元の途中で失敗しました（{written} ファイルを書き込み済み）。上書き前のファイルは {backupRoot ?? "（まだ上書きしていません）"} にあります: {exception.Message}",
                exception);
        }

        Log.Info($"環境を復元しました: {archivePath} -> {instancePath}（{written} ファイル、上書き前の退避: {backupRoot ?? "なし"}）");
        return new RestoreFilesResult(written, backupRoot);
    }

    // 復元したプラグインのファイルに合わせて、ランチャーの記録を書き足す
    public static async Task RegisterIncludedPluginsAsync(string instancePath, EnvironmentManifest manifest, CancellationToken cancellationToken = default)
    {
        var installed = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
        var changed = false;
        foreach (var plugin in manifest.Plugins.Where(plugin => plugin is { Mode: PluginRestoreMode.Included, Managed: true }))
        {
            var directory = PluginFolders.GetInstallDirectory(instancePath, plugin.Id, plugin.Disabled);
            installed = installed.With(plugin.ToRecord(PluginInstaller.ListFiles(directory, plugin.Id)));
            changed = true;
        }

        if (changed)
        {
            await InstalledManifestStore.SaveAsync(instancePath, installed, cancellationToken).ConfigureAwait(false);
        }
    }

    internal sealed record ExportPlan(IReadOnlyList<string> Files, IReadOnlyList<EnvironmentPlugin> Plugins, EnvironmentManifest? Result = null);

    internal static ExportPlan PlanExport(string instancePath, InstalledManifest manifest, IReadOnlyList<string> selected, ExportOptions options)
    {
        var user = Path.Combine(instancePath, UserDirectoryName);
        var files = new List<string>();
        var plugins = new Dictionary<string, EnvironmentPlugin>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(user, "*", SearchOption.AllDirectories))
        {
            var relative = Normalize(Path.GetRelativePath(instancePath, file));
            if (!IsSelected(relative, selected))
            {
                continue;
            }

            if (!relative.StartsWith(PluginPrefix, StringComparison.OrdinalIgnoreCase))
            {
                files.Add(relative);
                continue;
            }

            var pluginKey = GetPluginKey(relative[PluginPrefix.Length..], out var isLauncherFile, out var disabled);
            if (isLauncherFile)
            {
                continue;
            }

            var record = manifest.Find(pluginKey);
            var mode = record is { Source: PluginSource.Github, Repository: not null, Version: not null } && options.RedownloadGitHubPlugins
                ? PluginRestoreMode.Redownload
                : record is { Source: PluginSource.Github } || options.IncludeOtherPlugins ? PluginRestoreMode.Included : PluginRestoreMode.Skipped;
            if (mode == PluginRestoreMode.Included)
            {
                files.Add(relative);
            }

            if (!plugins.ContainsKey(pluginKey))
            {
                plugins[pluginKey] = record is null
                    ? new EnvironmentPlugin { Id = ToSafeId(pluginKey), Name = pluginKey, Managed = false, Disabled = disabled, Source = PluginSource.Local, Mode = mode }
                    : new EnvironmentPlugin
                    {
                        Id = record.Id,
                        Name = record.Name,
                        Version = record.Version,
                        Source = record.Source,
                        Repository = record.Repository,
                        PageUrl = record.PageUrl,
                        AssetName = record.AssetName,
                        Sha256 = record.Sha256,
                        Pinned = record.Pinned,
                        Disabled = record.Disabled,
                        Mode = mode,
                    };
            }
        }

        files.Sort(StringComparer.Ordinal);
        return new ExportPlan(files, plugins.Values.OrderBy(plugin => plugin.Id, StringComparer.Ordinal).ToArray());
    }

    internal static string Normalize(string path) => path.Replace('\\', '/').Trim('/');

    private static EnvironmentNode BuildNode(DirectoryInfo directory, string relative, int depth)
    {
        var children = new List<EnvironmentNode>();
        long size = 0;
        foreach (var child in directory.EnumerateDirectories().OrderBy(child => child.Name, StringComparer.OrdinalIgnoreCase))
        {
            var childRelative = $"{relative}/{child.Name}";
            if (IsLauncherWorkPath(childRelative))
            {
                continue;
            }

            if (depth < TreeDepth)
            {
                var node = BuildNode(child, childRelative, depth + 1);
                children.Add(node);
                size += node.Size;
            }
            else
            {
                var childSize = DirectorySize(child);
                children.Add(new EnvironmentNode(childRelative, child.Name, true, childSize, []));
                size += childSize;
            }
        }

        foreach (var file in directory.EnumerateFiles().OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase))
        {
            var fileRelative = $"{relative}/{file.Name}";
            if (IsLauncherWorkPath(fileRelative))
            {
                continue;
            }

            children.Add(new EnvironmentNode(fileRelative, file.Name, false, file.Length, []));
            size += file.Length;
        }

        return new EnvironmentNode(relative, directory.Name, true, size, children);
    }

    private static long DirectorySize(DirectoryInfo directory)
    {
        try
        {
            return directory.EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Debug($"サイズを数えられませんでした: {directory.FullName}: {exception.Message}");
            return 0;
        }
    }

    // バックアップと一時フォルダと記録ファイルは書き出さない。無効にしたプラグインはプラグインとして扱うため残す
    private static bool IsLauncherWorkPath(string relative)
    {
        if (!relative.StartsWith(PluginPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var first = relative[PluginPrefix.Length..].Split('/')[0];
        return PluginFolders.IsLauncherEntry(first) && !string.Equals(first, PluginFolders.DisabledDirectoryName, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetPluginKey(string pluginRelative, out bool isLauncherFile, out bool disabled)
    {
        var parts = pluginRelative.Split('/');
        disabled = false;
        isLauncherFile = false;
        if (string.Equals(parts[0], PluginFolders.DisabledDirectoryName, StringComparison.OrdinalIgnoreCase))
        {
            disabled = true;
            if (parts.Length < 3)
            {
                isLauncherFile = true;
                return string.Empty;
            }

            return parts[1];
        }

        if (PluginFolders.IsLauncherEntry(parts[0]))
        {
            isLauncherFile = true;
            return string.Empty;
        }

        // 直下に置かれたDLLは、ファイル名をキーにする
        return parts.Length == 1 ? Path.GetFileNameWithoutExtension(parts[0]) : parts[0];
    }

    private static string ToSafeId(string key) => PluginSourceInfo.IsValidId(key.ToLowerInvariant())
        ? key.ToLowerInvariant()
        : PluginInstaller.CreateLocalId(key);

    private static bool IsSelected(string relative, IReadOnlyList<string> selected) =>
        selected.Any(path => string.Equals(relative, path, StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase));

    private static bool IsUserPath(string path) =>
        (path == UserDirectoryName || path.StartsWith(UserDirectoryName + "/", StringComparison.OrdinalIgnoreCase))
        && !path.Split('/').Any(part => part is "." or "..");

    private static bool IsRestorableEntry(ZipArchiveEntry entry)
    {
        var relative = Normalize(entry.FullName);
        if (entry.FullName.EndsWith('/') || relative == EnvironmentManifest.FileName)
        {
            return false;
        }

        if (!IsUserPath(relative) || relative == UserDirectoryName)
        {
            Log.Warning($"user フォルダの外を指すため復元しません: {entry.FullName}");
            return false;
        }

        if (IsLauncherWorkPath(relative) || string.Equals(relative, PluginPrefix + PluginFolders.ManifestFileName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static string ResolveTarget(string instancePath, string relative)
    {
        var root = Path.GetFullPath(instancePath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!target.StartsWith(root + UserDirectoryName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new LauncherException($"user フォルダの外を指すファイルが含まれているため中止しました: {relative}");
        }

        return target;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Debug($"一時ファイルを消せませんでした: {path}: {exception.Message}");
        }
    }
}
