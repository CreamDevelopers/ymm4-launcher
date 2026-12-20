using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Storage;

namespace YMM4Launcher.Core.Instances;

public sealed class InstanceRepository
{
    private readonly string filePath;
    private readonly SemaphoreSlim gate = new(1, 1);
    private List<Ymm4Instance> instances = [];

    public InstanceRepository(string filePath)
    {
        this.filePath = filePath;
    }

    public IReadOnlyList<Ymm4Instance> Instances => instances;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var list = await JsonFileStore.ReadAsync<InstanceList>(filePath, cancellationToken).ConfigureAwait(false);
            instances = list?.Instances ?? [];
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<Ymm4Instance> AddAsync(string folder, string? name = null, string memo = "", CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            throw new LauncherException("フォルダが指定されていません。");
        }

        string normalized;
        try
        {
            normalized = Ymm4Folder.NormalizePath(folder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new LauncherException($"フォルダのパスが正しくありません: {folder}", exception);
        }

        if (!Ymm4Folder.IsYmm4Folder(normalized))
        {
            throw new LauncherException($"{Ymm4Folder.ExecutableName} がないフォルダは登録できません: {normalized}");
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (instances.Any(instance => PathEquals(instance.Path, normalized)))
            {
                throw new LauncherException($"このフォルダはすでに登録されています: {normalized}");
            }

            var instance = new Ymm4Instance
            {
                Id = Guid.NewGuid(),
                Name = string.IsNullOrWhiteSpace(name) ? CreateDefaultName(normalized) : name.Trim(),
                Path = normalized,
                Memo = memo,
                Version = Ymm4Folder.ReadVersion(normalized),
                AddedAt = DateTimeOffset.UtcNow,
            };
            var updated = new List<Ymm4Instance>(instances) { instance };
            await SaveAsync(updated, cancellationToken).ConfigureAwait(false);
            instances = updated;
            Log.Info($"YMM4を登録しました: {instance.Name} ({instance.Path})");
            return instance;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<Ymm4Instance> UpdateAsync(Guid id, string name, string memo, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new LauncherException("表示名を入力してください。");
        }

        return await ReplaceAsync(id, instance => instance with { Name = name.Trim(), Memo = memo ?? string.Empty }, cancellationToken).ConfigureAwait(false);
    }

    public Task<Ymm4Instance> RefreshVersionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReplaceAsync(id, instance => instance with { Version = Ymm4Folder.ReadVersion(instance.Path) }, cancellationToken);
    }

    // 登録解除はランチャーの記録から外すだけで、フォルダには触れない
    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var updated = instances.Where(instance => instance.Id != id).ToList();
            if (updated.Count == instances.Count)
            {
                throw new LauncherException("登録されていないYMM4です。");
            }

            await SaveAsync(updated, cancellationToken).ConfigureAwait(false);
            instances = updated;
            Log.Info($"YMM4の登録を解除しました: {id}");
        }
        finally
        {
            gate.Release();
        }
    }

    public Ymm4Instance? Find(Guid id) => instances.FirstOrDefault(instance => instance.Id == id);

    public bool IsRegistered(string folder)
    {
        var normalized = Ymm4Folder.NormalizePath(folder);
        return instances.Any(instance => PathEquals(instance.Path, normalized));
    }

    public static string CreateDefaultName(string folder)
    {
        var name = System.IO.Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        return string.IsNullOrWhiteSpace(name) ? folder : name;
    }

    private async Task<Ymm4Instance> ReplaceAsync(Guid id, Func<Ymm4Instance, Ymm4Instance> change, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = instances.FindIndex(instance => instance.Id == id);
            if (index < 0)
            {
                throw new LauncherException("登録されていないYMM4です。");
            }

            var updated = new List<Ymm4Instance>(instances);
            updated[index] = change(updated[index]);
            await SaveAsync(updated, cancellationToken).ConfigureAwait(false);
            instances = updated;
            return updated[index];
        }
        finally
        {
            gate.Release();
        }
    }

    private Task SaveAsync(List<Ymm4Instance> list, CancellationToken cancellationToken)
    {
        return JsonFileStore.WriteAsync(filePath, new InstanceList { Instances = list }, cancellationToken);
    }

    private static bool PathEquals(string left, string right)
    {
        return string.Equals(Ymm4Folder.NormalizePath(left), Ymm4Folder.NormalizePath(right), StringComparison.OrdinalIgnoreCase);
    }
}
