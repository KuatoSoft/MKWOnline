namespace MkwOnline.Core.Hosting;

public enum PresenceChange
{
    /// <summary>Joueur accepté qui se connecte pour la première fois.</summary>
    Arrived,
    /// <summary>Joueur qui ne répond plus (il a quitté la partie, ou son PC s'est coupé).</summary>
    Left,
    /// <summary>Joueur déjà venu qui revient : il rentre sans redemander, l'hôte est prévenu avec le son.</summary>
    Back,
}

public sealed record PresenceEvent(string NodeId, string Name, PresenceChange Change);

/// <summary>
/// Côté hôte : arrivées, départs et retours des joueurs acceptés, d'après leur ping (lissé sur 3 mesures,
/// donc un départ n'est vu qu'après environ 15 s sans réponse : un petit raté réseau ne déclenche rien).
/// Au premier coup d'œil sur une partie, rien n'est signalé : seuls les changements comptent.
/// </summary>
public sealed class PresenceWatch
{
    private enum State { NeverSeen, Online, Offline }

    private readonly Dictionary<string, State> _states = [];
    private string? _networkId;
    private bool _primed;

    public IReadOnlyList<PresenceEvent> Update(string networkId, IEnumerable<(string NodeId, string Name, bool Reachable)> accepted)
    {
        if (_networkId != networkId)
        {
            _states.Clear();
            _networkId = networkId;
            _primed = false;
        }

        var events = new List<PresenceEvent>();
        var seen = new HashSet<string>();
        foreach (var (node, name, up) in accepted)
        {
            seen.Add(node);
            if (!_states.TryGetValue(node, out var before))
            {
                // Premier tour : on note l'état sans rien dire. Ensuite, un joueur qui vient d'être accepté
                // et qui répond déjà est une arrivée.
                _states[node] = up ? State.Online : State.NeverSeen;
                if (_primed && up) events.Add(new(node, name, PresenceChange.Arrived));
                continue;
            }
            var now = up ? State.Online : before == State.NeverSeen ? State.NeverSeen : State.Offline;
            if (now == before) continue;
            _states[node] = now;
            events.Add(new(node, name, now switch
            {
                State.Offline => PresenceChange.Left,
                _ => before == State.NeverSeen ? PresenceChange.Arrived : PresenceChange.Back,
            }));
        }
        // Retirés, bannis, partie terminée : on les oublie sans rien signaler.
        foreach (var gone in _states.Keys.Where(k => !seen.Contains(k)).ToList()) _states.Remove(gone);
        _primed = true;
        return events;
    }

    public void Clear()
    {
        _states.Clear();
        _networkId = null;
        _primed = false;
    }
}
