using Microsoft.Windows.Storage.Pickers;

namespace YMM4Launcher.Services;

public sealed class DialogService
{
    private readonly Window window;
    private readonly SemaphoreSlim dialogGate = new(1, 1);

    public DialogService(Window window)
    {
        this.window = window;
    }

    public XamlRoot XamlRoot => window.Content.XamlRoot;

    public ElementTheme Theme => (window.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;

    public async Task ShowMessageAsync(string title, string message)
    {
        var dialog = CreateDialog(title, CreateMessageText(message));
        dialog.CloseButtonText = "OK";
        await ShowAsync(dialog);
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primaryText, string closeText = "キャンセル")
    {
        var dialog = CreateDialog(title, CreateMessageText(message));
        dialog.PrimaryButtonText = primaryText;
        dialog.CloseButtonText = closeText;
        dialog.DefaultButton = ContentDialogButton.Close;
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    public ContentDialog CreateDialog(string title, object content)
    {
        return new ContentDialog
        {
            Title = title,
            Content = content,
            XamlRoot = XamlRoot,
            RequestedTheme = Theme,
        };
    }

    // ContentDialogは同時に1つしか開けないため、順番待ちさせる
    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        await dialogGate.WaitAsync();
        try
        {
            dialog.XamlRoot ??= XamlRoot;
            dialog.RequestedTheme = Theme;
            ApplyButtonStyles(dialog);
            return await dialog.ShowAsync();
        }
        finally
        {
            dialogGate.Release();
        }
    }

    public async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker(window.AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
        };
        var result = await picker.PickSingleFolderAsync();
        return result?.Path;
    }

    public async Task<string?> PickFileAsync(params string[] extensions)
    {
        var picker = new FileOpenPicker(window.AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.Downloads,
        };
        foreach (var extension in extensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        var result = await picker.PickSingleFileAsync();
        return result?.Path;
    }

    public async Task<string?> PickSaveFileAsync(string suggestedName, string typeLabel, string extension)
    {
        var picker = new FileSavePicker(window.AppWindow.Id)
        {
            SuggestedFileName = suggestedName,
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            DefaultFileExtension = extension,
        };
        picker.FileTypeChoices.Add(typeLabel, [extension]);
        var result = await picker.PickSaveFileAsync();
        return result?.Path;
    }

    private static void ApplyButtonStyles(ContentDialog dialog)
    {
        var resources = Application.Current.Resources;
        var normal = (Style)resources["YmmDialogButtonStyle"];
        var accent = (Style)resources["YmmDialogAccentButtonStyle"];
        dialog.PrimaryButtonStyle = dialog.DefaultButton == ContentDialogButton.Primary ? accent : normal;
        dialog.SecondaryButtonStyle = dialog.DefaultButton == ContentDialogButton.Secondary ? accent : normal;
        dialog.CloseButtonStyle = dialog.DefaultButton == ContentDialogButton.Close ? accent : normal;
    }

    private static TextBlock CreateMessageText(string message)
    {
        return new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            MaxWidth = 480,
        };
    }
}
