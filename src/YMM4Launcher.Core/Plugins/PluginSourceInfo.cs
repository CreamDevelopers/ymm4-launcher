using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace YMM4Launcher.Core.Plugins;

public sealed partial record GitHubRepository(string Owner, string Name)
{
    public string Id => $"{Owner}.{Name}".ToLowerInvariant();

    public string Url => $"https://github.com/{Owner}/{Name}";

    public string Key => $"{Owner}/{Name}".ToLowerInvariant();

    // 「https://github.com/owner/repo」の後ろに releases などが付いたURLや、末尾の .git も受け付ける
    public static bool TryParse(string? value, out GitHubRepository repository)
    {
        repository = null!;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !(uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        var owner = segments[0];
        var name = segments[1];
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        if (!NamePattern().IsMatch(owner) || !NamePattern().IsMatch(name))
        {
            return false;
        }

        repository = new GitHubRepository(owner, name);
        return true;
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,100}$")]
    private static partial Regex NamePattern();
}

public static partial class PluginSourceInfo
{
    public static PluginSource Classify(string? url)
    {
        if (GitHubRepository.TryParse(url, out _))
        {
            return PluginSource.Github;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Host.Equals("booth.pm", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".booth.pm", StringComparison.OrdinalIgnoreCase)))
        {
            return PluginSource.Booth;
        }

        return PluginSource.Other;
    }

    // IDはプラグインの展開先フォルダ名にも使うため、ファイル名に使える小文字の英数字と . - _ だけにする
    public static string CreateId(string url)
    {
        if (GitHubRepository.TryParse(url, out var repository))
        {
            return repository.Id;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && PluginSourceInfo.Classify(url) == PluginSource.Booth)
        {
            var itemId = BoothItemPattern().Match(uri.AbsolutePath);
            if (itemId.Success)
            {
                return $"booth.{itemId.Groups[1].Value}";
            }
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url.Trim()));
        return $"web.{Convert.ToHexStringLower(hash)[..12]}";
    }

    public static bool IsValidId(string? id)
    {
        return !string.IsNullOrEmpty(id) && IdPattern().IsMatch(id) && id != "." && id != "..";
    }

    [GeneratedRegex(@"/items/(\d+)")]
    private static partial Regex BoothItemPattern();

    [GeneratedRegex("^[a-z0-9_.-]{1,200}$")]
    private static partial Regex IdPattern();
}
