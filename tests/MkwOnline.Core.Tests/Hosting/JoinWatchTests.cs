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

    [Fact]
    public void A_refused_or_removed_player_whose_pc_asks_again_does_not_ring()
    {
        // Le « son qui se répète tout seul » : après Refuser/Retirer, ZeroTier redemande à la place du joueur.
        var t0 = new DateTime(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc);
        var watch = new JoinWatch();
        watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans, t0);
        watch.MarkHandled("2222222222", t0);
        Assert.Empty(watch.Update(Net, [M(Host, true)], Host, NoBans, t0.AddSeconds(5)));                           // supprimé
        Assert.Empty(watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans, t0.AddMinutes(1)));   // son PC redemande
        Assert.Empty(watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans, t0.AddMinutes(20)));  // toujours la même attente
    }

    [Fact]
    public void A_real_new_request_later_still_rings()
    {
        var t0 = new DateTime(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc);
        var watch = new JoinWatch();
        watch.Update(Net, [M(Host, true)], Host, NoBans, t0);
        watch.MarkHandled("2222222222", t0);
        Assert.Empty(watch.Update(Net, [M(Host, true)], Host, NoBans, t0.AddMinutes(11)));                         // parti
        Assert.Single(watch.Update(Net, [M(Host, true), M("2222222222", false)], Host, NoBans, t0.AddMinutes(12))); // revient demander
    }
}