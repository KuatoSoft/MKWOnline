using System.Net;
using MkwOnline.Core.Relay;

namespace MkwOnline.Core.Tests;

public class DiscordCardTests
{
    private const string Net = "8056c2e21c000001";
    private static readonly DateTime T0 = new(2026, 11, 24, 21, 0, 0, DateTimeKind.Utc);

    /// <summary>Une demande suivie de sa réponse (l'envoi réservé est libéré).</summary>
    private static bool Ask(DiscordCard card, string net, string key, DateTime now, bool userAction)
    {
        var send = card.ShouldSend(net, key, now, userAction);
        card.EndSend();
        return send;
    }

    [Fact]
    public void A_published_card_is_resent_on_change_or_once_a_minute()
    {
        var card = new DiscordCard();
        Assert.True(Ask(card, Net, "a", T0, userAction: false));
        card.Succeeded(Net, "a", T0);
        Assert.Equal(CardState.Published, card.State);
        Assert.False(Ask(card, Net, "a", T0.AddSeconds(30), userAction: false));
        Assert.True(Ask(card, Net, "b", T0.AddSeconds(30), userAction: false));
        Assert.True(Ask(card, Net, "a", T0.AddSeconds(61), userAction: false));
    }

    [Fact]
    public void Never_two_sends_at_the_same_time_even_for_a_new_party()
    {
        // « Ma partie » et la surveillance de fond publient en même temps : c'est ce qui faisait deux cartes.
        var card = new DiscordCard();
        Assert.True(card.ShouldSend(Net, "a", T0, userAction: false));
        Assert.False(card.ShouldSend(Net, "a", T0, userAction: false));
        Assert.False(card.ShouldSend(Net, "b", T0, userAction: true));
        card.Succeeded(Net, "a", T0);
        card.EndSend();
        Assert.True(card.ShouldSend(Net, "b", T0.AddSeconds(1), userAction: false));
    }

    [Fact]
    public void Anti_spam_waits_for_the_relay_delay_then_sends_alone()
    {
        var card = new DiscordCard();
        card.ShouldSend(Net, "a", T0, false);
        card.EndSend();
        card.Failed(Net, "a", new RelayException("Une annonce toutes les 2 minutes au plus.", HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(119)), T0);
        Assert.Equal(CardState.Waiting, card.State);
        Assert.Equal("1:59", DiscordCard.Countdown(card.Remaining(T0)));
        Assert.False(Ask(card, Net, "b", T0.AddSeconds(60), false)); // un changement n'y fait rien : le relais refuserait
        Assert.InRange(card.WaitProgress(T0.AddSeconds(59)), 0.49, 0.51); // à mi-chemin des 2 minutes
        Assert.True(Ask(card, Net, "b", T0.AddSeconds(119), false));
    }

    [Fact]
    public void A_refusal_retries_after_a_minute_or_on_click()
    {
        var card = new DiscordCard();
        card.ShouldSend(Net, "a", T0, false);
        card.EndSend();
        card.Failed(Net, "a", new RelayException("Discord refuse la carte.", HttpStatusCode.BadGateway), T0);
        Assert.Equal(CardState.Failed, card.State);
        Assert.Equal("Discord refuse la carte.", card.Problem);
        Assert.False(Ask(card, Net, "a", T0.AddSeconds(20), false));
        Assert.True(Ask(card, Net, "a", T0.AddSeconds(20), userAction: true));
        Assert.True(Ask(card, Net, "a", T0.AddSeconds(60), false));
    }

    [Fact]
    public void Another_party_starts_from_scratch()
    {
        var card = new DiscordCard();
        card.Succeeded(Net, "a", T0);
        Assert.True(Ask(card, "1111111111111111", "a", T0.AddSeconds(1), false));
        Assert.Equal(CardState.Sending, card.State);
        Assert.Null(card.UpdatedAt);
    }

    [Theory]
    [InlineData("""{"error":"x","retryAfter":179}""", null, 179)]
    [InlineData("""{"error":"Une annonce toutes les 5 minutes au plus : réessaie dans 3 min."}""", null, 180)]
    [InlineData("""{"error":"x"}""", 42, 42)]
    [InlineData("""{"error":"x","retryAfter":99999}""", null, 3600)]
    [InlineData("pas du json", null, null)]
    public void The_relay_delay_is_read_from_its_answer(string body, int? headerSeconds, int? expectedSeconds)
    {
        var header = headerSeconds is { } h ? TimeSpan.FromSeconds(h) : (TimeSpan?)null;
        Assert.Equal(expectedSeconds, (int?)RelayClient.ParseRetryAfter(body, header)?.TotalSeconds);
    }

    [Theory]
    [InlineData(20, "il y a 20 s")]
    [InlineData(0, "il y a 1 s")]
    [InlineData(185, "il y a 3 min")]
    public void Last_update_reads_naturally(int seconds, string expected) => Assert.Equal(expected, DiscordCard.Ago(TimeSpan.FromSeconds(seconds)));
}
