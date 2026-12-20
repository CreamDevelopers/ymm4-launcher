using IndexBuilder.Sources;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Plugins;

namespace IndexBuilder;

internal sealed class Candidate
{
    public required string Key { get; init; }

    public required string Id { get; set; }

    public required string Name { get; set; }

    public string? Author { get; set; }

    public string? AuthorUrl { get; set; }

    public string? Description { get; set; }

    public List<string> Types { get; set; } = [];

    public PluginSource Source { get; set; }

    public string? PageUrl { get; set; }

    public GitHubRepository? Repository { get; set; }

    public string? AssetPattern { get; set; }

    public Ymm4Compatibility? Ymm4 { get; set; }
}

// manjubox・Topic検索・overrides.yml を1つの一覧にまとめる。重複はリポジトリのURL（GitHub以外は配布ページのURL）で判定する
internal static class Catalog
{
    public static string CreateKey(string url)
    {
        if (GitHubRepository.TryParse(url, out var repository))
        {
            return "github:" + repository.Key;
        }

        var text = url.Trim();
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            text = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        }

        return "url:" + text.ToLowerInvariant();
    }

    public static List<Candidate> Build(
        IEnumerable<ManjuboxEntry> manjubox,
        IEnumerable<GitHubRepositoryInfo> topicRepositories,
        OverridesFile overrides)
    {
        var candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        var order = new List<string>();

        foreach (var entry in manjubox)
        {
            // isEnabled: false はmanjuboxで非表示にされている項目
            if (entry.IsEnabled == false || string.IsNullOrWhiteSpace(entry.Url) || string.IsNullOrWhiteSpace(entry.Name))
            {
                continue;
            }

            if (!Uri.TryCreate(entry.Url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                Log.Warning($"URLが正しくないため飛ばしました: {entry.Name} {entry.Url}");
                continue;
            }

            var url = entry.Url.Trim();
            var key = CreateKey(url);
            if (candidates.TryGetValue(key, out var existing))
            {
                MergeTypes(existing, entry.GetTypes());
                existing.Description ??= Blank(entry.Description);
                continue;
            }

            GitHubRepository.TryParse(url, out var repository);
            candidates[key] = new Candidate
            {
                Key = key,
                Id = PluginSourceInfo.CreateId(url),
                Name = entry.Name.Trim(),
                Author = Blank(entry.Author),
                AuthorUrl = Blank(entry.AuthorUrl),
                Description = Blank(entry.Description),
                Types = [.. entry.GetTypes()],
                Source = PluginSourceInfo.Classify(url),
                PageUrl = repository?.Url ?? url,
                Repository = repository,
            };
            order.Add(key);
        }

        foreach (var info in topicRepositories)
        {
            if (info.Fork || !GitHubRepository.TryParse(info.HtmlUrl, out var repository))
            {
                continue;
            }

            var key = CreateKey(repository.Url);
            if (candidates.TryGetValue(key, out var existing))
            {
                existing.Description ??= Blank(info.Description);
                continue;
            }

            candidates[key] = new Candidate
            {
                Key = key,
                Id = repository.Id,
                Name = repository.Name,
                Author = Blank(info.Owner.Login),
                AuthorUrl = Blank(info.Owner.HtmlUrl),
                Description = Blank(info.Description),
                Source = PluginSource.Github,
                PageUrl = repository.Url,
                Repository = repository,
            };
            order.Add(key);
        }

        foreach (var item in overrides.Plugins)
        {
            ApplyOverride(item, candidates, order);
        }

        var result = order.Where(candidates.ContainsKey).Select(key => candidates[key]).ToList();
        EnsureUniqueIds(result);
        return result;
    }

    private static void ApplyOverride(PluginOverride item, Dictionary<string, Candidate> candidates, List<string> order)
    {
        var target = FindTarget(item, candidates);
        if (item.Exclude)
        {
            if (target is not null)
            {
                candidates.Remove(target.Key);
            }
            else
            {
                Log.Warning($"overrides.yml で除外する項目が見つかりません: {item.Id ?? item.Repository ?? item.Url}");
            }

            return;
        }

        if (target is null)
        {
            var url = Blank(item.Repository) ?? Blank(item.Url);
            if (url is null)
            {
                Log.Warning($"overrides.yml の項目 {item.Id} は一覧になく、追加するための repository か url もありません。");
                return;
            }

            GitHubRepository.TryParse(url, out var repository);
            var name = Blank(item.Name) ?? repository?.Name;
            if (name is null)
            {
                Log.Warning($"overrides.yml で追加する {url} に name がありません。");
                return;
            }

            target = new Candidate
            {
                Key = CreateKey(url),
                Id = PluginSourceInfo.CreateId(url),
                Name = name,
                Source = PluginSourceInfo.Classify(url),
                PageUrl = repository?.Url ?? url,
                Repository = repository,
                Author = repository?.Owner,
                AuthorUrl = repository is null ? null : $"https://github.com/{repository.Owner}",
            };
            candidates[target.Key] = target;
            order.Add(target.Key);
        }

        target.Name = Blank(item.Name) ?? target.Name;
        target.Author = Blank(item.Author) ?? target.Author;
        target.AuthorUrl = Blank(item.AuthorUrl) ?? target.AuthorUrl;
        target.Description = Blank(item.Description) ?? target.Description;
        target.PageUrl = Blank(item.PageUrl) ?? target.PageUrl;
        target.AssetPattern = Blank(item.AssetPattern) ?? target.AssetPattern;
        if (item.Types is { Count: > 0 })
        {
            target.Types = item.Types.Where(type => !string.IsNullOrWhiteSpace(type)).Select(type => type.Trim()).Distinct(StringComparer.Ordinal).ToList();
        }

        if (item.Ymm4 is not null)
        {
            target.Ymm4 = new Ymm4Compatibility { Min = Blank(item.Ymm4.Min), Max = Blank(item.Ymm4.Max) };
        }
    }

    private static Candidate? FindTarget(PluginOverride item, Dictionary<string, Candidate> candidates)
    {
        if (Blank(item.Repository) is { } repository && candidates.TryGetValue(CreateKey(repository), out var byRepository))
        {
            return byRepository;
        }

        if (Blank(item.Url) is { } url && candidates.TryGetValue(CreateKey(url), out var byUrl))
        {
            return byUrl;
        }

        if (Blank(item.Id) is { } id)
        {
            return candidates.Values.FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    private static void MergeTypes(Candidate candidate, IEnumerable<string> types)
    {
        foreach (var type in types)
        {
            if (!candidate.Types.Contains(type, StringComparer.Ordinal))
            {
                candidate.Types.Add(type);
            }
        }
    }

    // 大文字と小文字だけ違うリポジトリなどでIDがぶつかったときは、後のものに番号を付ける
    private static void EnsureUniqueIds(List<Candidate> candidates)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            var id = candidate.Id;
            for (var suffix = 2; !used.Add(id); suffix++)
            {
                id = $"{candidate.Id}-{suffix}";
            }

            if (id != candidate.Id)
            {
                Log.Warning($"IDが重複したため変更しました: {candidate.Id} -> {id}");
                candidate.Id = id;
            }
        }
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
