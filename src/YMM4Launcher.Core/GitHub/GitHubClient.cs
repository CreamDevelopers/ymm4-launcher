using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Plugins;

namespace YMM4Launcher.Core.GitHub;

public class GitHubApiException : LauncherException
{
    public GitHubApiException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode? StatusCode { get; }
}

public sealed class GitHubRateLimitException : GitHubApiException
{
    public GitHubRateLimitException(DateTimeOffset? resetAt)
        : base(CreateMessage(resetAt), HttpStatusCode.Forbidden)
    {
        ResetAt = resetAt;
    }

    public DateTimeOffset? ResetAt { get; }

    private static string CreateMessage(DateTimeOffset? resetAt)
    {
        var when = resetAt is { } value ? $"{value.ToLocalTime():HH:mm}以降に" : "しばらくしてから";
        return $"GitHubのAPIの利用回数の上限に達しました。{when}もう一度試すか、設定でGitHubのトークンを登録してください。";
    }
}

public sealed class GitHubClient
{
    public const string ApiBaseUrl = "https://api.github.com/";

    private const int MaxAttempts = 3;
    private const int SearchPageSize = 100;

    // GitHubの検索APIは1000件までしか返さない
    private const int SearchResultLimit = 1000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient httpClient;
    private readonly string? token;

    public GitHubClient(HttpClient httpClient, string? token = null)
    {
        this.httpClient = httpClient;
        this.token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
    }

    public static HttpClient CreateHttpClient(string userAgent, TimeSpan? timeout = null)
    {
        var client = new HttpClient
        {
            BaseAddress = new Uri(ApiBaseUrl),
            Timeout = timeout ?? TimeSpan.FromSeconds(60),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return client;
    }

    // リポジトリが存在しない・非公開になった場合は null を返す
    public async Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(GitHubRepository repository, int count = 30, CancellationToken cancellationToken = default)
    {
        var path = $"repos/{Uri.EscapeDataString(repository.Owner)}/{Uri.EscapeDataString(repository.Name)}/releases?per_page={Math.Clamp(count, 1, 100)}";
        return await GetAsync<List<GitHubRelease>>(path, allowNotFound: true, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GitHubRepositoryInfo?> GetRepositoryAsync(GitHubRepository repository, CancellationToken cancellationToken = default)
    {
        var path = $"repos/{Uri.EscapeDataString(repository.Owner)}/{Uri.EscapeDataString(repository.Name)}";
        return await GetAsync<GitHubRepositoryInfo>(path, allowNotFound: true, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<GitHubRepositoryInfo>> SearchRepositoriesByTopicAsync(string topic, CancellationToken cancellationToken = default)
    {
        var results = new List<GitHubRepositoryInfo>();
        for (var page = 1; page * SearchPageSize <= SearchResultLimit; page++)
        {
            var query = Uri.EscapeDataString($"topic:{topic}");
            var path = $"search/repositories?q={query}&sort=updated&order=desc&per_page={SearchPageSize}&page={page}";
            var result = await GetAsync<GitHubSearchResult>(path, allowNotFound: false, cancellationToken).ConfigureAwait(false);
            if (result is null || result.Items.Count == 0)
            {
                break;
            }

            results.AddRange(result.Items);
            if (results.Count >= result.TotalCount || result.Items.Count < SearchPageSize)
            {
                break;
            }
        }

        return results;
    }

    private async Task<T?> GetAsync<T>(string path, bool allowNotFound, CancellationToken cancellationToken)
        where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            HttpResponseMessage response;
            try
            {
                response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException exception) when (attempt < MaxAttempts)
            {
                Log.Warning($"GitHubへの接続に失敗したため再試行します ({attempt}/{MaxAttempts}): {path}: {exception.Message}");
                await Task.Delay(RetryDelay(attempt), cancellationToken).ConfigureAwait(false);
                continue;
            }
            catch (HttpRequestException exception)
            {
                throw new GitHubApiException("GitHubに接続できませんでした。ネットワークの接続を確認してください。", null, exception);
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt < MaxAttempts)
                {
                    Log.Warning($"GitHubの応答がタイムアウトしたため再試行します ({attempt}/{MaxAttempts}): {path}");
                    continue;
                }

                throw new GitHubApiException("GitHubの応答がありませんでした。時間をおいてもう一度試してください。", null, exception);
            }

            using (response)
            {
                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
                    }
                    catch (JsonException exception)
                    {
                        throw new GitHubApiException("GitHubから想定と違う形式の応答が返りました。", response.StatusCode, exception);
                    }
                }

                if (response.StatusCode == HttpStatusCode.NotFound && allowNotFound)
                {
                    return null;
                }

                if (IsRateLimited(response, out var resetAt))
                {
                    throw new GitHubRateLimitException(resetAt);
                }

                if ((int)response.StatusCode >= 500 && attempt < MaxAttempts)
                {
                    Log.Warning($"GitHubがエラー {(int)response.StatusCode} を返したため再試行します ({attempt}/{MaxAttempts}): {path}");
                    await Task.Delay(RetryDelay(attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    throw new GitHubApiException("GitHubのトークンが無効です。設定でトークンを確認してください。", response.StatusCode);
                }

                throw new GitHubApiException($"GitHubがエラー {(int)response.StatusCode} を返しました。時間をおいてもう一度試してください。", response.StatusCode);
            }
        }
    }

    private static bool IsRateLimited(HttpResponseMessage response, out DateTimeOffset? resetAt)
    {
        resetAt = null;
        if (response.StatusCode != HttpStatusCode.Forbidden && response.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return false;
        }

        if (response.Headers.TryGetValues("x-ratelimit-reset", out var values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            resetAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
        }

        var remainingIsZero = response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining) && remaining.FirstOrDefault() == "0";
        return remainingIsZero || response.StatusCode == HttpStatusCode.TooManyRequests || response.Headers.RetryAfter is not null;
    }

    private static TimeSpan RetryDelay(int attempt) => TimeSpan.FromSeconds(Math.Pow(2, attempt));
}
