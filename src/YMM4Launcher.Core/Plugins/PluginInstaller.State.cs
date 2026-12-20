using System.Text.Json;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Storage;

namespace YMM4Launcher.Core.Plugins;

public sealed record PluginBackup(string Label, string Path, DateTime CreatedAt, InstalledPluginRecord? Record)
{
    public string? Version => Record?.Version ?? (Label is "unmanaged" or "unknown" ? null : Label);
}

// 無効化・バージョン固定・元に戻すの処理
public sealed partial class PluginInstaller
{
    private const string BackupRecordExtension = ".record.json";

    public static IReadOnlyList<PluginBackup> ListBackups(string instancePath, string id)
    {
        var root = PluginFolders.GetBackupDirectory(instancePath, id);
        if (!Directory.Exists(root))
        {
            return [];
        }

        return new DirectoryInfo(root).GetDirectories()
            .OrderByDescending(directory => directory.LastWriteTimeUtc)
            .Select(directory => new PluginBackup(directory.Name, directory.FullName, directory.LastWriteTime, ReadBackupRecord(directory.FullName)))
            .ToArray();
    }

    // 無効にしたプラグインは .ymm4launcher-disabled に移す。YMM4は user\plugin の直下のフォルダだけを読み込む前提
    public async Task<InstalledPluginRecord> SetDisabledAsync(string instancePath, string id, bool disabled, CancellationToken cancellationToken = default)
    {
        ValidateInstance(instancePath);
        processes.EnsureNotRunning(instancePath);
        var gate = GetLock(instancePath);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
            var record = manifest.Find(id) ?? throw new LauncherException($"ランチャーで管理しているプラグインではありません: {id}");
            if (record.Disabled == disabled)
            {
                return record;
            }

            var from = PluginFolders.GetInstallDirectory(instancePath, record.Id, record.Disabled);
            var to = PluginFolders.GetInstallDirectory(instancePath, record.Id, disabled);
            if (Directory.Exists(to))
            {
                throw new LauncherException($"移動先に同じ名前のフォルダがあります。手動で整理してください: {to}");
            }

            var moved = false;
            try
            {
                if (Directory.Exists(from))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    Directory.Move(from, to);
                    moved = true;
                }

                var updated = record with { Disabled = disabled };
                await InstalledManifestStore.SaveAsync(instancePath, manifest.With(updated), CancellationToken.None).ConfigureAwait(false);
                if (!disabled)
                {
                    DeleteIfEmpty(PluginFolders.GetDisabledRoot(instancePath));
                }

                Log.Info($"プラグインを{(disabled ? "無効" : "有効")}にしました: {record.Id}");
                return updated;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (moved)
                {
                    TryMoveBack(to, from);
                }

                throw new LauncherException($"切り替えられませんでした。フォルダを開いていないか確認してください: {exception.Message}", exception);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<InstalledPluginRecord> SetPinnedAsync(string instancePath, string id, bool pinned, CancellationToken cancellationToken = default)
    {
        ValidateInstance(instancePath);
        var gate = GetLock(instancePath);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
            var record = manifest.Find(id) ?? throw new LauncherException($"ランチャーで管理しているプラグインではありません: {id}");
            var updated = record with { Pinned = pinned };
            await InstalledManifestStore.SaveAsync(instancePath, manifest.With(updated), cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    // いちばん新しいバックアップと入れ替える。戻した直後に自動更新で上書きされないよう、バージョンを固定する
    public async Task<InstalledPluginRecord> RollbackAsync(string instancePath, string id, CancellationToken cancellationToken = default)
    {
        ValidateInstance(instancePath);
        processes.EnsureNotRunning(instancePath);
        var gate = GetLock(instancePath);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manifest = await InstalledManifestStore.LoadAsync(instancePath, cancellationToken).ConfigureAwait(false);
            var record = manifest.Find(id) ?? throw new LauncherException($"ランチャーで管理しているプラグインではありません: {id}");
            var backup = ListBackups(instancePath, record.Id).FirstOrDefault()
                ?? throw new LauncherException("戻せる前の版がありません。");
            var target = PluginFolders.GetInstallDirectory(instancePath, record.Id, record.Disabled);
            var restoring = Path.Combine(PluginFolders.GetStagingRoot(instancePath), Guid.NewGuid().ToString("N"));

            string? current = null;
            var stagedBackup = false;
            try
            {
                // 先にバックアップを取り出しておく。今の版を退避したときに、古いバックアップの整理で消えないようにするため
                Directory.CreateDirectory(Path.GetDirectoryName(restoring)!);
                Directory.Move(backup.Path, restoring);
                stagedBackup = true;
                if (Directory.Exists(target))
                {
                    current = MoveToBackup(instancePath, record.Id, record.Version ?? "unknown", target, record);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Directory.Move(restoring, target);
                stagedBackup = false;
                DeleteBackupRecord(backup.Path);

                var source = backup.Record ?? record with { Version = backup.Version, Sha256 = null, AssetName = null };
                var restored = source with
                {
                    Id = record.Id,
                    Files = ListFiles(target, record.Id),
                    InstalledAt = DateTimeOffset.Now,
                    Pinned = true,
                    Disabled = record.Disabled,
                };
                await InstalledManifestStore.SaveAsync(instancePath, manifest.With(restored), CancellationToken.None).ConfigureAwait(false);
                Log.Info($"前の版に戻しました: {record.Id} {record.Version} -> {restored.Version}");
                return restored;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (stagedBackup)
                {
                    TryMoveBack(restoring, backup.Path);
                }

                RestoreBackup(current, target);
                throw new LauncherException($"前の版に戻せませんでした。フォルダを開いていないか確認してください: {exception.Message}", exception);
            }
            finally
            {
                DeleteIfEmpty(PluginFolders.GetStagingRoot(instancePath));
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static void WriteBackupRecord(string backupPath, InstalledPluginRecord record)
    {
        try
        {
            File.WriteAllText(backupPath + BackupRecordExtension, JsonSerializer.Serialize(record, JsonFileStore.Options));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 記録がなくてもフォルダ名からバージョンは分かるため、退避自体は続ける
            Log.Warning($"バックアップの記録を書けませんでした: {backupPath}", exception);
        }
    }

    private static InstalledPluginRecord? ReadBackupRecord(string backupPath)
    {
        var path = backupPath + BackupRecordExtension;
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<InstalledPluginRecord>(File.ReadAllText(path), JsonFileStore.Options) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning($"バックアップの記録を読めませんでした: {path}", exception);
            return null;
        }
    }

    private static void DeleteBackupRecord(string backupPath)
    {
        try
        {
            File.Delete(backupPath + BackupRecordExtension);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Debug($"バックアップの記録を消せませんでした: {backupPath}: {exception.Message}");
        }
    }

    private static void TryMoveBack(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error($"移動を戻せませんでした。手動で戻してください: {from} -> {to}", exception);
        }
    }
}
