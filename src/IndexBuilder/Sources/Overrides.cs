using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using YMM4Launcher.Core;

namespace IndexBuilder.Sources;

internal sealed class OverridesFile
{
    public List<PluginOverride> Plugins { get; set; } = [];
}

internal sealed class PluginOverride
{
    public string? Id { get; set; }

    public string? Repository { get; set; }

    public string? Url { get; set; }

    public bool Exclude { get; set; }

    public string? Name { get; set; }

    public string? Author { get; set; }

    public string? AuthorUrl { get; set; }

    public string? Description { get; set; }

    public List<string>? Types { get; set; }

    public string? PageUrl { get; set; }

    public string? AssetPattern { get; set; }

    public CompatibilityOverride? Ymm4 { get; set; }
}

internal sealed class CompatibilityOverride
{
    public string? Min { get; set; }

    public string? Max { get; set; }
}

internal static class Overrides
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    public static OverridesFile Parse(string yaml)
    {
        OverridesFile? file;
        try
        {
            file = Deserializer.Deserialize<OverridesFile?>(yaml);
        }
        catch (YamlException exception)
        {
            throw new LauncherException($"overrides.yml を読み取れませんでした（{exception.Start.Line}行目）: {exception.Message}", exception);
        }

        file ??= new OverridesFile();
        file.Plugins ??= [];
        for (var index = 0; index < file.Plugins.Count; index++)
        {
            var item = file.Plugins[index];
            if (string.IsNullOrWhiteSpace(item.Id) && string.IsNullOrWhiteSpace(item.Repository) && string.IsNullOrWhiteSpace(item.Url))
            {
                throw new LauncherException($"overrides.yml の {index + 1} 件目に id、repository、url のどれもありません。");
            }
        }

        return file;
    }

    public static async Task<OverridesFile> LoadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return new OverridesFile();
        }

        return Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));
    }
}
