using System.Net;
using System.Security.Cryptography;
using System.Text;
using YMM4Launcher.Core.Net;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Core.Storage;
using YMM4Launcher.Core.Tests.TestSupport;

namespace YMM4Launcher.Core.Tests.Plugins;

public class DownloadAndIndexTests : IDisposable
{
    private const string IndexUrl = "https://example.com/index.json";

    private readonly TempDirectory temp = new();

    public void Dispose() => temp.Dispose();

    private CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ハッシュが一致すればダウンロードしてキャッシュから再利用する()
    {
        var content = Encoding.UTF8.GetBytes("package");
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Bytes(content));
        var downloader = new PackageDownloader(new FileDownloader(new HttpClient(handler)), temp.Combine("downloads"));
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));

        var first = await downloader.DownloadAsync("https://example.com/a.ymme", "a.ymme", "sha256:" + sha.ToUpperInvariant(), null, Token);
        var second = await downloader.DownloadAsync("https://example.com/a.ymme", "a.ymme", sha, null, Token);

        Assert.Equal(sha, first.Sha256);
        Assert.Equal(first.Path, second.Path);
        Assert.Single(handler.Requests);
        Assert.Equal(content, await File.ReadAllBytesAsync(first.Path, Token));
    }

    [Fact]
    public async Task ハッシュが一致しなければ中止してファイルを残さない()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Bytes(Encoding.UTF8.GetBytes("tampered")));
        var directory = temp.Combine("downloads");
        var downloader = new PackageDownloader(new FileDownloader(new HttpClient(handler)), directory);

        var exception = await Assert.ThrowsAsync<LauncherException>(() =>
            downloader.DownloadAsync("https://example.com/a.ymme", "a.ymme", new string('0', 64), null, Token));

        Assert.Contains("一致しない", exception.Message);
        Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task httpsでないURLや404は分かるメッセージで失敗する()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Text("", HttpStatusCode.NotFound));
        var downloader = new PackageDownloader(new FileDownloader(new HttpClient(handler)), temp.Combine("downloads"));

        await Assert.ThrowsAsync<LauncherException>(() => downloader.DownloadAsync("http://example.com/a.ymme", "a.ymme", null, null, Token));
        var notFound = await Assert.ThrowsAsync<LauncherException>(() => downloader.DownloadAsync("https://example.com/a.ymme", "a.ymme", null, null, Token));
        Assert.Contains("見つかりません", notFound.Message);
    }

    [Theory]
    [InlineData("../../evil.dll", "evil.dll")]
    [InlineData("a:b.zip", "a_b.zip")]
    [InlineData("..", "package.zip")]
    public void ファイル名を安全にする(string name, string expected)
    {
        Assert.Equal(expected, PackageDownloader.SanitizeFileName(name));
    }

    [Fact]
    public async Task 一覧はETagで変更がなければ保存したものを使う()
    {
        var json = IndexJson("a.b");
        var handler = new FakeHttpHandler(request =>
        {
            if (request.Headers.IfNoneMatch.Any(tag => tag.Tag == "\"v1\""))
            {
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }

            var response = FakeHttpHandler.Text(json);
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1\"");
            return response;
        });
        var client = new PluginIndexClient(new HttpClient(handler), new AppPaths(temp.Combine("data")));

        var first = await client.FetchAsync(IndexUrl, Token);
        var second = await client.FetchAsync(IndexUrl, Token);

        Assert.False(first.FromCache);
        Assert.True(second.FromCache);
        Assert.Null(second.Warning);
        Assert.Equal("a.b", Assert.Single(second.Index.Plugins).Id);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task 取得に失敗したら前回の一覧を警告付きで使う()
    {
        var fail = false;
        var handler = new FakeHttpHandler(_ => fail ? throw new HttpRequestException("offline") : FakeHttpHandler.Text(IndexJson("a.b")));
        var client = new PluginIndexClient(new HttpClient(handler), new AppPaths(temp.Combine("data")));
        await client.FetchAsync(IndexUrl, Token);
        fail = true;

        var result = await client.FetchAsync(IndexUrl, Token);

        Assert.True(result.FromCache);
        Assert.NotNull(result.Warning);
        Assert.Single(result.Index.Plugins);
    }

    [Fact]
    public async Task 前回の一覧がなければ失敗を伝える()
    {
        var handler = new FakeHttpHandler(_ => throw new HttpRequestException("offline"));
        var client = new PluginIndexClient(new HttpClient(handler), new AppPaths(temp.Combine("data")));

        var exception = await Assert.ThrowsAsync<LauncherException>(() => client.FetchAsync(IndexUrl, Token));

        Assert.Contains("ネットワーク", exception.Message);
    }

    [Fact]
    public void 新しい形式の一覧と正しくないIDを扱う()
    {
        var newer = Assert.Throws<LauncherException>(() => PluginIndexClient.Parse("""{"schemaVersion":2,"plugins":[]}"""));
        Assert.Contains("更新", newer.Message);

        var index = PluginIndexClient.Parse("""{"schemaVersion":1,"plugins":[{"id":"ok.id","name":"a","source":"github"},{"id":"../bad","name":"b","source":"other"}]}""");
        Assert.Equal("ok.id", Assert.Single(index.Plugins).Id);
        Assert.Equal(PluginSource.Github, index.Plugins[0].Source);

        Assert.Throws<LauncherException>(() => PluginIndexClient.Parse("<html>"));
    }

    private static string IndexJson(string id) =>
        $$"""{"schemaVersion":1,"generatedAt":"2026-12-20T00:00:00Z","plugins":[{"id":"{{id}}","name":"n","types":["ツール"],"source":"github","pageUrl":null,"repository":null,"latest":null,"prerelease":null,"ymm4":null}]}""";
}
