using Microsoft.Win32;

namespace MkwOnline.Core.Relay;

/// <summary>
/// Liens « mkwlan://join/&lt;code&gt; » du bouton « Rejoindre » de Discord.
/// Enregistrés pour l'utilisateur seulement (HKCU), sans droits administrateur.
/// L'exe étant portable, le chemin est remis à jour à chaque lancement.
/// </summary>
public static class JoinLink
{
    public const string Scheme = "mkwlan";

    /// <summary>Code de partie contenu dans un lien, ou null si le lien n'est pas valide.</summary>
    public static string? ParseNetworkId(string? link)
    {
        if (!Uri.TryCreate(link?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Scheme) return null;
        if (!string.Equals(uri.Host, "join", StringComparison.OrdinalIgnoreCase)) return null;
        return Validation.NormalizeNetworkId(uri.AbsolutePath.Trim('/'));
    }

    public static void Register(string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}");
        key.SetValue("", "URL:MKW Online");
        key.SetValue("URL Protocol", "");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue("", $"\"{exePath}\" \"%1\"");
    }
}
