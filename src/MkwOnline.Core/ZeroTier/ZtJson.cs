using System.Text.Json;

namespace MkwOnline.Core.ZeroTier;

/// <summary>Lecture des réponses JSON de ZeroTier, à part pour être testée sans service ni réseau.</summary>
public static class ZtJson
{
    public static ZtStatus ParseStatus(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var node = Str(root, "address") ?? throw new ZeroTierException("Réponse de ZeroTier incomplète.");
        return new ZtStatus(node.ToLowerInvariant(), Bool(root, "online"), Str(root, "version") ?? "");
    }

    public static IReadOnlyList<ZtNetwork> ParseNetworks(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<ZtNetwork>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var n in doc.RootElement.EnumerateArray())
        {
            var id = (Str(n, "id") ?? Str(n, "nwid") ?? "").ToLowerInvariant();
            if (!Validation.IsNetworkId(id)) continue;
            var addresses = Strings(n, "assignedAddresses");
            list.Add(new ZtNetwork(id, Str(n, "name") ?? "", Str(n, "status") ?? "?", Validation.FirstUsableIPv4(addresses), addresses));
        }
        return list;
    }

    /// <summary>Pairs ZeroTier : latence, et chemin direct ou par relais.</summary>
    public static IReadOnlyList<ZtPeer> ParsePeers(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<ZtPeer>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var p in doc.RootElement.EnumerateArray())
        {
            var node = (Str(p, "address") ?? "").ToLowerInvariant();
            if (!Validation.IsNodeId(node)) continue;
            int? latency = p.TryGetProperty("latency", out var l) && l.TryGetInt32(out var ms) && ms >= 0 ? ms : null;
            var direct = p.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Array
                && paths.EnumerateArray().Any(path => Bool(path, "active") && !Bool(path, "expired"))
                && !Bool(p, "tunneled"); // « tunneled » = passe par le relais TCP de ZeroTier
            list.Add(new ZtPeer(node, latency, direct, Str(p, "role") ?? ""));
        }
        return list;
    }

    internal static string? Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static bool Bool(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    internal static IReadOnlyList<string> Strings(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];
}
