using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using YMM4Launcher.Services;

namespace YMM4Launcher.Views;

public sealed partial class MainPage : Page
{
    private bool initialized;

    public MainPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public MainViewModel ViewModel { get; } = new();

    public Window? HostWindow { get; set; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (initialized || HostWindow is null)
        {
            return;
        }

        initialized = true;
        await ViewModel.InitializeAsync(new DialogService(HostWindow));
    }

    private void OnTabSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var selected = sender.SelectedItem;
        InfoPage.Visibility = selected == InfoTab ? Visibility.Visible : Visibility.Collapsed;
        PluginsPage.Visibility = selected == PluginsTab ? Visibility.Visible : Visibility.Collapsed;
        CatalogPage.Visibility = selected == CatalogTab ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnShowCatalogClick(object sender, RoutedEventArgs e)
    {
        CatalogTab.IsSelected = true;
    }

    private void OnPluginsDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "プラグインを追加";
        }
    }

    private async void OnPluginsDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        var paths = items.OfType<StorageFile>()
            .Select(file => file.Path)
            .Where(path => !string.IsNullOrEmpty(path))
            .ToList();
        await ViewModel.InstallDroppedFilesAsync(paths);
    }
}
