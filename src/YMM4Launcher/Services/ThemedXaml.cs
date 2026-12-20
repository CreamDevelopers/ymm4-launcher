namespace YMM4Launcher.Services;

// コードで作った要素に Application.Resources のブラシを直接入れると、ウィンドウごとのテーマに追従しない。
// ThemeResource を使うXAMLから作れば追従する
public static class ThemedXaml
{
    public static T Create<T>(string xaml)
        where T : FrameworkElement
    {
        var tag = "<" + typeof(T).Name + " ";
        var withNamespace = xaml.Replace(tag, tag + "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" ", StringComparison.Ordinal);
        return (T)Microsoft.UI.Xaml.Markup.XamlReader.Load(withNamespace);
    }
}