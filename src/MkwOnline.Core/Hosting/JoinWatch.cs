using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Hosting;

/// <summary>
/// Surveille les demandes pour rejoindre la partie de l'hôte, même quand l'outil est réduit :
/// chaque nouveau joueur en attente ne déclenche qu'une seule alerte (pas de son en boucle).
/// </summary>
public sealed class JoinWatch
{
    private HashSet<string> _known = [];
    private string? _networkId;

    /// <summary>Nombre de demandes en attente (pour la pastille rouge).</summary>
    public int PendingCount { get; private set; }

    /// <summary>Met à jour la liste et renvoie les joueurs qui viennent d'arriver en attente.</summary>
    public IReadOnlyList<CentralMember> Update(string networkId, IEnumerable<CentralMember> members, string? hostNodeId, IReadOnlySet<string> bans)
    {
        var pending = HostPolicy.Evaluate(members, hostNodeId, bans).Rows
            .Where(r => r.State == MemberState.Pending).Select(r => r.Member).ToList();
        // Au premier coup d'œil (outil lancé, partie reprise), les demandes déjà en attente sont signalées une fois :
        // sinon le joueur attend sans que l'hôte le sache.
        if (_networkId != networkId) _known = [];
        _networkId = networkId;
        var fresh = pending.Where(m => !_known.Contains(m.NodeId)).ToList();
        _known = pending.Select(m => m.NodeId).ToHashSet();
        PendingCount = pending.Count;
        return fresh;
    }

    /// <summary>Plus de partie ouverte : plus rien à signaler.</summary>
    public void Clear()
    {
        _known = [];
        _networkId = null;
        PendingCount = 0;
    }
}
