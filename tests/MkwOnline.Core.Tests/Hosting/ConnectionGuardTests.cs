using MkwOnline.Core.Hosting;

namespace MkwOnline.Core.Tests.Hosting;

public class ConnectionGuardTests
{
    private static MkwOnline.Core.ZeroTier.ZtNetwork N(string id, string status) => new(id, "Soirée", status, status == "OK" ? "172.30.1.20" : null, []);

    [Fact]
    public void A_request_never_accepted_is_left_quietly_and_a_real_connection_is_asked()
    {
        var (ask, quiet) = ConnectionGuard.Sort([N("aaaaaaaaaaaaaaaa", "OK"), N("bbbbbbbbbbbbbbbb", "ACCESS_DENIED"), N("cccccccccccccccc", "NOT_FOUND"), N("dddddddddddddddd", "REQUESTING_CONFIGURATION")], joiningNow: null);
        Assert.Equal(["aaaaaaaaaaaaaaaa", "dddddddddddddddd"], ask.Select(n => n.Id));
        Assert.Equal(["bbbbbbbbbbbbbbbb", "cccccccccccccccc"], quiet.Select(n => n.Id));
    }

    [Fact]
    public void The_party_being_joined_with_the_button_is_never_touched()
    {
        // Bouton « Rejoindre » : on ne demande pas « couper la connexion ? » pour la partie qu'on rejoint.
        var (ask, quiet) = ConnectionGuard.Sort([N("8056c2e21c000002", "ACCESS_DENIED"), N("aaaaaaaaaaaaaaaa", "OK")], joiningNow: "8056C2E21C000002");
        Assert.Equal(["aaaaaaaaaaaaaaaa"], ask.Select(n => n.Id));
        Assert.Empty(quiet);
    }

    [Fact]
    public void Only_parties_opened_by_the_tool_are_cut()
    {
        var open = ConnectionGuard.OpenParties(["0123456789abcdef", "1111111111111111"], ["0123456789abcdef", "9999999999999999"]);
        Assert.Equal(["0123456789abcdef"], open);
    }

    [Fact]
    public void A_party_left_elsewhere_is_not_reported()
        => Assert.Empty(ConnectionGuard.OpenParties(["0123456789abcdef"], []));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void Cut_when_the_game_closes(bool seen, bool runningNow, bool expected)
        => Assert.Equal(expected, ConnectionGuard.ShouldCutAfterGame(seen, runningNow));
}
