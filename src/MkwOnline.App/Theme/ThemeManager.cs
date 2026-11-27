using System.Windows;
using Microsoft.Win32;

namespace MkwOnline.App.Theme;

/// <summary>
/// Thème clair ou sombre, comme Windows. Les couleurs sont dans Colors.Light.xaml et Colors.Dark.xaml ;
/// tous les styles les utilisent en DynamicResource, donc le changement est immédiat.
/// </summary>
public static class ThemeManager
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool IsDark { get; private set; }

    public static void Start(Application app)
    {
        Apply(app);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General) app.Dispatcher.Invoke(() => Apply(app));
        };
    }

    private static void Apply(Application app)
    {
        var dark = Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", 1) is int light && light == 0;
        if (dark == IsDark && app.Resources.MergedDictionaries.Count > 0 && app.Resources.MergedDictionaries[0].Source is not null) return;
        IsDark = dark;
        var colors = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/MKWOnline;component/Theme/Colors.{(dark ? "Dark" : "Light")}.xaml"),
        };
        var merged = app.Resources.MergedDictionaries;
        if (merged.Count > 0) merged[0] = colors;
        else merged.Add(colors);
    }
}
