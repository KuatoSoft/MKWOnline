using System.Net;
using MkwOnline.Core.Tests.Support;
using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Tests.ZeroTier;

public class ZeroTierCentralTests
{
    [Fact]
    public void Refuses_a_non_https_api_address()
        => Assert.Throws<ArgumentException>(() => new ZeroTierCentral("cle", baseUrl: "http://api.zerotier.com/api/v1"));

    [Fact]
    public async Task Sends_the_key_only_to_the_official_api()
    {
        var fake = new FakeHandler(HttpStatusCode.OK, "[]");
        using var central = new ZeroTierCentral("ma-cle", fake);
        await central.ListNetworksAsync();

        var request = Assert.Single(fake.Requests);
        Assert.Equal("https://api.zerotier.com/api/v1/network", request.Uri.ToString());
        Assert.Equal("token ma-cle", request.Auth);
    }

    [Fact]
    public async Task A_refused_key_gives_a_clear_message()
    {
        using var central = new ZeroTierCentral("mauvaise-cle", new FakeHandler(HttpStatusCode.Unauthorized));
        var error = await Assert.ThrowsAsync<ZeroTierException>(() => central.ListNetworksAsync());
        Assert.Contains("Token ZeroTier refusé", error.Message);
    }

    [Theory]
    [InlineData("0123456789abcdef", "Network ID")]
    [InlineData("  A84AC5C10ACD80E8 ", "Network ID")]
    [InlineData("a1b2c3d4e5", "Node ID")]
    [InlineData("abc def", "espace")]
    [InlineData("abc\ndef", "espace")]
    [InlineData("   ", "Collez")]
    public void A_wrong_kind_of_key_is_explained(string pasted, string expected)
        => Assert.Contains(expected, ZeroTierCentral.CheckKeyShape(pasted));

    [Fact]
    public void A_real_looking_key_passes_the_shape_check()
        => Assert.Null(ZeroTierCentral.CheckKeyShape(" Xy3kP9qLmN2vB7tR4sW8zA1cD5fG6hJ0 "));

    [Fact]
    public async Task ListMembers_reads_authorization_ip_and_name()
    {
        const string json = """
            [{"nodeId":"a1b2c3d4e5","name":"Nova","config":{"authorized":true,"ipAssignments":["172.30.4.12"]},"lastOnline":1795499082312},
             {"nodeId":"aaaaaaaaaa","name":"","config":{"authorized":false,"ipAssignments":[]}}]
            """;
        using var central = new ZeroTierCentral("cle", new FakeHandler(HttpStatusCode.OK, json));
        var members = await central.ListMembersAsync("8056c2e21c3f9a71");

        Assert.Equal(new CentralMember("a1b2c3d4e5", "Nova", true, "172.30.4.12", 1795499082312), members[0]);
        Assert.Equal("Joueur-aaaa", members[1].DisplayName);
    }

    [Fact]
    public async Task CreateNetwork_is_private_with_broadcast_and_a_172_30_subnet()
    {
        var fake = new FakeHandler(HttpStatusCode.OK, """{"id":"8056c2e21c3f9a71","description":"Mode : 150cc","config":{"name":"Soirée"}}""");
        using var central = new ZeroTierCentral("cle", fake);
        var net = await central.CreateNetworkAsync("Soirée", "Mode : 150cc", 4);

        Assert.Equal("8056c2e21c3f9a71", net.Id);
        var body = fake.Requests[0].Body!;
        Assert.Contains("\"private\":true", body);
        Assert.Contains("\"enableBroadcast\":true", body);
        Assert.Contains("172.30.4.0/24", body);
        Assert.Contains("MKWOnline:game-only", body);
    }

    [Fact]
    public async Task A_new_party_never_starts_open_even_if_zerotier_ignores_the_rules_at_creation()
    {
        // ZeroTier répond à la création avec ses règles par défaut (vu en vrai le 27/11/2026) :
        // l'outil doit reposer la protection tout de suite.
        var fake = new FakeHandler(HttpStatusCode.OK, """{"id":"8056c2e21c3f9a71","rulesSource":"# default rule set\naccept;","config":{"name":"Soirée"}}""");
        using var central = new ZeroTierCentral("cle", fake);
        await central.CreateNetworkAsync("Soirée", "Mode : 150cc", 4);

        Assert.Equal(2, fake.Requests.Count);
        Assert.Equal(HttpMethod.Post, fake.Requests[1].Method);
        Assert.EndsWith("network/8056c2e21c3f9a71", fake.Requests[1].Uri.AbsolutePath);
        Assert.Contains("MKWOnline:game-only", fake.Requests[1].Body);
    }

    [Fact]
    public async Task A_server_error_shows_zerotier_explanation()
    {
        var body = """{"type":"internal","message":"error processing post request: 5,8,Missing argument(s) to match"}""";
        using var central = new ZeroTierCentral("cle", new FakeHandler(HttpStatusCode.InternalServerError, body));
        var error = await Assert.ThrowsAsync<ZeroTierException>(() => central.SetGameOnlyAsync("8056c2e21c3f9a71", true));
        Assert.Contains("(500)", error.Message);
        Assert.Contains("Missing argument", error.Message);
    }

    [Fact]
    public async Task Update_network_changes_only_name_and_mode()
    {
        var fake = new FakeHandler(HttpStatusCode.OK, """{"id":"8056c2e21c3f9a71","description":"Mode : 200cc · mod","config":{"name":"Nouveau nom"}}""");
        using var central = new ZeroTierCentral("cle", fake);
        var net = await central.UpdateNetworkAsync("8056c2e21c3f9a71", "Nouveau nom", "Mode : 200cc · mod");

        Assert.Equal("Nouveau nom", net.Name);
        Assert.EndsWith("/network/8056c2e21c3f9a71", fake.Requests[0].Uri.ToString());
        var body = fake.Requests[0].Body!;
        Assert.Contains("Nouveau nom", body);
        Assert.DoesNotContain("rulesSource", body);    // la protection ne bouge pas
        Assert.DoesNotContain("ipAssignmentPools", body); // ni les adresses des joueurs
        Assert.DoesNotContain("private", body);
    }

    [Theory]
    [InlineData("Mode : 50cc", "50cc")]
    [InlineData("Mode : 200cc", "150cc")]       // 200cc : un mod depuis la v0.2.14, plus un mode
    [InlineData("Mode : 200cc · mod", "150cc")]
    [InlineData("Mode : 999cc", "150cc")]
    [InlineData("", "150cc")]
    [InlineData(null, "150cc")]
    public void Party_mode_is_read_from_the_description(string? description, string expected)
        => Assert.Equal(expected, MkwOnline.Core.Hosting.PartyMode.FromDescription(description));

    [Theory]
    [InlineData("Mode : 150cc | Langue : en", "150cc", "en")]
    [InlineData("Mode : 100cc | Langue : fr", "100cc", "fr")]
    [InlineData("Mode : 100cc", "100cc", "fr")]              // partie d'avant la v0.2.7 : français
    [InlineData("Mode : 50cc | Langue : de", "50cc", "fr")]  // langue inconnue : français
    [InlineData(null, "150cc", "fr")]
    public void Party_language_is_read_from_the_description(string? description, string mode, string lang)
    {
        Assert.Equal(mode, MkwOnline.Core.Hosting.PartyMode.FromDescription(description));
        Assert.Equal(lang, MkwOnline.Core.Hosting.PartyMode.LangFromDescription(description));
    }

    [Fact]
    public void Party_mode_and_language_round_trip()
    {
        var d = MkwOnline.Core.Hosting.PartyMode.Describe("50cc", "en");
        Assert.Equal("Mode : 50cc | Langue : en", d);
        Assert.Equal("50cc", MkwOnline.Core.Hosting.PartyMode.FromDescription(d));
        Assert.Equal("en", MkwOnline.Core.Hosting.PartyMode.LangFromDescription(d));
        Assert.Equal("EN", MkwOnline.Core.Hosting.PartyLang.Short("en"));
        Assert.Equal("Français", MkwOnline.Core.Hosting.PartyLang.Label(null));
    }

    [Fact]
    public void Party_mods_round_trip_in_the_description()
    {
        var d = MkwOnline.Core.Hosting.PartyMode.Describe("150cc", "fr", ["200cc", "Ranycing", "200cc", "bad|name", ""]);
        Assert.Equal("Mode : 150cc | Langue : fr | Mods : 200cc, Ranycing", d);
        Assert.Equal(["200cc", "Ranycing"], MkwOnline.Core.Hosting.PartyMode.ModsFromDescription(d));
        Assert.Equal("150cc", MkwOnline.Core.Hosting.PartyMode.FromDescription(d));
        Assert.Equal("fr", MkwOnline.Core.Hosting.PartyMode.LangFromDescription(d));
        Assert.Empty(MkwOnline.Core.Hosting.PartyMode.ModsFromDescription("Mode : 150cc | Langue : en"));
        Assert.Equal("Mode : 150cc | Langue : en", MkwOnline.Core.Hosting.PartyMode.Describe("150cc", "en", []));
    }

    [Fact]
    public void Missing_mods_are_found_whatever_the_case()
    {
        Assert.Equal(["Ranycing"], MkwOnline.Core.Hosting.PartyMods.Missing(["200CC", "Ranycing"], ["200cc"]));
        Assert.Empty(MkwOnline.Core.Hosting.PartyMods.Missing([], ["200cc"]));
        Assert.Equal(6, MkwOnline.Core.Hosting.PartyMods.Clean(Enumerable.Range(1, 9).Select(i => $"mod{i}")).Count);
    }

    [Fact]
    public void Only_installed_mods_are_passed_to_the_game_with_their_folder_name()
        => Assert.Equal(["Ranycing"], MkwOnline.Core.Game.GameLauncher.ModArguments(["ranycing", "Absent"], ["200cc", "Ranycing"]));

    [Fact]
    public void Party_mode_round_trips_and_unknown_falls_back()
    {
        foreach (var mode in MkwOnline.Core.Hosting.PartyMode.All)
            Assert.Equal(mode, MkwOnline.Core.Hosting.PartyMode.FromDescription(MkwOnline.Core.Hosting.PartyMode.Describe(mode)));
        Assert.Equal("Mode : 150cc | Langue : fr", MkwOnline.Core.Hosting.PartyMode.Describe("n'importe quoi"));
    }

    [Fact]
    public void Game_only_rules_let_only_the_game_ports_through()
    {
        var rules = ZeroTierCentral.GameOnlyRules;
        Assert.StartsWith(ZeroTierCentral.GameOnlyMarker, rules);
        Assert.Contains("dport 49152", rules);
        Assert.Contains("dport 35000", rules);
        // ZeroTier refuse « ipprotocol icmp » (erreur 500) : protocoles en numéro.
        Assert.DoesNotContain("ipprotocol icmp", rules);
        Assert.DoesNotContain("ipprotocol udp", rules);
        Assert.EndsWith("drop;", rules.TrimEnd());
        Assert.DoesNotContain("accept;", rules);
    }

    [Fact]
    public async Task Protection_can_be_turned_off_and_is_read_back()
    {
        var fake = new FakeHandler(HttpStatusCode.OK, "{}");
        using var central = new ZeroTierCentral("cle", fake);
        await central.SetGameOnlyAsync("8056c2e21c3f9a71", false);
        Assert.DoesNotContain("game-only", fake.Requests[0].Body!);
        Assert.EndsWith("/network/8056c2e21c3f9a71", fake.Requests[0].Uri.ToString());

        using var doc = System.Text.Json.JsonDocument.Parse("""{"id":"8056c2e21c3f9a71","rulesSource":"# MKWOnline:game-only\ndrop;","config":{}}""");
        Assert.True(ZeroTierCentral.ParseNetwork(doc.RootElement)!.GameOnly);
    }

    [Fact]
    public async Task Rejects_invalid_ids_before_calling_the_api()
    {
        var fake = new FakeHandler(HttpStatusCode.OK);
        using var central = new ZeroTierCentral("cle", fake);
        await Assert.ThrowsAsync<ArgumentException>(() => central.SetAuthorizedAsync("8056c2e21c3f9a71", "../../x", true));
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public void FreeSubnetOctet_skips_used_subnets()
    {
        var nets = new[]
        {
            new CentralNetwork("8056c2e21c3f9a71", "a", "", ["172.30.1.0/24"]),
            new CentralNetwork("8056c2e21c3f9a72", "b", "", ["172.30.2.0/24", "10.0.0.0/8"]),
        };
        Assert.Equal(3, ZeroTierCentral.FreeSubnetOctet(nets));
    }
}
