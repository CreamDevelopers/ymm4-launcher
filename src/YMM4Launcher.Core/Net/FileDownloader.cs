using System.Buffers;
using System.Net;
using System.Security.Cryptography;

namespace YMM4Launcher.Core.Net;

public sealed record DownloadResult(string Sha256, long Size);

public readonly record struct DownloadProgress(long BytesReceived, long? TotalBytes);

public sealed class FileDownloader
{
    private const int BufferSize = 81920;

    private readonly HttpClient httpClient;

    public FileDownloader(HttpClient httpClient)
    {
        this.httpClient = httpClient;
    }

    public static HttpClient CreateHttpClient(string userAgent, TimeSpan? timeout = null)
    {
        var client = new HttpClient { Timeout = timeout ?? TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return client;
    }

    public static string NormalizeSha256(string value)
    {
        var text = value.Trim();
        if (text.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            text = text["sha256:".Length..];
        }

        return text.ToLowerInvariant();
    }

    // 書き込みながらSHA-256を計算する。ハッシュだけが必要なら destination に Stream.Null を渡す
    public async Task<DownloadResult> DownloadAsync(
        string url,
        Stream destination,
        long? maxBytes = null,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new LauncherException($"ダウンロード先のURLが正しくありません: {url}");
        }

        HttpResponseMessage response;
        try
        {
            response = await httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new LauncherException("ダウンロードできませんでした。ネットワークの接続を確認してください。", exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LauncherException("ダウンロードがタイムアウトしました。時間をおいてもう一度試してください。", exception);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var detail = response.StatusCode == HttpStatusCode.NotFound ? "ファイルが見つかりません" : $"エラー {(int)response.StatusCode}";
                throw new LauncherException($"ダウンロードできませんでした（{detail}）。配布ページを確認してください。");
            }

            var total = response.Content.Headers.ContentLength;
            if (maxBytes is { } limit && total > limit)
            {
                throw new LauncherException($"ファイルが大きすぎるためダウンロードを中止しました（{total:N0} バイト）。");
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            long received = 0;
            try
            {
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                while (true)
                {
                    var read = await source.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    received += read;
                    if (maxBytes is { } max && received > max)
                    {
                        throw new LauncherException($"ファイルが大きすぎるためダウンロードを中止しました（{received:N0} バイト以上）。");
                    }

                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    progress?.Report(new DownloadProgress(received, total));
                }
            }
            catch (IOException exception) when (exception is not FileNotFoundException)
            {
                throw new LauncherException("ダウンロードが途中で切れました。もう一度試してください。", exception);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            return new DownloadResult(Convert.ToHexStringLower(hash.GetHashAndReset()), received);
        }
    }
}
