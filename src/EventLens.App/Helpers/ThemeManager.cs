using System.Windows;

namespace EventLens.App.Helpers;

public static class ThemeManager
{
    private static readonly Uri DarkUri = new("Themes/DarkTheme.xaml", UriKind.Relative);
    private static readonly Uri LightUri = new("Themes/LightTheme.xaml", UriKind.Relative);

    public static bool IsDark { get; private set; } = true;

    public static void ApplyTheme(bool isDark)
    {
        IsDark = isDark;
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var dictionaries = app.Resources.MergedDictionaries;
        var existingTheme = dictionaries.FirstOrDefault(d =>
            d.Source == DarkUri || d.Source == LightUri);

        var newDict = new ResourceDictionary
        {
            Source = isDark ? DarkUri : LightUri
        };

        if (existingTheme is not null)
        {
            int idx = dictionaries.IndexOf(existingTheme);
            dictionaries[idx] = newDict;
        }
        else
        {
            dictionaries.Insert(0, newDict);
        }

        foreach (Window win in app.Windows)
        {
            NativeWindowChrome.ApplyTitleBarTheme(win, isDark);
        }
    }
}
