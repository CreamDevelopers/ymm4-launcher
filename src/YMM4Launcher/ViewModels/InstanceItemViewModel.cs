using Microsoft.UI.Xaml.Media;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Services;

namespace YMM4Launcher.ViewModels;

public partial class InstanceItemViewModel : ObservableObject
{
    public InstanceItemViewModel(Ymm4Instance model)
    {
        Model = model;
        _ = LoadIconAsync();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Path), nameof(Memo), nameof(VersionText), nameof(Exists))]
    public partial Ymm4Instance Model { get; set; }

    [ObservableProperty]
    public partial int UpdateCount { get; set; }

    [ObservableProperty]
    public partial ImageSource? Icon { get; set; }

    public Guid Id => Model.Id;

    public string Name => Model.Name;

    public string Path => Model.Path;

    public string Memo => Model.Memo;

    public string VersionText => string.IsNullOrEmpty(Model.Version) ? "バージョン不明" : $"v{Model.Version}";

    public bool Exists => Ymm4Folder.IsYmm4Folder(Model.Path);

    public string UpdateBadgeText => UpdateCount > 0 ? $"更新 {UpdateCount}" : string.Empty;

    partial void OnUpdateCountChanged(int value) => OnPropertyChanged(nameof(UpdateBadgeText));

    partial void OnModelChanged(Ymm4Instance oldValue, Ymm4Instance newValue)
    {
        if (oldValue is not null && !string.Equals(oldValue.Path, newValue.Path, StringComparison.OrdinalIgnoreCase))
        {
            _ = LoadIconAsync();
        }
    }

    private async Task LoadIconAsync() => Icon = await ExecutableIconCache.GetAsync(Ymm4Folder.GetExecutablePath(Model.Path));
}
