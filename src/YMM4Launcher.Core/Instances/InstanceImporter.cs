using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.FileSystem;

namespace YMM4Launcher.Core.Instances;

// 既存のYMM4を別の場所へ複製する。元のフォルダは変更しない
public static class InstanceImporter
{
    public static async Task<string> CopyAsync(
        string sourceFolder,
        string destinationFolder,
        IProgress<CopyProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Ymm4Folder.IsYmm4Folder(sourceFolder))
        {
            throw new LauncherException($"{Ymm4Folder.ExecutableName} がないフォルダはコピーできません: {sourceFolder}");
        }

        if (string.IsNullOrWhiteSpace(destinationFolder))
        {
            throw new LauncherException("コピー先のフォルダを指定してください。");
        }

        var source = Ymm4Folder.NormalizePath(sourceFolder);
        var destination = Ymm4Folder.NormalizePath(destinationFolder);

        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            throw new LauncherException("コピー元とコピー先が同じフォルダです。");
        }

        if (destination.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new LauncherException("コピー元のフォルダの中にはコピーできません。");
        }

        if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
        {
            throw new LauncherException($"コピー先のフォルダが空ではありません: {destination}");
        }

        var parent = Path.GetDirectoryName(destination) ?? throw new LauncherException($"コピー先のフォルダが正しくありません: {destination}");
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, $".{Path.GetFileName(destination)}.ymm4launcher-copy-{Guid.NewGuid():N}");

        try
        {
            await DirectoryCopier.CopyAsync(source, staging, progress, cancellationToken).ConfigureAwait(false);
            if (Directory.Exists(destination))
            {
                Directory.Delete(destination);
            }

            Directory.Move(staging, destination);
            Log.Info($"YMM4をコピーしました: {source} -> {destination}");
            return destination;
        }
        catch (OperationCanceledException)
        {
            DirectoryCopier.DeleteQuietly(staging);
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DirectoryCopier.DeleteQuietly(staging);
            throw new LauncherException($"YMM4をコピーできませんでした: {exception.Message}", exception);
        }
    }
}
