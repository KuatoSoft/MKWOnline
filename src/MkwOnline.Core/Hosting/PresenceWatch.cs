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
/// Côté hôte : arrivées, départs et retours des joueurs acceptés, d'après leur ping (lissé sur 3 mesures).
/// Un joueur n'est « parti » qu'après <see cref="LeaveAfter"/> sans réponse : un Wi-Fi qui décroche quelques secondes
/// ne déclenche ni « a quitté », ni « est de retour », ni le son. Au premier coup d'œil sur une partie, rien n'est signalé.
/// </summary>
public sealed class PresenceWatch
{
    /// <summary>Temps sans réponse avant de dire qu'un joueur est parti.</summary>
    public static readonly TimeSpan LeaveAfter = TimeSpan.FromSeconds(60);

    private enum State { NeverSeen, Online, Offline }

    private readonly Dictionary<string, State> _states = [];
    private readonly Dictionary<string, DateTime> _silentSince = [];
    private string? _networkId;
    private bool _primed;

    public IReadOnlyList<PresenceEvent> Update(string networkId, IEnumerable<(string NodeId, string Name, bool Reachable)> accepted, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        if (_networkId != networkId)
        {
            _states.Clear();
            _silentSince.Clear();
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
            if (up)
            {
                _silentSince.Remove(node); // petit raté réseau terminé : rien à dire
                if (before == State.Online) continue;
                _states[node] = State.Online;
                events.Add(new(node, name, before == State.NeverSeen ? PresenceChange.Arrived : PresenceChange.Back));
                continue;
            }
            if (before != State.Online) continue; // jamais venu, ou déjà parti
            if (!_silentSince.TryGetValue(node, out var since)) { _silentSince[node] = at; continue; }
            if (at - since < LeaveAfter) continue;
            _states[node] = State.Offline;
            _silentSince.Remove(node);
            events.Add(new(node, name, PresenceChange.Left));
        }
        // Retirés, bannis, partie terminée : on les oublie sans rien signaler.
        foreach (var gone in _states.Keys.Where(k => !seen.Contains(k)).ToList()) { _states.Remove(gone); _silentSince.Remove(gone); }
        _primed = true;
        return events;
    }

    public void Clear()
    {
        _states.Clear();
        _silentSince.Clear();
        _networkId = null;
        _primed = false;
    }
}
