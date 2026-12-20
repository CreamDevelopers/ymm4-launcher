using System.Collections.Concurrent;
using System.Text;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.FileSystem;
using YMM4Launcher.Core.Instances;

namespace YMM4Launcher.Core.Plugins;

public sealed record PluginPackageInfo
{
    public required string Id { get; init; }

    public string? Name { get; init; }

    public string? Version { get; init; }

    public PluginSource Source { get; init; }

    public string? Repository { get; init; }

    public string? PageUrl { get; init; }

    public string? AssetName { get; init; }

    public string? Sha256 { get; init; }
}

public sealed record AdoptRequest
{
    public required string Id { get; init; }

    public string? Name { get; init; }

    public string? Version { get; init; }

    public PluginSource Source { get; init; }

    public string? Repository { get; init; }

    public string? PageUrl { get; init; }
}

public sealed partial class PluginInstaller
{
    public const int BackupsToKeep = 3;

    // 同じYMM4の記録ファイルを同時に書き換えないよう、YMM4のフォルダごとに順番待ちさせる
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.OrdinalIgnoreCase);

    private readonly Ymm4ProcessService processes;

    public PluginInstaller(Ymm4ProcessService processes)
    {
        this.processes = processes;
    }

    // 一時フォルダに展開してから差し替える。差し替え前のフォルダはバックアップに移し、途中で失敗したら戻す
    public async Task<InstalledPluginRecord> InstallAsync(
        string instancePath,
        string packagePath,
        PluginPackageInfo package,
        CancellationToken cancellationToken = default)
    {
        ValidateInstance(instancePath);
        processes.EnsureNotRunning(instancePath);
        if (!PluginSourceInfo.IsValidId(package.Id))
        {
            throw new LauncherException($"プラグインのIDが正しくありません: {package.Id}");
        }

        var gate = GetLock(instancePath);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var stagingRoot = PluginFolders.GetStagingRoot(instancePath);
        var staging = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        try
        {
            var manifest = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
            var existing = manifest.Find(package.Id);
            var disabled = existing?.Disabled ?? false;
            var target = PluginFolders.GetInstallDirectory(instancePath, package.Id, disabled);

            await PackageExtractor.ExtractAsync(packagePath, staging, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            string? backup = null;
            try
            {
                if (Directory.Exists(target))
                {
                    backup = MoveToBackup(instancePath, package.Id, existing?.Version ?? "unmanaged", target, existing);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Directory.Move(staging, target);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                RestoreBackup(backup, target);
                throw new LauncherException($"プラグインのファイルを置けませんでした。YMM4やエクスプローラーでフォルダを開いていないか確認してください: {exception.Message}", exception);
            }

            var record = new InstalledPluginRecord
            {
                Id = package.Id,
                Name = package.Name,
                Version = package.Version,
                Source = package.Source,
                Repository = package.Repository,
                PageUrl = package.PageUrl,
                AssetName = package.AssetName,
                Sha256 = package.Sha256,
                Files = ListFiles(target, package.Id),
                InstalledAt = DateTimeOffset.Now,
                Pinned = existing?.Pinned ?? false,
                Disabled = disabled,
            };

            try
            {
                await InstalledManifestStore.SaveAsync(instancePath, manifest.With(record), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                DirectoryCopier.DeleteQuietly(target);
                RestoreBackup(backup, target);
                if (exception is OperationCanceledException)
                {
                    throw;
                }

                throw new LauncherException($"インストールの記録を保存できませんでした: {exception.Message}", exception);
            }

            Log.Info($"プラグインを入れました: {package.Id} {package.Version} -> {target}");
            return record;
        }
        finally
        {
            DirectoryCopier.DeleteQuietly(staging);
            DeleteIfEmpty(stagingRoot);
            gate.Release();
        }
    }

    // ファイルは消さずにバックアップへ移す。元に戻すときはバックアップから戻せる
    public async Task UninstallAsync(string instancePath, string id, CancellationToken cancellationToken = default)
    {
        ValidateInstance(instancePath);
        processes.EnsureNotRunning(instancePath);
        var gate = GetLock(instancePath);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
            var record = manifest.Find(id) ?? throw new LauncherException($"ランチャーで入れたプラグインではありません: {id}");
            var path = PluginFolders.GetInstallDirectory(instancePath, record.Id, record.Disabled);
            string? backup = null;
            try
            {
                if (Directory.Exists(path))
                {
                    backup = MoveToBackup(instancePath, record.Id, record.Version ?? "unknown", path, record);
                }

                await InstalledManifestStore.SaveAsync(instancePath, manifest.Without(record.Id), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                RestoreBackup(backup, path);
                throw new LauncherException($"プラグインを削除できませんでした。フォルダを開いていないか確認してください: {exception.Message}", exception);
            }

            Log.Info($"プラグインを削除しました（バックアップ: {backup}）: {record.Id}");
        }
        finally
        {
            gate.Release();
        }
    }

    // 手動で入れたプラグインを、ユーザーが選んだIDで管理下に入れる。フォルダはIDの名前に変える
    public async Task<InstalledPluginRecord> AdoptAsync(
        string instancePath,
        InstalledPlugin plugin,
        AdoptRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateInstance(instancePath);
        processes.EnsureNotRunning(instancePath);
        if (plugin.IsManaged)
        {
            throw new LauncherException($"すでにランチャーの管理下にあります: {plugin.DisplayName}");
        }

        var gate = GetLock(instancePath);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
            if (manifest.Find(request.Id) is not null)
            {
                throw new LauncherException($"このIDのプラグインはすでにランチャーで管理しています: {request.Id}");
            }

            var target = PluginFolders.GetInstallDirectory(instancePath, request.Id);
            var samePath = !plugin.IsFile && string.Equals(Path.GetFullPath(plugin.Path), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase);
            if (!samePath && (Directory.Exists(target) || File.Exists(target)))
            {
                throw new LauncherException($"同じ名前のフォルダがすでにあります: {target}");
            }

            var moved = false;
            try
            {
                if (plugin.IsFile)
                {
                    Directory.CreateDirectory(target);
                    File.Move(plugin.Path, Path.Combine(target, Path.GetFileName(plugin.Path)));
                    moved = true;
                }
                else if (!samePath)
                {
                    Directory.Move(plugin.Path, target);
                    moved = true;
                }

                var record = new InstalledPluginRecord
                {
                    Id = request.Id,
                    Name = request.Name ?? plugin.DisplayName,
                    Version = request.Version ?? plugin.Version,
                    Source = request.Source,
                    Repository = request.Repository,
                    PageUrl = request.PageUrl,
                    Files = ListFiles(target, request.Id),
                    InstalledAt = DateTimeOffset.Now,
                };
                await InstalledManifestStore.SaveAsync(instancePath, manifest.With(record), CancellationToken.None).ConfigureAwait(false);
                Log.Info($"手動で入れたプラグインを管理下に入れました: {plugin.Path} -> {request.Id}");
                return record;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (moved)
                {
                    UndoAdoptMove(plugin, target);
                }

                throw new LauncherException($"管理下に入れられませんでした。フォルダを開いていないか確認してください: {exception.Message}", exception);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    // 手元のファイルから入れるときのID。英数字を含まないファイル名ならハッシュを使う
    public static string CreateLocalId(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        var builder = new StringBuilder();
        foreach (var character in name)
        {
            builder.Append(char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_' ? character : '-');
        }

        var slug = builder.ToString().Trim('-', '.');
        if (!slug.Any(char.IsAsciiLetterOrDigit))
        {
            var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(name));
            slug = Convert.ToHexStringLower(hash)[..8];
        }

        return $"local.{slug}";
    }

    internal static string MoveToBackup(string instancePath, string id, string version, string source, InstalledPluginRecord? record = null)
    {
        var root = PluginFolders.GetBackupDirectory(instancePath, id);
        Directory.CreateDirectory(root);
        var label = SanitizeLabel(version);
        var destination = Path.Combine(root, label);
        for (var suffix = 2; Directory.Exists(destination); suffix++)
        {
            destination = Path.Combine(root, $"{label}-{suffix}");
        }

        Directory.Move(source, destination);
        Directory.SetLastWriteTime(destination, DateTime.Now);
        if (record is not null)
        {
            WriteBackupRecord(destination, record);
        }

        PruneBackups(root);
        return destination;
    }

    public static IReadOnlyList<string> ListFiles(string directory, string id)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => $"{id}/{Path.GetRelativePath(directory, file).Replace('\\', '/')}")
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static void PruneBackups(string root)
    {
        var old = new DirectoryInfo(root).GetDirectories()
            .OrderByDescending(directory => directory.LastWriteTimeUtc)
            .Skip(BackupsToKeep);
        foreach (var directory in old)
        {
            DirectoryCopier.DeleteQuietly(directory.FullName);
            DeleteBackupRecord(directory.FullName);
        }
    }

    private static void RestoreBackup(string? backup, string target)
    {
        if (backup is null || !Directory.Exists(backup))
        {
            return;
        }

        try
        {
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            Directory.Move(backup, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error($"バックアップから戻せませんでした。手動で戻してください: {backup} -> {target}", exception);
        }
    }

    private static void UndoAdoptMove(InstalledPlugin plugin, string target)
    {
        try
        {
            if (plugin.IsFile)
            {
                File.Move(Path.Combine(target, Path.GetFileName(plugin.Path)), plugin.Path);
                Directory.Delete(target);
            }
            else
            {
                Directory.Move(target, plugin.Path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error($"移動を戻せませんでした。手動で戻してください: {target} -> {plugin.Path}", exception);
        }
    }

    private static string SanitizeLabel(string version)
    {
        var label = string.IsNullOrWhiteSpace(version) ? "unknown" : version.Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            label = label.Replace(invalid, '_');
        }

        return label.Trim('.', ' ') is { Length: > 0 } trimmed ? trimmed : "unknown";
    }

    private static void DeleteIfEmpty(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Debug($"一時フォルダを消せませんでした: {directory}: {exception.Message}");
        }
    }

    private static void ValidateInstance(string instancePath)
    {
        if (!Ymm4Folder.IsYmm4Folder(instancePath))
        {
            throw new LauncherException($"YMM4のフォルダが見つかりません: {instancePath}");
        }
    }

    private static SemaphoreSlim GetLock(string instancePath) =>
        Locks.GetOrAdd(Ymm4Folder.NormalizePath(instancePath), _ => new SemaphoreSlim(1, 1));
}
