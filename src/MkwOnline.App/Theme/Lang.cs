using System.Windows;
using MkwOnline.Core;

namespace MkwOnline.App.Theme;

/// <summary>
/// Textes du logiciel dans la langue choisie. Chaque langue est un dictionnaire de ressources
/// (Theme\Strings\&lt;code&gt;.xaml, clés « S.… ») ; le français est toujours chargé dessous, donc un texte
/// pas encore traduit s'affiche en français au lieu de disparaître.
/// Dans le XAML : Text="{DynamicResource S.Nav.Join}" (change en direct). Dans le code : Lang.T("Nav.Join").
/// </summary>
public static class Lang
{
    public static string Current { get; private set; } = UiLang.Fallback;

    /// <summary>Changement de langue : les écrans se remplissent à nouveau (textes posés par le code).</summary>
    public static event Action? Changed;

    private static ResourceDictionary? _base;
    private static ResourceDictionary? _overlay;

    public static void Apply(Application app, string code)
    {
        code = UiLang.All.Contains(code) ? code : UiLang.Fallback;
        var merged = app.Resources.MergedDictionaries;
        if (_base is null)
        {
            _base = Load(UiLang.Fallback);
            merged.Add(_base);
        }
        if (_overlay is not null) merged.Remove(_overlay);
        _overlay = code == UiLang.Fallback ? null : Load(code);
        if (_overlay is not null) merged.Add(_overlay);
        var changed = Current != code;
        Current = code;
        if (changed) Changed?.Invoke();
    }

    private static ResourceDictionary Load(string code)
        => new() { Source = new Uri($"pack://application:,,,/MKWOnline;component/Theme/Strings/{code}.xaml") };

    /// <summary>Texte traduit (la clé elle-même si elle manque partout, pour la repérer).</summary>
    public static string T(string key)
        => Application.Current?.TryFindResource("S." + key) as string ?? key;

    /// <summary>Texte traduit avec des valeurs : « {0} veut rejoindre ta partie. ».</summary>
    public static string F(string key, params object?[] args) => string.Format(T(key), args);
}
