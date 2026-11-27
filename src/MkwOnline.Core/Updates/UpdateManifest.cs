using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MkwOnline.Core.Updates;

/// <summary>
/// Fiche d'une version publiée (« mkwonline-release.json »), signée par le développeur.
/// L'outil ne fait confiance qu'à ce fichier, et seulement si sa signature correspond à la clé publique intégrée.
/// </summary>
/// <param name="Version">Numéro « X.Y.Z ».</param>
/// <param name="File">Nom du zip dans la release GitHub (« MKW-Online-X.Y.Z.zip »).</param>
/// <param name="Size">Taille du zip en octets.</param>
/// <param name="Sha256">Empreinte SHA-256 du zip, en hexadécimal minuscule.</param>
/// <param name="Notes">Nouveautés de cette version, en texte simple (peut être vide).</param>
public sealed record UpdateManifest(string Version, string File, long Size, string Sha256, string Notes)
{
    public const string ManifestName = "mkwonline-release.json";
    public const string SignatureName = "mkwonline-release.json.sig";

    /// <summary>Taille maximale acceptée pour un zip (l'outil fait ~70 Mo).</summary>
    public const long MaxSize = 300L * 1024 * 1024;

    private static readonly Regex FilePattern = new(@"^MKW-Online-\d{1,4}\.\d{1,4}\.\d{1,4}\.zip$", RegexOptions.CultureInvariant);
    private static readonly Regex HashPattern = new("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);

    public Version ParsedVersion => ParseVersion(Version) ?? throw new InvalidOperationException("Version invalide");

    /// <summary>« X.Y.Z » strict (trois nombres), ou null.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (text is null || !Regex.IsMatch(text, @"^\d{1,4}\.\d{1,4}\.\d{1,4}$", RegexOptions.CultureInvariant)) return null;
        return System.Version.Parse(text);
    }

    /// <summary>
    /// Lit et vérifie la fiche : signature d'abord (avec la clé publique intégrée), puis chaque champ.
    /// Lève <see cref="UpdateException"/> au moindre doute : mieux vaut pas de mise à jour qu'une mauvaise.
    /// </summary>
    public static UpdateManifest ReadVerified(byte[] manifest, string signatureBase64, string publicKeyBase64)
    {
        if (!UpdateSignature.Verify(manifest, signatureBase64, publicKeyBase64))
            throw new UpdateException("La signature de la mise à jour ne correspond pas : elle est ignorée.");
        return Parse(manifest);
    }

    internal static UpdateManifest Parse(byte[] manifest)
    {
        UpdateManifest? m;
        try
        {
            m = JsonSerializer.Deserialize<UpdateManifest>(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            throw new UpdateException("Fiche de mise à jour illisible.");
        }
        if (m is null) throw new UpdateException("Fiche de mise à jour vide.");
        if (ParseVersion(m.Version) is null) throw new UpdateException("Numéro de version invalide dans la mise à jour.");
        if (m.File is null || !FilePattern.IsMatch(m.File) || m.File != $"MKW-Online-{m.Version}.zip")
            throw new UpdateException("Nom de fichier suspect dans la mise à jour.");
        if (m.Size <= 0 || m.Size > MaxSize) throw new UpdateException("Taille de fichier invalide dans la mise à jour.");
        if (m.Sha256 is null || !HashPattern.IsMatch(m.Sha256)) throw new UpdateException("Empreinte manquante dans la mise à jour.");
        return m with { Notes = m.Notes ?? "" };
    }

    /// <summary>Plus récente que la version de l'outil ?</summary>
    public bool IsNewerThan(Version current) => ParsedVersion > new Version(current.Major, current.Minor, Math.Max(current.Build, 0));

    public static string HashOf(Stream stream) => Convert.ToHexString(SHA256.HashData(stream)).ToLower(CultureInfo.InvariantCulture);
}

public sealed class UpdateException(string message) : Exception(message);

/// <summary>Signature ECDSA P-256 + SHA-256 (format IEEE P1363, celui de .NET), clé publique au format SubjectPublicKeyInfo.</summary>
public static class UpdateSignature
{
    public static bool Verify(byte[] data, string signatureBase64, string publicKeyBase64)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64.Trim()), out _);
            if (key.KeySize != 256) return false;
            return key.VerifyData(data, Convert.FromBase64String(signatureBase64.Trim()), HashAlgorithmName.SHA256);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Pour les tests : signe avec une clé privée ECDSA (la publication signe avec la clé du magasin Windows).</summary>
    public static string Sign(byte[] data, ECDsa key) => Convert.ToBase64String(key.SignData(data, HashAlgorithmName.SHA256));
}
