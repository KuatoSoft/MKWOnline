namespace MkwOnline.Core.Storage;

/// <summary>
/// Emplacements des fichiers de l'outil : tout est rangé dans un dossier « data »
/// à côté de l'exe. Rien dans AppData ni dans un autre dossier caché de Windows.
/// </summary>
public static class AppPaths
{
    public const string DataFolderName = "data";
    public const string LogsFolderName = "logs";
    public const string RuntimeFolderName = "runtime";

    /// <summary>Dossier de l'outil (là où est l'exe).</summary>
    public static string AppDir { get; } = AppContext.BaseDirectory;

    /// <summary>Dossier des données de l'outil : réglages, bannis.</summary>
    public static string DataDir { get; } = Path.Combine(AppDir, DataFolderName);

    /// <summary>
    /// Dossier du journal, à part des réglages : en cas de bug, le joueur envoie ce dossier tel quel,
    /// sans rien d'autre mélangé dedans.
    /// </summary>
    public static string LogsDir { get; } = Path.Combine(AppDir, LogsFolderName);

    /// <summary>
    /// Fichiers techniques de WPF (wpfgfx, D3DCompiler…), livrés à côté de l'exe dans « runtime ».
    /// Sans eux, l'exe en un seul fichier les décompresserait dans AppData\Local\Temp à chaque version.
    /// </summary>
    public static string RuntimeDir { get; } = Path.Combine(AppDir, RuntimeFolderName);

    /// <summary>
    /// Avant la 1.0.0, le journal était dans data\. Il est déplacé une fois dans logs\ (s'il n'y en a pas déjà un).
    /// </summary>
    public static void MoveOldJournal(string dataDir, string logsDir)
    {
        foreach (var name in new[] { "journal.txt", "journal.old.txt" })
        {
            var from = Path.Combine(dataDir, name);
            var to = Path.Combine(logsDir, name);
            try
            {
                if (!File.Exists(from) || File.Exists(to)) continue;
                Directory.CreateDirectory(logsDir);
                File.Move(from, to);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Pas grave : l'ancien journal reste dans data\, le nouveau commence dans logs\.
            }
        }
    }

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string BansFile => Path.Combine(DataDir, "bans.json");

    /// <summary>
    /// Vérifie qu'on peut écrire dans le dossier de l'outil (ce n'est pas le cas dans
    /// « Program Files » sans droits administrateur). Renvoie un message clair sinon.
    /// </summary>
    public static string? CheckWritable()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var probe = Path.Combine(DataDir, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return null;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return $"L'outil ne peut pas écrire dans son dossier ({AppDir}). Placez-le dans un dossier à vous, par exemple C:\\Jeux\\MKWOnline, pas dans Program Files.";
        }
    }
}
