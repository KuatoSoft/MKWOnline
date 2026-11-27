using System.Text.RegularExpressions;

namespace MkwOnline.Core.Updates;

/// <summary>
/// Va chercher la dernière version publiée sur GitHub (onglet Releases du dépôt), sans compte ni jeton.
/// Coût d'une recherche : deux petits fichiers (la fiche et sa signature). Le zip n'est téléchargé que s'il est plus récent.
/// </summary>
public sealed class UpdateClient : IDisposable
{
    private readonly HttpClient _http;

    /// <param name="repository">« propriétaire/dépôt » sur GitHub.</param>
    /// <param name="publicKeyBase64">Clé publique de signature, intégrée à l'exe à la compilation.</param>
    public UpdateClient(string repository, string publicKeyBase64, HttpMessageHandler? handler = null)
    {
        if (!IsRepository(repository)) throw new ArgumentException("Dépôt GitHub invalide.", nameof(repository));
        Repository = repository;
        PublicKey = publicKeyBase64;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromMinutes(10);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("MKWOnline-Updater/1.0");
    }

    public string Repository { get; }
    private string PublicKey { get; }

    public static bool IsRepository(string? repo)
        => repo is not null && Regex.IsMatch(repo, @"^[A-Za-z0-9-]{1,39}/[A-Za-z0-9._-]{1,100}$", RegexOptions.CultureInvariant);

    /// <summary>Mises à jour possibles seulement si le dépôt et la clé publique sont intégrés (jamais pour une copie de développement).</summary>
    public static bool IsConfigured(string? repository, string? publicKey) => IsRepository(repository) && !string.IsNullOrWhiteSpace(publicKey);

    private string Latest(string file) => $"https://github.com/{Repository}/releases/latest/download/{file}";

    public string DownloadUrl(UpdateManifest m) => $"https://github.com/{Repository}/releases/download/v{m.Version}/{m.File}";

    /// <summary>Page de la version, pour la lire dans le navigateur.</summary>
    public string PageUrl(UpdateManifest m) => $"https://github.com/{Repository}/releases/tag/v{m.Version}";

    /// <summary>La dernière version publiée, vérifiée, si elle est plus récente que <paramref name="current"/> ; sinon null.</summary>
    public async Task<UpdateManifest?> CheckAsync(Version current, CancellationToken cancel = default)
    {
        var manifest = await GetBytesAsync(Latest(UpdateManifest.ManifestName), 64 * 1024, cancel);
        if (manifest is null) return null; // aucune version publiée pour l'instant
        var signature = await GetBytesAsync(Latest(UpdateManifest.SignatureName), 4 * 1024, cancel)
            ?? throw new UpdateException("La signature de la mise à jour est introuvable : elle est ignorée.");
        var m = UpdateManifest.ReadVerified(manifest, System.Text.Encoding.ASCII.GetString(signature), PublicKey);
        return m.IsNewerThan(current) ? m : null;
    }

    /// <summary>
    /// Télécharge le zip dans <paramref name="destination"/>, puis revérifie sa taille et son empreinte.
    /// Un fichier qui ne correspond pas est supprimé.
    /// </summary>
    public async Task DownloadAsync(UpdateManifest m, string destination, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        using var response = await _http.GetAsync(DownloadUrl(m), HttpCompletionOption.ResponseHeadersRead, cancel);
        CheckHttps(response);
        if (!response.IsSuccessStatusCode) throw new UpdateException($"Téléchargement de la mise à jour impossible (erreur {(int)response.StatusCode}).");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        try
        {
            await using (var input = await response.Content.ReadAsStreamAsync(cancel))
            await using (var output = File.Create(destination))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancel)) > 0)
                {
                    total += read;
                    if (total > m.Size) throw new UpdateException("Le fichier téléchargé est plus gros que prévu : il est supprimé.");
                    await output.WriteAsync(buffer.AsMemory(0, read), cancel);
                    progress?.Report((double)total / m.Size);
                }
            }
            var info = new FileInfo(destination);
            if (info.Length != m.Size) throw new UpdateException("Le fichier téléchargé n'a pas la bonne taille : il est supprimé.");
            await using var check = File.OpenRead(destination);
            if (UpdateManifest.HashOf(check) != m.Sha256) throw new UpdateException("Le fichier téléchargé ne correspond pas à l'empreinte signée : il est supprimé.");
        }
        catch
        {
            try { File.Delete(destination); } catch (IOException) { }
            throw;
        }
    }

    private async Task<byte[]?> GetBytesAsync(string url, int maxBytes, CancellationToken cancel)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        CheckHttps(response);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw new UpdateException($"Recherche de mise à jour impossible (erreur {(int)response.StatusCode}).");
        var bytes = await response.Content.ReadAsByteArrayAsync(cancel);
        if (bytes.Length > maxBytes) throw new UpdateException("Fichier de mise à jour trop gros : il est ignoré.");
        return bytes;
    }

    /// <summary>GitHub redirige vers son stockage : on vérifie que la réponse finale vient bien en HTTPS.</summary>
    private static void CheckHttps(HttpResponseMessage response)
    {
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            throw new UpdateException("Mise à jour refusée : la connexion n'est pas sécurisée (HTTPS).");
    }

    public void Dispose() => _http.Dispose();
}
