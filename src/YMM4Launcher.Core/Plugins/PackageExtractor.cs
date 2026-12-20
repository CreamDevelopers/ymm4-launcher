using YMM4Launcher.Core.FileSystem;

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

    private static Task ExtractArchiveAsync(string packagePath, string destination, CancellationToken cancellationToken) =>
        SafeZip.ExtractAsync(packagePath, destination, MaxExtractedBytes, null, cancellationToken);

    private static void FlattenSingleFolder(string destination) => SafeZip.FlattenSingleFolder(destination);

    private static bool IsDll(string path) => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
}
