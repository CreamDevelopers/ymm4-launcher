using System.Security.Cryptography;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Net;

namespace YMM4Launcher.Core.Plugins;

public sealed record DownloadedPackage(string Path, string Sha256, long Size);

public sealed class PackageDownloader
{
    public const long MaxPackageBytes = 1024L * 1024 * 1024;

    private readonly FileDownloader downloader;
    private readonly string downloadDirectory;

    public PackageDownloader(FileDownloader downloader, string downloadDirectory)
    {
        this.downloader = downloader;
        this.downloadDirectory = downloadDirectory;
    }

    // expectedSha256 が指定されていれば、一致しないファイルは使わずに中止する。
    // 同じハッシュのファイルを前にダウンロードしていれば、それを使い回す
    public async Task<DownloadedPackage> DownloadAsync(
        string url,
        string assetName,
        string? expectedSha256,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var fileName = SanitizeFileName(assetName);
        var expected = string.IsNullOrWhiteSpace(expectedSha256) ? null : FileDownloader.NormalizeSha256(expectedSha256);

        if (expected is not null)
        {
            var cached = Path.Combine(downloadDirectory, expected, fileName);
            if (File.Exists(cached))
            {
                var hash = await ComputeSha256Async(cached, cancellationToken).ConfigureAwait(false);
                if (hash == expected)
                {
                    Log.Info($"ダウンロード済みのファイルを使います: {cached}");
                    return new DownloadedPackage(cached, hash, new FileInfo(cached).Length);
                }

                File.Delete(cached);
            }
        }

        Directory.CreateDirectory(downloadDirectory);
        var partial = Path.Combine(downloadDirectory, $"{Guid.NewGuid():N}.part");
        try
        {
            DownloadResult result;
            await using (var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                result = await downloader.DownloadAsync(url, stream, MaxPackageBytes, progress, cancellationToken).ConfigureAwait(false);
            }

            if (expected is not null && result.Sha256 != expected)
            {
                throw new LauncherException("ダウンロードしたファイルがプラグイン一覧の記録と一致しないため、インストールを中止しました。配布元でファイルが差し替えられた可能性があります。時間をおいて一覧を再読み込みしてください。");
            }

            var finalDirectory = Path.Combine(downloadDirectory, result.Sha256);
            Directory.CreateDirectory(finalDirectory);
            var finalPath = Path.Combine(finalDirectory, fileName);
            File.Move(partial, finalPath, overwrite: true);
            Log.Info($"ダウンロードしました: {url} -> {finalPath} ({result.Size} バイト)");
            return new DownloadedPackage(finalPath, result.Sha256, result.Size);
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    public static string SanitizeFileName(string name)
    {
        var fileName = name.Replace('\\', '/').Split('/').Last();
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            fileName = fileName.Replace(invalid, '_');
        }

        return string.IsNullOrWhiteSpace(fileName) || fileName is "." or ".." ? "package.zip" : fileName;
    }
}
