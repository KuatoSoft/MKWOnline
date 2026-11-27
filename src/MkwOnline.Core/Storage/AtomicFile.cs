namespace MkwOnline.Core.Storage;

/// <summary>Écriture atomique : fichier temporaire puis remplacement, pour ne jamais laisser un fichier à moitié écrit.</summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
