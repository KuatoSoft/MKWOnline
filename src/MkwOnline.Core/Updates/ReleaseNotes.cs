namespace MkwOnline.Core.Updates;

/// <summary>
/// Notes d'une version (section de CHANGELOG.md), écrites en deux parties « ### English » et « ### Français ».
/// L'outil montre au joueur la partie de sa langue : français pour « fr », anglais pour toutes les autres.
/// </summary>
public static class ReleaseNotes
{
    public static string ForLanguage(string? notes, string? lang)
    {
        if (string.IsNullOrWhiteSpace(notes)) return "";
        var lines = notes.Replace("\r\n", "\n").Split('\n');
        var wanted = lang?.StartsWith("fr", StringComparison.OrdinalIgnoreCase) == true ? "français" : "english";
        var parts = new Dictionary<string, List<string>>();
        List<string>? current = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                current = [];
                parts[line[4..].Trim().ToLowerInvariant()] = current;
            }
            else current?.Add(line);
        }
        if (parts.Count == 0) return notes.Trim(); // notes d'une seule langue
        var chosen = parts.TryGetValue(wanted, out var p) ? p : parts.TryGetValue("english", out var en) ? en : parts.Values.First();
        return string.Join("\n", chosen).Trim();
    }
}
