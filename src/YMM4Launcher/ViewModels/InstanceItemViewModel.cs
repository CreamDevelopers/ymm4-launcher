using YMM4Launcher.Core.Instances;

namespace YMM4Launcher.ViewModels;

public partial class InstanceItemViewModel : ObservableObject
{
    public InstanceItemViewModel(Ymm4Instance model)
    {
        Model = model;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Path), nameof(Memo), nameof(VersionText), nameof(Exists))]
    public partial Ymm4Instance Model { get; set; }

    [ObservableProperty]
    public partial int UpdateCount { get; set; }

    public Guid Id => Model.Id;

    public string Name => Model.Name;

    public string Path => Model.Path;

    public string Memo => Model.Memo;

    public string VersionText => string.IsNullOrEmpty(Model.Version) ? "バージョン不明" : $"v{Model.Version}";

    public bool Exists => Ymm4Folder.IsYmm4Folder(Model.Path);

    public string UpdateBadgeText => UpdateCount > 0 ? $"更新 {UpdateCount}" : string.Empty;

    partial void OnUpdateCountChanged(int value) => OnPropertyChanged(nameof(UpdateBadgeText));
}
