using System.IO.Compression;

namespace YMM4Launcher.Core.FileSystem;

public readonly record struct ExtractProgress(long BytesWritten, long TotalBytes);

public static class SafeZip
{
    // zip内のパスに .. や絶対パスを含めて展開先の外へ書き込む攻撃を防ぎ、展開後の合計サイズにも上限を設ける
    public static async Task ExtractAsync(
        string zipPath,
        string destination,
        long maxTotalBytes,
        IProgress<ExtractProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destination);
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var total = archive.Entries.Sum(entry => entry.Length);
            if (total > maxTotalBytes)
            {
                throw new LauncherException("展開後のサイズが大きすぎるため中止しました。");
            }

            long written = 0;
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    throw new LauncherException($"展開先の外を指すファイルが含まれているため中止しました: {entry.FullName}");
                }

                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using (var input = entry.Open())
                await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                }

                written += entry.Length;
                if (written > maxTotalBytes)
                {
                    throw new LauncherException("展開後のサイズが大きすぎるため中止しました。");
                }

                progress?.Report(new ExtractProgress(written, total));
            }
        }
        catch (InvalidDataException exception)
        {
            throw new LauncherException($"ファイルが壊れているか、zip形式ではありません: {Path.GetFileName(zipPath)}", exception);
        }
    }

    // zipの中身が1つのフォルダに入っているときは、その中身を直下に出す
    public static void FlattenSingleFolder(string destination)
    {
        while (true)
        {
            var files = Directory.GetFiles(destination);
            var directories = Directory.GetDirectories(destination);
            if (files.Length != 0 || directories.Length != 1)
            {
                return;
            }

            var temporary = destination + ".flatten";
            Directory.Move(directories[0], temporary);
            Directory.Delete(destination);
            Directory.Move(temporary, destination);
        }
    }
}
