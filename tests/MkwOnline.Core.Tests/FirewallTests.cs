using MkwOnline.Core.Networking;

namespace MkwOnline.Core.Tests;

public class FirewallTests
{
    [Fact]
    public void The_game_rule_opens_only_the_game_ports_and_only_to_party_players()
    {
        // Sans elle, Windows (réseau ZeroTier classé « Public ») jette ce que les joueurs envoient à l'hôte.
        var cmd = PingFirewall.AllowCommands();
        Assert.Contains($"name=\"{PingFirewall.GameRuleName}\" dir=in action=allow protocol=udp localport=49152,35000 remoteip=172.30.0.0/16 profile=any", cmd);
        Assert.Contains($"name=\"{PingFirewall.RuleName}\" dir=in action=allow protocol=icmpv4:8,any remoteip=172.30.0.0/16 profile=any", cmd);
        Assert.DoesNotContain("localport=any", cmd);
        Assert.DoesNotContain("remoteip=any", cmd);
    }

    [Fact]
    public void Removing_takes_both_rules_away_and_never_fails_if_they_are_gone()
    {
        var cmd = PingFirewall.RemoveCommands();
        Assert.Contains(PingFirewall.GameRuleName, cmd);
        Assert.Contains(PingFirewall.RuleName, cmd);
        Assert.EndsWith("exit /b 0", cmd);
    }
}
