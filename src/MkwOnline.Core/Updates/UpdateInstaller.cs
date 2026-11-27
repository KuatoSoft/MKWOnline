using System.IO.Compression;
using System.Text.RegularExpressions;

namespace MkwOnline.Core.Updates;

/// <summary>
/// Installe une nouvelle version <b>dans le dossier de l'outil</b>, à la place de l'ancienne (rien dans AppData) :
/// seuls l'exe, runtime\ et Lisez-moi.txt sont remplacés ; data\ et logs\ ne sont jamais touchés.
/// Windows laisse renommer un exe ou une DLL en cours d'utilisation : l'ancienne version est mise de côté (« .old »),
/// la nouvelle prend sa place, puis l'outil redémarre et fait le ménage.
/// </summary>
public static class UpdateInstaller
{
    public const string ExeName = "MKW Online.exe";
    public const string ReadMeName = "Lisez-moi.txt";
    public const string OldSuffix = ".old";
    public const string StagingFolderName = "update";

    private static readonly Regex DllName = new(@"^[A-Za-z0-9_.\-]{1,80}\.dll$", RegexOptions.CultureInvariant);

    /// <summary>Dossier de travail des mises à jour, dans le dossier de l'outil.</summary>
    public static string StagingDir(string appDir) => Path.Combine(appDir, StagingFolderName);

    /// <summary>
    /// Ouvre le zip de la release et en sort seulement ce qui est attendu (l'exe, Lisez-moi.txt, les DLL de runtime\),
    /// dans <paramref name="stagedDir"/>. Tout autre fichier, ou un chemin qui sortirait du dossier, fait tout refuser.
    /// </summary>
    public static void Stage(string zipPath, string stagedDir)
    {
        if (Directory.Exists(stagedDir)) Directory.Delete(stagedDir, recursive: true);
        Directory.CreateDirectory(Path.Combine(stagedDir, AppPathsRuntime));
        using var zip = ZipFile.OpenRead(zipPath);
        string? root = null;
        var gotExe = false;
        foreach (var entry in zip.Entries)
        {
            var parts = entry.FullName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            root ??= parts[0];
            if (parts[0] != root || parts.Any(p => p is "." or "..")) throw new UpdateException("Mise à jour refusée : contenu du zip inattendu.");
            if (entry.FullName.EndsWith('/') || parts.Length == 1) continue; // dossiers (data\, logs\, runtime\)

            string target;
            if (parts.Length == 2 && parts[1] == ExeName) { target = Path.Combine(stagedDir, ExeName); gotExe = true; }
            else if (parts.Length == 2 && parts[1] == ReadMeName) target = Path.Combine(stagedDir, ReadMeName);
            else if (parts.Length == 3 && parts[1] == AppPathsRuntime && DllName.IsMatch(parts[2])) target = Path.Combine(stagedDir, AppPathsRuntime, parts[2]);
            else throw new UpdateException($"Mise à jour refusée : fichier inattendu dans le zip ({string.Join('/', parts.Skip(1))}).");
            entry.ExtractToFile(target, overwrite: true);
        }
        if (!gotExe) throw new UpdateException("Mise à jour refusée : l'exe est absent du zip.");
    }

    private const string AppPathsRuntime = Storage.AppPaths.RuntimeFolderName;

    /// <summary>
    /// Remplace l'outil par la version préparée. En cas d'erreur, l'ancienne version est remise en place.
    /// </summary>
    /// <param name="exePath">L'exe en cours (son nom est gardé, même si le joueur l'a renommé).</param>
    public static void Apply(string appDir, string exePath, string stagedDir)
    {
        var newExe = Path.Combine(stagedDir, ExeName);
        if (!File.Exists(newExe)) throw new UpdateException("Mise à jour incomplète : l'exe préparé est introuvable.");
        Cleanup(appDir, exePath); // restes d'une mise à jour précédente

        var oldExe = exePath + OldSuffix;
        var runtime = Path.Combine(appDir, AppPathsRuntime);
        var oldRuntime = runtime + OldSuffix;
        var moved = new List<(string From, string To)>();
        try
        {
            File.Move(exePath, oldExe);
            moved.Add((exePath, oldExe));
            if (Directory.Exists(runtime))
            {
                // Fichier par fichier : les DLL chargées se renomment, mais leur dossier, lui, ne se renomme pas toujours.
                Directory.CreateDirectory(oldRuntime);
                foreach (var dll in Directory.GetFiles(runtime))
                {
                    var to = Path.Combine(oldRuntime, Path.GetFileName(dll));
                    File.Move(dll, to);
                    moved.Add((dll, to));
                }
            }
            File.Copy(newExe, exePath);
            Directory.CreateDirectory(runtime);
            foreach (var dll in Directory.GetFiles(Path.Combine(stagedDir, AppPathsRuntime)))
                File.Copy(dll, Path.Combine(runtime, Path.GetFileName(dll)), overwrite: true);
            var readMe = Path.Combine(stagedDir, ReadMeName);
            if (File.Exists(readMe)) File.Copy(readMe, Path.Combine(appDir, ReadMeName), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Retour en arrière : on enlève ce qui a été copié, on remet l'ancienne version.
            try
            {
                if (moved.Count > 0 && File.Exists(exePath) && File.Exists(oldExe)) File.Delete(exePath);
                if (Directory.Exists(runtime))
                    foreach (var dll in Directory.GetFiles(runtime))
                        if (moved.All(m => !string.Equals(m.From, dll, StringComparison.OrdinalIgnoreCase))) File.Delete(dll);
                foreach (var (from, to) in Enumerable.Reverse(moved)) File.Move(to, from, overwrite: true);
            }
            catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
            {
                throw new UpdateException($"La mise à jour a échoué et l'ancienne version n'a pas pu être remise ({rollback.Message}). Retélécharge l'outil sur GitHub.");
            }
            throw new UpdateException($"La mise à jour n'a pas pu être installée ({e.Message}). L'ancienne version est gardée.");
        }
    }

    /// <summary>Au démarrage : supprime l'ancienne version mise de côté et le dossier de travail (s'ils ne sont plus utilisés).</summary>
    public static void Cleanup(string appDir, string exePath)
    {
        TryDelete(() => File.Delete(exePath + OldSuffix));
        TryDelete(() => { var d = Path.Combine(appDir, AppPathsRuntime + OldSuffix); if (Directory.Exists(d)) Directory.Delete(d, recursive: true); });
    }

    /// <summary>Supprime le dossier de travail (zip et fichiers préparés), après une installation ou un abandon.</summary>
    public static void ClearStaging(string appDir)
        => TryDelete(() => { var d = StagingDir(appDir); if (Directory.Exists(d)) Directory.Delete(d, recursive: true); });

    private static void TryDelete(Action delete)
    {
        try { delete(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* encore utilisé : ce sera pour le prochain démarrage */ }
    }
}
