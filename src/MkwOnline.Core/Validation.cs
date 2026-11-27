using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace MkwOnline.Core;

/// <summary>Vérifications de toutes les valeurs venues de l'extérieur (saisie, API, fichiers).</summary>
public static partial class Validation
{
    [GeneratedRegex("^[0-9a-f]{16}$")]
    private static partial Regex NetworkIdRegex();

    [GeneratedRegex("^[0-9a-f]{10}$")]
    private static partial Regex NodeIdRegex();

    [GeneratedRegex(@"^\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}$")]
    private static partial Regex Ipv4TextRegex();

    public static bool IsNetworkId(string? value) => value is not null && NetworkIdRegex().IsMatch(value);

    /// <summary>Avatar Discord à afficher : seulement une image en https sur le site d'images de Discord.</summary>
    public static Uri? DiscordAvatarUri(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "cdn.discordapp.com" && uri.IsDefaultPort
            ? uri : null;

    public static bool IsNodeId(string? value) => value is not null && NodeIdRegex().IsMatch(value);

    /// <summary>Met un ID de réseau saisi au propre (espaces, majuscules). Null s'il est invalide.</summary>
    public static string? NormalizeNetworkId(string? value)
    {
        var trimmed = value?.Trim().ToLowerInvariant();
        return IsNetworkId(trimmed) ? trimmed : null;
    }

    /// <summary>Longueur maximale d'un pseudo (comme un pseudo Discord).</summary>
    public const int MaxPlayerNameLength = 32;

    /// <summary>
    /// Met un pseudo au propre : sans caractères de contrôle (retours à la ligne…), espaces
    /// en trop retirés, 32 caractères au plus. Null s'il ne reste rien.
    /// </summary>
    public static string? CleanPlayerName(string? value)
    {
        if (value is null) return null;
        var text = string.Join(' ', new string(value.Select(c => char.IsControl(c) ? ' ' : c).ToArray())
                                        .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > MaxPlayerNameLength) text = text[..MaxPlayerNameLength].TrimEnd();
        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// IPv4 stricte : 4 nombres, rien d'autre (pas d'espace, pas de retour à la ligne),
    /// ni 0.0.0.0, ni adresse auto-attribuée 169.254.x.x.
    /// </summary>
    public static bool TryParseUsableIPv4(string? value, out IPAddress address)
    {
        address = IPAddress.None;
        if (value is null || !Ipv4TextRegex().IsMatch(value)) return false;
        if (!IPAddress.TryParse(value, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = parsed.GetAddressBytes();
        if (b[0] == 0 || (b[0] == 169 && b[1] == 254) || b[0] == 127 || b[0] >= 224) return false;
        address = parsed;
        return true;
    }

    /// <summary>Extrait l'IPv4 d'une adresse ZeroTier du type "172.30.1.130/24".</summary>
    public static string? FirstUsableIPv4(IEnumerable<string> cidrs)
    {
        foreach (var cidr in cidrs)
        {
            var ip = cidr.Split('/')[0];
            if (TryParseUsableIPv4(ip, out _)) return ip;
        }
        return null;
    }
}
