using System.Net;
using MkwOnline.Core.Relay;
using MkwOnline.Core.Tests.Support;

namespace MkwOnline.Core.Tests;

public class RelayTests
{
    [Theory]
    [InlineData("https://mkwonline-relay.abc.workers.dev/", "https://mkwonline-relay.abc.workers.dev")]
    [InlineData("  https://relay.example.com  ", "https://relay.example.com")]
    [InlineData("http://relay.example.com", null)]
    [InlineData("relay.example.com", null)]
    public void Relay_address_must_be_https(string input, string? expected) => Assert.Equal(expected, RelayClient.NormalizeUrl(input));

    [Theory]
    [InlineData("mkwlan://join/8056c2e21c000001", "8056c2e21c000001")]
    [InlineData("mkwlan://join/8056C2E21C000001/", "8056c2e21c000001")]
    [InlineData("mkwlan://join/../../x", null)]
    [InlineData("mkwlan://delete/8056c2e21c000001", null)]
    [InlineData("https://join/8056c2e21c000001", null)]
    [InlineData(null, null)]
    public void Join_links_only_carry_a_valid_code(string? link, string? expected) => Assert.Equal(expected, JoinLink.ParseNetworkId(link));

    [Fact]
    public void Login_callback_is_read_from_the_request_line()
    {
        var q = DiscordLogin.ParseRequestLine("GET /callback?state=abc&token=t%2Bk HTTP/1.1")!;
        Assert.Equal("abc", q["state"]);
        Assert.Equal("t+k", q["token"]);
        Assert.Null(DiscordLogin.ParseRequestLine("GET /autre?state=abc HTTP/1.1"));
        Assert.Null(DiscordLogin.ParseRequestLine("POST /callback?state=abc HTTP/1.1"));
    }

    [Fact]
    public async Task Relay_errors_show_the_relay_message()
    {
        using var relay = new RelayClient("https://r.example.com", "jeton-de-test-assez-long", new FakeHandler(HttpStatusCode.TooManyRequests,
            """{"error":"Une annonce toutes les 5 minutes au plus : réessaie dans 3 min."}"""));
        var e = await Assert.ThrowsAsync<RelayException>(() => relay.UpsertPartyAsync("8056c2e21c000001", "Soirée", "150cc", []));
        Assert.Contains("5 minutes", e.Message);
    }

    [Fact]
    public void Player_screen_shows_the_host_first_then_me_and_hides_pending_requests()
    {
        LobbyPlayer P(string node, string state) => new(node, state, 3, $"J-{node}", null);
        var lobby = new[] { P("aaaaaaaaaa", "accepted"), P("bbbbbbbbbb", "pending"), P("cccccccccc", "accepted"), P("dddddddddd", "host") };
        var order = LobbyOrder.ForPlayer(lobby, "cccccccccc").Select(p => p.NodeId);
        Assert.Equal(["dddddddddd", "cccccccccc", "aaaaaaaaaa"], order);
    }

    [Fact]
    public async Task The_session_token_is_sent_as_bearer_and_lobby_has_no_names_from_the_host()
    {
        var fake = new FakeHandler(HttpStatusCode.OK, "{}");
        using var relay = new RelayClient("https://r.example.com", "jeton-de-test-assez-long", fake);
        await relay.UpsertPartyAsync("8056c2e21c000001", "Soirée", "150cc", [new LobbyEntry("a1b2c3d4e5", "host", 4)]);
        var request = Assert.Single(fake.Requests);
        Assert.Equal("Bearer jeton-de-test-assez-long", request.Auth);
        Assert.DoesNotContain("\"name\":\"Joueur\"", request.Body);
        Assert.Contains("\"bars\":4", request.Body);
    }
}
