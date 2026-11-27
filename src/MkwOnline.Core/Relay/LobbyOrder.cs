namespace MkwOnline.Core.Relay;

/// <summary>Ordre des joueurs dans l'écran du joueur : l'hôte, puis toi, puis les autres (comme reçus du relais).</summary>
public static class LobbyOrder
{
    /// <summary>Les demandes en attente ne sont pas montrées : elles ne sont pas encore dans la partie.</summary>
    public static IReadOnlyList<LobbyPlayer> ForPlayer(IEnumerable<LobbyPlayer> players, string? myNodeId)
        => players.Where(p => p.State != "pending")
                  .OrderBy(p => p.State == "host" ? 0 : p.NodeId == myNodeId ? 1 : 2)
                  .ToList();
}
