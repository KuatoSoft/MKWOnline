using MkwOnline.Core.Hosting;

namespace MkwOnline.Core.Tests.Hosting;

public class PresenceWatchTests
{
    private const string Net = "8056c2e21c3f9a71";
    private const string Other = "1111222233334444";
    private static readonly DateTime T0 = new(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc);

    private static (string, string, bool)[] Berty(bool up) => [("149c699a37", "Tonton Berty", up)];
    private static DateTime At(int seconds) => T0.AddSeconds(seconds);

    [Fact]
    public void Nothing_is_announced_on_the_first_look()
    {
        var watch = new PresenceWatch();
        Assert.Empty(watch.Update(Net, Berty(true), At(0)));
        Assert.Empty(watch.Update(Net, Berty(true), At(4)));
    }

    [Fact]
    public void A_player_who_really_leaves_and_comes_back_is_announced_back()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, Berty(true), At(0));
        Assert.Empty(watch.Update(Net, Berty(false), At(4)));    // silence qui commence
        Assert.Empty(watch.Update(Net, Berty(false), At(30)));   // pas encore une minute
        var left = Assert.Single(watch.Update(Net, Berty(false), At(70)));
        Assert.Equal(PresenceChange.Left, left.Change);
        Assert.Empty(watch.Update(Net, Berty(false), At(90)));
        var back = Assert.Single(watch.Update(Net, Berty(true), At(120)));
        Assert.Equal(PresenceChange.Back, back.Change);
        Assert.Equal("Tonton Berty", back.Name);
    }

    [Fact]
    public void A_short_network_blip_announces_nothing_and_plays_no_sound()
    {
        // Le « son qui sonne pour rien » : un Wi-Fi qui décroche 30 s ne doit ni dire « parti », ni « de retour ».
        var watch = new PresenceWatch();
        watch.Update(Net, Berty(true), At(0));
        Assert.Empty(watch.Update(Net, Berty(false), At(4)));
        Assert.Empty(watch.Update(Net, Berty(false), At(34)));
        Assert.Empty(watch.Update(Net, Berty(true), At(38)));
        Assert.Empty(watch.Update(Net, Berty(false), At(42)));   // nouveau raté : le compteur repart de zéro
        Assert.Empty(watch.Update(Net, Berty(false), At(90)));
    }

    [Fact]
    public void A_newly_accepted_player_arrives_once_then_can_leave_and_come_back()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, [], At(0));
        Assert.Empty(watch.Update(Net, Berty(false), At(4)));          // accepté, pas encore connecté : rien
        Assert.Equal(PresenceChange.Arrived, Assert.Single(watch.Update(Net, Berty(true), At(8))).Change);
        watch.Update(Net, Berty(false), At(12));
        Assert.Equal(PresenceChange.Left, Assert.Single(watch.Update(Net, Berty(false), At(80))).Change);
        Assert.Equal(PresenceChange.Back, Assert.Single(watch.Update(Net, Berty(true), At(84))).Change);
    }

    [Fact]
    public void Accepted_and_already_connected_counts_as_arrival()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, [], At(0));
        Assert.Equal(PresenceChange.Arrived, Assert.Single(watch.Update(Net, Berty(true), At(4))).Change);
    }

    [Fact]
    public void Never_connected_player_never_triggers_a_departure()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, Berty(false), At(0));
        Assert.Empty(watch.Update(Net, Berty(false), At(200)));
    }

    [Fact]
    public void Removed_player_is_forgotten_and_another_party_starts_fresh()
    {
        var watch = new PresenceWatch();
        watch.Update(Net, Berty(true), At(0));
        Assert.Empty(watch.Update(Net, [], At(4)));                    // retiré : rien
        Assert.Equal(PresenceChange.Arrived, Assert.Single(watch.Update(Net, Berty(true), At(8))).Change);
        Assert.Empty(watch.Update(Other, Berty(true), At(12)));         // autre partie : premier coup d'œil
    }
}
