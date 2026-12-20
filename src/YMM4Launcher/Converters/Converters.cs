using Microsoft.UI.Xaml.Data;

namespace YMM4Launcher.Converters;

// x:Bind の TwoWay で SelectedItem(object) と型付きプロパティをつなぐために使う
public sealed class ObjectPassThroughConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, string language) => value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, string language) => value;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, string language)
    {
        var visible = value is true;
        return visible ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, string language)
    {
        return value is Visibility visibility && (visibility == Visibility.Visible) ^ Invert;
    }
}
