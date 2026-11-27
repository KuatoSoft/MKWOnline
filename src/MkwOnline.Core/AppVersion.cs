using System.Globalization;

namespace MkwOnline.Core;

/// <summary>Version affichée en bas à droite de l'outil : « v0.2.0 · 24/11 20:50 » (numéro + heure de compilation).</summary>
public static class AppVersion
{
    /// <param name="version">Numéro de version (ex. « 0.2.0 »).</param>
    /// <param name="buildStamp">Date de compilation au format « yyyy-MM-ddTHH:mm », ou null.</param>
    public static string Label(string? version, string? buildStamp)
    {
        var label = "v" + (string.IsNullOrWhiteSpace(version) ? "?" : version);
        return DateTime.TryParseExact(buildStamp, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var built)
            ? $"{label} · {built:dd/MM HH:mm}"
            : label;
    }
}
