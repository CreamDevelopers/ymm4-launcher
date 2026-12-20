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
    }
}
