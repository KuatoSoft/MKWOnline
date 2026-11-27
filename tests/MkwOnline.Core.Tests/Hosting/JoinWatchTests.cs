using MkwOnline.Core.Hosting;
using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Tests.Hosting;

public class JoinWatchTests
{
    private const string Net = "8056c2e21c000001";
    private const string Host = "1111111111";
    private static readonly HashSet<string> NoBans = [];

    private static CentralMember M(string node, bool authorized) => new(node, "", authorized, null, 0);

    [Fact]
    public void A_new_request_alerts_once()
    {
        var watch = new JoinWatch();
        watch.Update(Net, [M(Host, true)], Host, NoBans);

        Assert.Single(watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans));
        Assert.Empty(watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans));
        Assert.Equal(1, watch.PendingCount);
    }

    [Fact]
    public void Requests_already_waiting_when_the_tool_starts_ring_once()
    {
        // Sinon un joueur qui attend depuis avant le lancement n'est jamais signalé à l'hôte.
        var watch = new JoinWatch();
        Assert.Single(watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans));
        Assert.Empty(watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans));
        Assert.Equal(1, watch.PendingCount);
    }

    [Fact]
    public void After_a_clear_the_same_waiting_request_rings_again()
    {
        // Partie terminée puis reprise : le joueur qui redemande doit être signalé.
        var watch = new JoinWatch();
        watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans);
        watch.Clear();
        Assert.Single(watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans));
    }

    [Fact]
    public void Accepted_players_and_banned_ones_are_not_requests()
    {
        var watch = new JoinWatch();
        watch.Update(Net, [M(Host, true)], Host, NoBans);
        var fresh = watch.Update(Net, [M(Host, true), M("2222222222", true), M("3333333333", false)], Host, new HashSet<string> { "3333333333" });
        Assert.Empty(fresh);
        Assert.Equal(0, watch.PendingCount);
    }

    [Fact]
    public void The_chime_is_a_valid_wav()
    {
        var wav = Chime.Wav();
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal("WAVE"u8.ToArray(), wav[8..12]);
        Assert.True(wav.Length > 20_000);
    }
}
