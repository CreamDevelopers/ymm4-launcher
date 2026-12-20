using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.FileSystem;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Net;
using YMM4Launcher.Core.Plugins;

namespace YMM4Launcher.Core.Instances;

public enum Ymm4Edition
{
    Full,
    Lite,
}

public sealed record Ymm4Package(string Name, string Url, string? Sha256, long Size);

public sealed record Ymm4Release(string Version, DateTimeOffset? PublishedAt, bool Prerelease, Ymm4Package? Full, Ymm4Package? Lite)
{
    public Ymm4Package? Get(Ymm4Edition edition) => edition == Ymm4Edition.Lite ? Lite : Full;
}

// YMM4の公式の配布元（作者のGitHubのリリース）から一覧を取る。ランチャーには同梱しない
public static class Ymm4Distribution
{
    public static readonly GitHubRepository Repository = new("manju-summoner", "YukkuriMovieMaker4");

    public static string ReleasesPageUrl => $"{Repository.Url}/releases";

    public static async Task<IReadOnlyList<Ymm4Release>> GetReleasesAsync(GitHubClient client, CancellationToken cancellationToken = default)
    {
        var releases = await client.GetReleasesAsync(Repository, 100, cancellationToken).ConfigureAwait(false)
            ?? throw new LauncherException($"YMM4の配布元が見つかりませんでした: {ReleasesPageUrl}");
        return releases
            .Select(FromGitHub)
            .OfType<Ymm4Release>()
            .OrderByDescending(release => release.PublishedAt ?? DateTimeOffset.MinValue)
            .ToArray();
    }

    public static Ymm4Release? FromGitHub(GitHubRelease release)
    {
        if (release.Draft || string.IsNullOrWhiteSpace(release.TagName))
        {
            return null;
        }

        Ymm4Package? full = null;
        Ymm4Package? lite = null;
        foreach (var asset in release.Assets)
        {
            if (!asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                || !asset.Name.StartsWith("YukkuriMovieMaker", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var package = new Ymm4Package(
                asset.Name,
                asset.BrowserDownloadUrl,
                string.IsNullOrWhiteSpace(asset.Digest) ? null : FileDownloader.NormalizeSha256(asset.Digest),
                asset.Size);
            if (Path.GetFileNameWithoutExtension(asset.Name).EndsWith("_Lite", StringComparison.OrdinalIgnoreCase))
            {
                lite ??= package;
            }
            else
            {
                full ??= package;
            }
        }

        if (full is null && lite is null)
        {
            return null;
        }

        return new Ymm4Release(ReleaseSelector.NormalizeVersion(release.TagName), release.PublishedAt, release.Prerelease, full, lite);
    }
}

public readonly record struct Ymm4InstallProgress(string Text, double? Fraction);

public sealed class Ymm4Installer
{
    // YMM4のzipは展開すると1GB前後になる。それを大きく超えるものは異常とみなす
    public const long MaxExtractedBytes = 8L * 1024 * 1024 * 1024;

    private const long MegaByte = 1024 * 1024;

    private readonly PackageDownloader downloader;

    public Ymm4Installer(PackageDownloader downloader)
    {
        this.downloader = downloader;
    }

    public static void ValidateDestination(string destination)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            throw new LauncherException("インストール先のフォルダを指定してください。");
        }

        var full = Path.GetFullPath(destination);
        if (Path.GetDirectoryName(full) is null)
        {
            throw new LauncherException("ドライブの直下にはインストールできません。フォルダを指定してください。");
        }

        if (File.Exists(full))
        {
            throw new LauncherException($"同じ名前のファイルがあります: {full}");
        }

        if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any())
        {
            throw new LauncherException($"インストール先のフォルダが空ではありません: {full}");
        }
    }

    // ダウンロードしたzipを同じドライブの一時フォルダに展開し、中身を確かめてからインストール先へ移す
    public async Task<string> InstallAsync(
        Ymm4Package package,
        string destination,
        IProgress<Ymm4InstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDestination(destination);
        var target = Ymm4Folder.NormalizePath(destination);
        var parent = Path.GetDirectoryName(target)!;

        var downloadProgress = new ThrottledProgress<DownloadProgress>(value => value.BytesReceived / MegaByte, value => progress?.Report(new Ymm4InstallProgress(
            value.TotalBytes is > 0
                ? $"ダウンロード中: {value.BytesReceived / 1024 / 1024} / {value.TotalBytes.Value / 1024 / 1024} MB"
                : $"ダウンロード中: {value.BytesReceived / 1024 / 1024} MB",
            value.TotalBytes is > 0 ? (double)value.BytesReceived / value.TotalBytes.Value : null)));
        var downloaded = await downloader.DownloadAsync(package.Url, package.Name, package.Sha256, downloadProgress, cancellationToken).ConfigureAwait(false);

        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, $".{Path.GetFileName(target)}.ymm4launcher-install-{Guid.NewGuid():N}");
        try
        {
            var extractProgress = new ThrottledProgress<ExtractProgress>(value => value.BytesWritten / MegaByte, value => progress?.Report(new Ymm4InstallProgress(
                $"展開中: {value.BytesWritten / 1024 / 1024} / {value.TotalBytes / 1024 / 1024} MB",
                value.TotalBytes > 0 ? (double)value.BytesWritten / value.TotalBytes : null)));
            await SafeZip.ExtractAsync(downloaded.Path, staging, MaxExtractedBytes, extractProgress, cancellationToken).ConfigureAwait(false);
            SafeZip.FlattenSingleFolder(staging);
            if (!Ymm4Folder.IsYmm4Folder(staging))
            {
                throw new LauncherException($"ダウンロードしたファイルに {Ymm4Folder.ExecutableName} が入っていません。配布ページを確認してください: {Ymm4Distribution.ReleasesPageUrl}");
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(target))
            {
                Directory.Delete(target);
            }

            Directory.Move(staging, target);
        }
        catch (OperationCanceledException)
        {
            DirectoryCopier.DeleteQuietly(staging);
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DirectoryCopier.DeleteQuietly(staging);
            throw new LauncherException($"YMM4を展開できませんでした。空き容量と書き込み権限を確認してください: {exception.Message}", exception);
        }
        catch (LauncherException)
        {
            DirectoryCopier.DeleteQuietly(staging);
            throw;
        }

        // YMM4のzipは500MB前後あるため、インストールが済んだら消して空き容量を戻す
        TryDelete(downloaded.Path);
        Log.Info($"YMM4をインストールしました: {package.Name} -> {target}");
        return target;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            var directory = Path.GetDirectoryName(path);
            if (directory is not null && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"ダウンロードしたファイルを消せませんでした: {path}", exception);
        }
    }
}

// 数百MBを数十KBごとに知らせると画面の更新が追いつかないため、キーが変わったときだけ知らせる
internal sealed class ThrottledProgress<T>(Func<T, long> key, Action<T> report) : IProgress<T>
{
    private long last = -1;

    public void Report(T value)
    {
        var current = key(value);
        if (Interlocked.Exchange(ref last, current) != current)
        {
            report(value);
        }
    }
}
