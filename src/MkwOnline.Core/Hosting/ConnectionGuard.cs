using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Hosting;

/// <summary>
/// Règle : personne ne reste connecté à une partie sans le savoir.
/// L'outil ne coupe que les parties qu'il a ouvertes lui-même : les autres réseaux
/// ZeroTier du PC (VPN perso, travail…) ne sont jamais touchés.
/// </summary>
public static class ConnectionGuard
{
    /// <summary>Parties ouvertes par l'outil et encore rejointes sur ce PC.</summary>
    public static IReadOnlyList<string> OpenParties(IEnumerable<string> tracked, IEnumerable<string> joined)
    {
        var mine = tracked.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return joined.Where(mine.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Tri des parties encore rejointes (au démarrage ou à la fermeture) :
    /// <list type="bullet">
    /// <item>refusées ou supprimées (demande jamais acceptée, partie disparue) : rien ne passe, on les quitte sans rien demander ;</item>
    /// <item>les autres (vraiment connecté, ou en train de se connecter) : on demande à l'utilisateur ;</item>
    /// <item>la partie qu'on est justement en train de rejoindre (bouton « Rejoindre ») : on n'y touche pas.</item>
    /// </list>
    /// </summary>
    public static (IReadOnlyList<ZtNetwork> Ask, IReadOnlyList<ZtNetwork> LeaveQuietly) Sort(IEnumerable<ZtNetwork> open, string? joiningNow)
    {
        var others = open.Where(n => !string.Equals(n.Id, joiningNow, StringComparison.OrdinalIgnoreCase)).ToList();
        static bool NotConnected(ZtNetwork n) => n.Status is "ACCESS_DENIED" or "NOT_FOUND";
        return (others.Where(n => !NotConnected(n)).ToList(), others.Where(NotConnected).ToList());
    }

    /// <summary>Mode « je joue encore » : on coupe dès que le jeu, vu lancé, s'est fermé.</summary>
    public static bool ShouldCutAfterGame(bool gameSeenRunning, bool gameRunningNow) => gameSeenRunning && !gameRunningNow;
}
