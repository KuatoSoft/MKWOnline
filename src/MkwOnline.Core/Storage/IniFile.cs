namespace MkwOnline.Core.Storage;

/// <summary>
/// Lecture et modification ciblée d'un fichier .ini, sans toucher au reste
/// (commentaires, ordre, lignes vides et autres réglages du jeu restent tels quels).
/// </summary>
public static class IniFile
{
    private static readonly StringComparison Ci = StringComparison.OrdinalIgnoreCase;

    /// <summary>Valeur d'une clé, ou null. Section "" = clés placées avant la première section.</summary>
    public static string? GetValue(string text, string section, string key)
    {
        var current = "";
        foreach (var raw in SplitLines(text))
        {
            var line = raw.Trim();
            if (IsHeader(line, out var name)) { current = name; continue; }
            if (!current.Equals(section, Ci) || !TrySplitKey(line, out var k, out var v)) continue;
            if (k.Equals(key, Ci)) return v;
        }
        return null;
    }

    /// <summary>Remplace ou ajoute une clé dans une section, et renvoie le nouveau texte.</summary>
    public static string SetValue(string text, string section, string key, string value)
    {
        if (value.IndexOfAny(['\r', '\n']) >= 0) throw new ArgumentException("La valeur ne doit pas contenir de retour à la ligne.", nameof(value));
        if (key.IndexOfAny(['\r', '\n', '=', '[', ']']) >= 0) throw new ArgumentException("Nom de clé invalide.", nameof(key));

        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = SplitLines(text);
        var endsWithNewline = text.Length == 0 || text.EndsWith('\n');

        var current = "";
        var inTarget = section.Length == 0;
        var sectionFound = section.Length == 0;
        var lastLineOfTarget = -1;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (IsHeader(line, out var name))
            {
                current = name;
                inTarget = current.Equals(section, Ci);
                if (inTarget) { sectionFound = true; lastLineOfTarget = i; }
                continue;
            }
            if (!inTarget) continue;
            if (TrySplitKey(line, out var k, out _))
            {
                if (k.Equals(key, Ci))
                {
                    lines[i] = $"{k} = {value}";
                    return Join(lines, newline, endsWithNewline);
                }
                lastLineOfTarget = i;
            }
        }

        var entry = $"{key} = {value}";
        if (sectionFound)
        {
            lines.Insert(lastLineOfTarget + 1, entry);
        }
        else
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
            lines.Add($"[{section}]");
            lines.Add(entry);
        }
        return Join(lines, newline, true);
    }

    /// <summary>Retire une clé d'une section (rien d'autre ne bouge), et renvoie le nouveau texte.</summary>
    public static string RemoveKey(string text, string section, string key)
    {
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = SplitLines(text);
        var endsWithNewline = text.Length == 0 || text.EndsWith('\n');
        var current = "";
        var removed = false;
        // Section de chaque ligne d'abord, puis suppression en partant de la fin (les index restent justes).
        var sectionOf = new string[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            if (IsHeader(lines[i].Trim(), out var name)) current = name;
            sectionOf[i] = current;
        }
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (!sectionOf[i].Equals(section, Ci) || !TrySplitKey(lines[i].Trim(), out var k, out _) || !k.Equals(key, Ci)) continue;
            lines.RemoveAt(i);
            removed = true;
        }
        return removed ? Join(lines, newline, endsWithNewline) : text;
    }

    private static List<string> SplitLines(string text)
    {
        if (text.Length == 0) return [];
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static string Join(List<string> lines, string newline, bool endsWithNewline)
        => string.Join(newline, lines) + (endsWithNewline ? newline : "");

    private static bool IsHeader(string line, out string name)
    {
        name = "";
        if (line.Length < 2 || line[0] != '[' || line[^1] != ']') return false;
        name = line[1..^1].Trim();
        return true;
    }

    private static bool TrySplitKey(string line, out string key, out string value)
    {
        key = value = "";
        if (line.Length == 0 || line[0] is ';' or '#') return false;
        var eq = line.IndexOf('=');
        if (eq <= 0) return false;
        key = line[..eq].Trim();
        value = line[(eq + 1)..].Trim();
        return key.Length > 0;
    }
}
