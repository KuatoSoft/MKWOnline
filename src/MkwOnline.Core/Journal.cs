using System.Globalization;
using MkwOnline.Core.Storage;

namespace MkwOnline.Core;

/// <summary>
/// Journal de l'outil : logs\journal.txt, à côté de l'exe (jamais dans AppData), seul dans son dossier pour être envoyé tel quel. Il sert à comprendre un souci
/// sur un PC qu'on n'a pas sous la main : démarrage, liens « Rejoindre », parties rejointes ou quittées,
/// demandes d'entrée, carte Discord, messages affichés, erreurs.
/// Jamais de secret dedans (token ZeroTier, jeton Discord, adresse du webhook). Au-delà de 512 Ko, l'ancien
/// journal devient journal.old.txt : le fichier ne grossit pas sans fin.
/// </summary>
public static class Journal
{
    public const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    /// <summary>Fichier du journal (modifiable pour les tests).</summary>
    public static string FilePath { get; set; } = Path.Combine(AppPaths.LogsDir, "journal.txt");

    public static void Write(string message) => Write(message, DateTime.Now);

    public static void Write(string message, DateTime at)
    {
        var line = $"{at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  {message.ReplaceLineEndings(" | ")}{Environment.NewLine}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaxBytes)
                {
                    var old = Path.ChangeExtension(FilePath, ".old.txt");
                    File.Copy(FilePath, old, overwrite: true);
                    File.Delete(FilePath);
                }
                File.AppendAllText(FilePath, line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Le journal ne doit jamais gêner l'outil : tant pis pour cette ligne.
            }
        }
    }
}
