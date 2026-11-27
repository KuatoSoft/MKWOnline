using System.Diagnostics;
using MkwOnline.Core.Storage;

namespace MkwOnline.Core.Game;

/// <summary>Version du jeu (celle qui décide qui peut jouer ensemble en LAN) et version du Recomp.</summary>
public sealed record GameVersion(string Game, string? Port);

/// <summary>Une installation du jeu : le dossier qui contient mkw.exe, et son dossier « game ».</summary>
public sealed class GameInstall
{
    private GameInstall(string installDir, string gameDir)
    {
        InstallDir = installDir;
        GameDir = gameDir;
    }

    public string InstallDir { get; }
    public string GameDir { get; }
    public string ExePath => Path.Combine(InstallDir, "mkw.exe");

    /// <summary>Réglages du jeu (graphismes, LAN…), là où le menu du jeu les écrit.</summary>
    public string SettingsIni => Path.Combine(GameDir, "mkw.ini");

    /// <summary>Null si le dossier ne contient pas mkw.exe.</summary>
    public static GameInstall? FromFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !File.Exists(Path.Combine(folder, "mkw.exe"))) return null;

        // Le mkw.ini à côté de mkw.exe indique où est le dossier « game » (game_dir).
        var gameDir = Path.Combine(folder, "game");
        var rootIni = Path.Combine(folder, "mkw.ini");
        if (File.Exists(rootIni))
        {
            var configured = IniFile.GetValue(File.ReadAllText(rootIni), "launcher", "game_dir")?.Trim('"');
            if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)) gameDir = configured;
        }
        return new GameInstall(folder, gameDir);
    }

    /// <summary>Mods installés : sous-dossiers de game\mods qui contiennent un mod.json.</summary>
    public IReadOnlyList<string> ListMods()
    {
        var mods = Path.Combine(GameDir, "mods");
        if (!Directory.Exists(mods)) return [];
        return Directory.EnumerateDirectories(mods)
            .Select(Path.GetFileName)
            .Where(n => n is not null && !n.StartsWith('.') && File.Exists(Path.Combine(mods, n, "mod.json")))
            .Select(n => n!)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Version du jeu préparé par le Recomp (« 1.0.0 », « 1.8.0 »…), lue dans son setup-state.json.
    /// Null si le jeu n'a pas encore été préparé ou si le fichier est illisible.
    /// </summary>
    public GameVersion? ReadVersion()
    {
        foreach (var dir in new[] { GameDir, InstallDir }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var file = Path.Combine(dir, "setup-state.json");
            try
            {
                if (File.Exists(file) && ParseSetupState(File.ReadAllText(file)) is { } version) return version;
            }
            catch (IOException) { /* fichier en cours d'écriture : on réessaiera */ }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>
    /// setup-state.json du Recomp : « done.generate » vaut par exemple « c9bbcb75a9ac9a49 1.0.0 5ecf578071b13718 »,
    /// « port » est la version du Recomp (« 0.1.18 »).
    /// </summary>
    public static GameVersion? ParseSetupState(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            string? game = null;
            if (root.TryGetProperty("done", out var done) && done.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var step in new[] { "generate", "compile", "shaders" })
                {
                    if (!done.TryGetProperty(step, out var v) || v.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                    game = v.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(IsVersion);
                    if (game is not null) break;
                }
            }
            if (game is null) return null;
            var port = root.TryGetProperty("port", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.String && IsVersion(p.GetString()!)
                ? p.GetString() : null;
            return new GameVersion(game, port);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Numéro de version court et sûr : « 1.8.0 » (chiffres et points seulement).</summary>
    public static bool IsVersion(string? text)
        => text is { Length: >= 5 and <= 11 } && System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d{1,3}\.\d{1,3}\.\d{1,3}$");

    /// <summary>Mods activés dans le jeu (mkw.ini, [launcher] mods = A, B) : proposés cochés pour une nouvelle partie.</summary>
    public IReadOnlyList<string> EnabledMods()
    {
        try
        {
            if (!File.Exists(SettingsIni)) return [];
            var value = IniFile.GetValue(File.ReadAllText(SettingsIni), "launcher", "mods") ?? "";
            var installed = ListMods();
            return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(m => installed.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    public static bool IsRunning() => Process.GetProcessesByName("mkw").Length > 0;

    /// <summary>
    /// Cherche le jeu sur les disques locaux. S'il y a plusieurs installations,
    /// garde celle qui a été jouée le plus récemment (journal du jeu le plus récent).
    /// </summary>
    public static string? Detect(TimeSpan budget, CancellationToken ct = default)
        => FindAll(budget, ct).OrderByDescending(LastPlayed).FirstOrDefault();

    private static DateTime LastPlayed(string installDir)
    {
        var game = FromFolder(installDir);
        var log = game is null ? null : Path.Combine(game.GameDir, "logs", "mkw.log");
        return log is not null && File.Exists(log) ? File.GetLastWriteTimeUtc(log) : DateTime.MinValue;
    }

    /// <summary>
    /// Tous les dossiers avec mkw.exe et recomplauncher.json, sur 5 niveaux de dossiers au plus
    /// et en temps limité.
    /// </summary>
    public static IReadOnlyList<string> FindAll(TimeSpan budget, CancellationToken ct = default)
    {
        var found = new List<string>();
        var watch = Stopwatch.StartNew();
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Windows", "$Recycle.Bin", "System Volume Information", "ProgramData", "Recovery", "AppData", "node_modules" };
        var options = new EnumerationOptions
            { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint };

        var queue = new Queue<(string Path, int Depth)>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            queue.Enqueue((drive.RootDirectory.FullName, 0));

        while (queue.Count > 0 && watch.Elapsed < budget && !ct.IsCancellationRequested)
        {
            var (dir, depth) = queue.Dequeue();
            if (File.Exists(Path.Combine(dir, "mkw.exe")) && File.Exists(Path.Combine(dir, "recomplauncher.json")))
            {
                found.Add(dir);
                continue;
            }
            if (depth >= 5) continue;
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir, "*", options))
                    if (!skip.Contains(Path.GetFileName(sub))) queue.Enqueue((sub, depth + 1));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Dossier illisible : on passe au suivant.
            }
        }
        return found;
    }
}
