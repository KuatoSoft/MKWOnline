using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Hosting;

public enum MemberState { Host, Accepted, Pending, Banned }

public sealed record MemberRow(CentralMember Member, MemberState State);

/// <param name="RenameHostTo">Pseudo à inscrire sur la ligne de l'hôte, ou null s'il est déjà à jour.</param>
public sealed record PolicyResult(IReadOnlyList<MemberRow> Rows, IReadOnlyList<string> ToDeauthorize, bool AuthorizeHost, string? RenameHostTo = null);

/// <summary>
/// Règles de l'hôte, sans réseau ni interface, pour pouvoir les tester :
/// - personne n'est jamais accepté automatiquement, sauf le PC de l'hôte lui-même ;
/// - un joueur banni qui serait encore autorisé est retiré à chaque actualisation ;
/// - la ligne de l'hôte porte son pseudo, s'il en a choisi un.
/// </summary>
public static class HostPolicy
{
    /// <summary>
    /// L'hôte est toujours à la .1 de sa partie (ex. 172.30.4.1) : les joueurs savent ainsi
    /// où mesurer leur ping, sans rien demander à personne.
    /// </summary>
    public static string? HostIpFor(string? anyIpOfTheParty)
    {
        if (!Validation.TryParseUsableIPv4(anyIpOfTheParty, out var ip)) return null;
        var b = ip.GetAddressBytes();
        return $"{b[0]}.{b[1]}.{b[2]}.1";
    }

    /// <summary>IP .1 à donner à l'hôte, ou null s'il l'a déjà ou si un autre membre l'occupe.</summary>
    public static string? HostIpToAssign(IEnumerable<CentralMember> members, string? hostNodeId)
    {
        var list = members.ToList();
        var host = list.FirstOrDefault(m => m.NodeId == hostNodeId);
        if (host?.IPv4 is not { } current || HostIpFor(current) is not { } wanted || current == wanted) return null;
        return list.Any(m => m.IPv4 == wanted) ? null : wanted;
    }

    public static PolicyResult Evaluate(IEnumerable<CentralMember> members, string? hostNodeId, IReadOnlySet<string> bans, string? hostName = null)
    {
        var rows = new List<MemberRow>();
        var deauthorize = new List<string>();
        var authorizeHost = false;
        string? renameHost = null;
        var wantedName = Validation.CleanPlayerName(hostName);

        foreach (var m in members)
        {
            if (m.NodeId == hostNodeId)
            {
                if (!m.Authorized) authorizeHost = true;
                if (wantedName is not null && m.Name != wantedName) renameHost = wantedName;
                rows.Add(new MemberRow(m, MemberState.Host));
            }
            else if (bans.Contains(m.NodeId))
            {
                if (m.Authorized) deauthorize.Add(m.NodeId);
                rows.Add(new MemberRow(m, MemberState.Banned));
            }
            else
            {
                rows.Add(new MemberRow(m, m.Authorized ? MemberState.Accepted : MemberState.Pending));
            }
        }

        var order = rows.OrderBy(r => r.State switch { MemberState.Host => 0, MemberState.Pending => 1, MemberState.Accepted => 2, _ => 3 })
                        .ThenBy(r => r.Member.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                        .ToList();
        return new PolicyResult(order, deauthorize, authorizeHost, renameHost);
    }
}
