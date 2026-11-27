using MkwOnline.Core.Hosting;

namespace MkwOnline.Core.Tests.Hosting;

public class PresenceWatchTests
{
    private const string Net = "8056c2e21c3f9a71";
    private const string Other = "1111222233334444";

    private static (string, string, bool)[] Berty(bool up) => [("149c699a37", "Tonton Berty", up)];

    [Fact]
    public void Nothing_is_announced_on_the_first_look()
    {
        var watch = new PresenceWatch();
        Assert.Empty(watch.Update(Net, Berty(true)));
        Assert.Empty(watch.Update(Net, Berty(true)));
    }

    [Fact]
    public void A_player_who_leaves_and_comes_back_is_announced_back()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, Berty(true));
        var left = Assert.Single(watch.Update(Net, Berty(false)));
        Assert.Equal(PresenceChange.Left, left.Change);
        Assert.Empty(watch.Update(Net, Berty(false)));
        var back = Assert.Single(watch.Update(Net, Berty(true)));
        Assert.Equal(PresenceChange.Back, back.Change);
        Assert.Equal("Tonton Berty", back.Name);
    }

    [Fact]
    public void A_newly_accepted_player_arrives_once_then_can_leave_and_come_back()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, []);
        Assert.Empty(watch.Update(Net, Berty(false)));          // accepté, pas encore connecté : rien
        Assert.Equal(PresenceChange.Arrived, Assert.Single(watch.Update(Net, Berty(true))).Change);
        Assert.Equal(PresenceChange.Left, Assert.Single(watch.Update(Net, Berty(false))).Change);
        Assert.Equal(PresenceChange.Back, Assert.Single(watch.Update(Net, Berty(true))).Change);
    }

    [Fact]
    public void Accepted_and_already_connected_counts_as_arrival()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, []);
        Assert.Equal(PresenceChange.Arrived, Assert.Single(watch.Update(Net, Berty(true))).Change);
    }

    [Fact]
    public void Never_connected_player_never_triggers_a_departure()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, Berty(false));
        Assert.Empty(watch.Update(Net, Berty(false)));
    }

    [Fact]
    public void Removed_player_is_forgotten_and_another_party_starts_fresh()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, Berty(true));
        Assert.Empty(watch.Update(Net, []));                    // retiré : rien
        Assert.Equal(PresenceChange.Arrived, Assert.Single(watch.Update(Net, Berty(true))).Change);
        Assert.Empty(watch.Update(Other, Berty(true)));          // autre partie : premier coup d'œil
    }
}
