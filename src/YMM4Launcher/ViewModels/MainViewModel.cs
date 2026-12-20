namespace YMM4Launcher.ViewModels;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    public partial string StatusText { get; set; } = "YMM4が登録されていません";

    [RelayCommand]
    private static void Exit()
    {
        Application.Current.Exit();
    }
}
