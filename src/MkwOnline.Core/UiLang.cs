using System.Globalization;

namespace MkwOnline.Core;

/// <summary>
/// Langues du logiciel. Chaque langue a son fichier de textes (Theme\Strings\&lt;code&gt;.xaml) ;
/// un texte absent d'une langue s'affiche en français.
/// </summary>
public static class UiLang
{
    public const string Fallback = "fr";

    /// <summary>Codes, dans l'ordre de la liste : français, anglais, allemand, italien, espagnol, portugais du Brésil.</summary>
    public static readonly IReadOnlyList<string> All = ["fr", "en", "de", "it", "es", "pt-BR"];

    /// <summary>Nom de chaque langue écrit dans cette langue (ce que la personne reconnaît).</summary>
    public static string NativeName(string code) => code switch
    {
        "en" => "English",
        "de" => "Deutsch",
        "it" => "Italiano",
        "es" => "Español",
        "pt-BR" => "Português (Brasil)",
        _ => "Français",
    };

    /// <summary>Langue enregistrée si elle est connue, sinon celle de Windows, sinon l'anglais.</summary>
    public static string Resolve(string? saved, CultureInfo? windows = null)
        => saved is not null && All.Contains(saved) ? saved : FromCulture(windows ?? CultureInfo.CurrentUICulture);

    /// <summary>Langue de Windows ramenée à une langue du logiciel (tout portugais → Brésil) ; anglais si elle n'y est pas.</summary>
    public static string FromCulture(CultureInfo culture)
        => culture.TwoLetterISOLanguageName switch
        {
            "fr" => "fr",
            "de" => "de",
            "it" => "it",
            "es" => "es",
            "pt" => "pt-BR",
            _ => "en",
        };
}
