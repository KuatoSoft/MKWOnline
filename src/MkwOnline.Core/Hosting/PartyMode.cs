namespace MkwOnline.Core.Hosting;

/// <summary>
/// Mode (50cc, 100cc…) et langue (fr, en) d'une partie. Ils sont rangés dans la description ZeroTier de la partie :
/// « Mode : 150cc | Langue : fr ». Ce sont les mêmes valeurs que celles acceptées par le relais pour la carte Discord.
/// </summary>
public static class PartyMode
{
    public const string Default = "150cc";
    private const string Prefix = "Mode : ";
    private const string LangPrefix = "Langue : ";
    private const string Separator = " | ";

    /// <summary>Les modes du jeu. Le 200cc est un mod : il se choisit dans « Mods requis », plus dans les modes.</summary>
    public static readonly IReadOnlyList<string> All = ["50cc", "100cc", "150cc"];

    private const string ModsPrefix = "Mods : ";

    public static string Describe(string mode, string lang = PartyLang.Default, IEnumerable<string>? mods = null)
    {
        var text = $"{Prefix}{Normalize(mode)}{Separator}{LangPrefix}{PartyLang.Normalize(lang)}";
        var list = PartyMods.Clean(mods);
        return list.Count == 0 ? text : $"{text}{Separator}{ModsPrefix}{string.Join(", ", list)}";
    }

    /// <summary>Mods requis par la partie (noms de dossier dans game\mods). Vide si aucun.</summary>
    public static IReadOnlyList<string> ModsFromDescription(string? description)
        => PartyMods.Clean(Segment(description, ModsPrefix)?.Split(','));

    public static string FromDescription(string? description)
        => Segment(description, Prefix) is { } mode ? Normalize(mode) : Default;

    /// <summary>Langue de la partie ; les parties d'avant la v0.2.7 (sans langue) sont en français.</summary>
    public static string LangFromDescription(string? description)
        => PartyLang.Normalize(Segment(description, LangPrefix));

    private static string? Segment(string? description, string prefix)
        => description?.Split(Separator).Select(s => s.Trim()).FirstOrDefault(s => s.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..].Trim();

    /// <summary>Mode inconnu ou ancien « 200cc » / « 200cc · mod » (avant la v0.2.14) : 150cc.</summary>
    private static string Normalize(string mode) => All.Contains(mode) ? mode : Default;
}

/// <summary>
/// Mods requis par une partie : les noms de dossier de game\mods (ceux que le jeu attend après --mod).
/// Noms courts et sûrs seulement : ils passent dans la description ZeroTier, au relais et sur la carte Discord.
/// </summary>
public static class PartyMods
{
    public const int Max = 6;
    private static readonly System.Text.RegularExpressions.Regex Allowed = new(@"^[\p{L}\p{N} ._\-]{1,32}$");

    public static bool IsValid(string? name) => name is not null && Allowed.IsMatch(name) && name.Trim() == name;

    public static IReadOnlyList<string> Clean(IEnumerable<string>? names)
        => names is null ? [] : names.Select(n => n?.Trim() ?? "").Where(IsValid)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(Max).ToList();

    /// <summary>Mods de la partie qui manquent sur ce PC.</summary>
    public static IReadOnlyList<string> Missing(IEnumerable<string> required, IEnumerable<string> installed)
    {
        var have = installed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return required.Where(m => !have.Contains(m)).ToList();
    }
}

/// <summary>Langue parlée dans la partie (en vocal) : décide du salon Discord et de la langue de la carte.</summary>
public static class PartyLang
{
    public const string Default = "fr";

    public static readonly IReadOnlyList<string> All = ["fr", "en"];

    public static string Normalize(string? lang)
        => lang?.Trim().ToLowerInvariant() is { } l && All.Contains(l) ? l : Default;

    /// <summary>Nom affiché dans l'outil.</summary>
    public static string Label(string? lang) => Normalize(lang) == "en" ? "English" : "Français";

    /// <summary>Code court pour les listes (les drapeaux emoji ne s'affichent pas sous Windows).</summary>
    public static string Short(string? lang) => Normalize(lang).ToUpperInvariant();
}
