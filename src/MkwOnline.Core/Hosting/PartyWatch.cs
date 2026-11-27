using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Hosting;

public enum PartyLossKind
{
    /// <summary>L'hôte a terminé la partie, ou t'a retiré : l'accès est refusé.</summary>
    Ended,
    /// <summary>L'hôte a supprimé la partie : son code ne marche plus.</summary>
    Deleted,
}

public sealed record PartyLoss(string NetworkId, string Name, PartyLossKind Kind);

/// <summary>
/// Côté joueur : repère quand une partie où l'on était accepté n'est plus disponible.
/// Seul le passage d'« accepté » à « refusé » ou « introuvable » compte : un code mal tapé
/// (introuvable dès le départ) ou une demande en attente ne déclenchent rien.
/// </summary>
public sealed class PartyWatch
{
    private readonly Dictionary<string, (string Name, bool WasAccepted)> _seen = [];

    public IReadOnlyList<PartyLoss> Update(IEnumerable<ZtNetwork> parties)
    {
        var losses = new List<PartyLoss>();
        var current = parties.ToList();
        foreach (var net in current)
        {
            _seen.TryGetValue(net.Id, out var before);
            var name = net.Name.Length > 0 ? net.Name : before.Name ?? net.Id;
            var accepted = net.Status == "OK";
            if (before.WasAccepted && !accepted)
            {
                if (net.Status == "NOT_FOUND") losses.Add(new PartyLoss(net.Id, name, PartyLossKind.Deleted));
                else if (net.Status == "ACCESS_DENIED") losses.Add(new PartyLoss(net.Id, name, PartyLossKind.Ended));
            }
            _seen[net.Id] = (name, accepted);
        }
        // Parties quittées : on les oublie.
        foreach (var gone in _seen.Keys.Except(current.Select(n => n.Id)).ToList()) _seen.Remove(gone);
        return losses;
    }
}
