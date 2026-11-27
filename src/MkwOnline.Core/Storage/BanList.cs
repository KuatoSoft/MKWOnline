using System.Text.Json;

namespace MkwOnline.Core.Storage;

/// <summary>Un joueur banni : son Node ID, le nom qu'il avait, et quand il a été banni.</summary>
public sealed record BanEntry(string NodeId, string? Name, DateTimeOffset? BannedAt)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Joueur-{NodeId[^4..]}" : Name;
}

/// <summary>
/// Liste noire de l'hôte, enregistrée sur disque : un joueur banni le reste
/// après un redémarrage et n'est jamais réautorisé (corrige le faux ban de la v1).
/// Elle vaut pour toutes les parties de l'hôte.
/// </summary>
public sealed class BanList
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _path;
    private readonly Dictionary<string, BanEntry> _entries;

    public BanList(string? path = null)
    {
        _path = path ?? AppPaths.BansFile;
        _entries = Load(_path).ToDictionary(e => e.NodeId);
    }

    public IReadOnlySet<string> Nodes => _entries.Keys.ToHashSet();

    /// <summary>Les bannis, du plus récent au plus ancien.</summary>
    public IReadOnlyList<BanEntry> Entries => _entries.Values.OrderByDescending(e => e.BannedAt ?? DateTimeOffset.MinValue).ToList();

    public bool Contains(string nodeId) => _entries.ContainsKey(nodeId);

    public void Add(string nodeId, string? name = null)
    {
        if (!Validation.IsNodeId(nodeId)) throw new ArgumentException("Node ID invalide.", nameof(nodeId));
        if (_entries.ContainsKey(nodeId)) return;
        _entries[nodeId] = new BanEntry(nodeId, Validation.CleanPlayerName(name), DateTimeOffset.Now);
        Save();
    }

    public void Remove(string nodeId)
    {
        if (_entries.Remove(nodeId)) Save();
    }

    private void Save() => AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_entries.Values.OrderBy(e => e.NodeId).ToArray(), Json));

    private static IEnumerable<BanEntry> Load(string path)
    {
        if (!File.Exists(path)) return [];
        var text = File.ReadAllText(path);
        try
        {
            var entries = JsonSerializer.Deserialize<BanEntry[]>(text) ?? [];
            return entries.Where(e => Validation.IsNodeId(e.NodeId))
                          .Select(e => e with { Name = Validation.CleanPlayerName(e.Name) });
        }
        catch (JsonException)
        {
            // Ancien format : une simple liste de Node ID.
            try
            {
                var ids = JsonSerializer.Deserialize<string[]>(text) ?? [];
                return ids.Where(Validation.IsNodeId).Distinct().Select(id => new BanEntry(id, null, null));
            }
            catch (JsonException)
            {
                return [];
            }
        }
    }
}
