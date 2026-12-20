using System.IO.Compression;

namespace YMM4Launcher.Core.Plugins;

public static class PackageExtractor
{
    // 展開後の合計サイズの上限。極端に圧縮されたzipでディスクを埋めないため
    public const long MaxExtractedBytes = 4L * 1024 * 1024 * 1024;

    public static bool IsArchive(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Equals(".ymme", StringComparison.OrdinalIgnoreCase) || extension.Equals(".zip", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSupported(string fileName) => AssetSelector.IsInstallable(fileName);

    // パッケージを空のフォルダ destination に展開する。
    // zipの中が1つのフォルダだけのときは、その中身を destination の直下に出す
    public static async Task ExtractAsync(string packagePath, string destination, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(packagePath))
        {
            throw new LauncherException($"ファイルが見つかりません: {packagePath}");
        }

        if (!IsSupported(packagePath))
        {
            throw new LauncherException($"対応していない形式です。.ymme、.zip、.dll のファイルを選んでください: {Path.GetFileName(packagePath)}");
        }

        Directory.CreateDirectory(destination);
        if (!IsArchive(packagePath))
        {
            File.Copy(packagePath, Path.Combine(destination, Path.GetFileName(packagePath)));
            return;
        }

        await ExtractArchiveAsync(packagePath, destination, cancellationToken).ConfigureAwait(false);
        FlattenSingleFolder(destination);

        // zipの中に.ymmeだけが入っている配布形式もあるため、その場合は中の.ymmeを展開し直す
        var files = Directory.GetFiles(destination, "*", SearchOption.AllDirectories);
        if (!files.Any(IsDll) && files.Count(file => file.EndsWith(".ymme", StringComparison.OrdinalIgnoreCase)) == 1)
        {
            var inner = files.Single(file => file.EndsWith(".ymme", StringComparison.OrdinalIgnoreCase));
            var nested = destination + ".inner";
            try
            {
                await ExtractArchiveAsync(inner, nested, cancellationToken).ConfigureAwait(false);
                FlattenSingleFolder(nested);
                Directory.Delete(destination, recursive: true);
                Directory.Move(nested, destination);
            }
            finally
            {
                if (Directory.Exists(nested))
                {
                    Directory.Delete(nested, recursive: true);
                }
            }
        }

        if (!Directory.EnumerateFiles(destination, "*.dll", SearchOption.AllDirectories).Any())
        {
            throw new LauncherException($"プラグインのファイル（.dll）が入っていません: {Path.GetFileName(packagePath)}。配布ページで正しいファイルか確認してください。");
        }
    }

    private static async Task ExtractArchiveAsync(string packagePath, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destination);
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        long total = 0;
        try
        {
            using var archive = ZipFile.OpenRead(packagePath);
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = Path.GetFullPath(Path.Combine(root, entry.FullName));

                // zip内のパスに .. や絶対パスを含めて展開先の外へ書き込む攻撃を防ぐ
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    throw new LauncherException($"展開先の外を指すファイルが含まれているため中止しました: {entry.FullName}");
                }

                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                total += entry.Length;
                if (total > MaxExtractedBytes)
                {
                    throw new LauncherException("展開後のサイズが大きすぎるため中止しました。");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using var input = entry.Open();
                await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (InvalidDataException exception)
        {
            throw new LauncherException($"ファイルが壊れているか、zip形式ではありません: {Path.GetFileName(packagePath)}", exception);
        }
    }

    private static void FlattenSingleFolder(string destination)
    {
        while (true)
        {
            var files = Directory.GetFiles(destination);
            var directories = Directory.GetDirectories(destination);
            if (files.Length != 0 || directories.Length != 1)
            {
                return;
            }

            var inner = directories[0];
            var temporary = destination + ".flatten";
            Directory.Move(inner, temporary);
            Directory.Delete(destination);
            Directory.Move(temporary, destination);
        }
    }

    private static bool IsDll(string path) => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
}
