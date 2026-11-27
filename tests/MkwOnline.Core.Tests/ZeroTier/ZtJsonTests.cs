using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Tests.ZeroTier;

/// <summary>Réponses au format réel de l'API locale de ZeroTier (relevées sur un PC).</summary>
public class ZtJsonTests
{
    [Fact]
    public void ParseStatus()
    {
        var status = ZtJson.ParseStatus("""{"address":"a1b2c3d4e5","online":true,"version":"1.16.2"}""");
        Assert.Equal(new ZtStatus("a1b2c3d4e5", true, "1.16.2"), status);
    }

    [Fact]
    public void ParseNetworks_keeps_the_ipv4_and_the_status()
    {
        const string json = """
            [{"id":"fedcba9876543210","name":"Soirée 150cc","status":"OK",
              "assignedAddresses":["fc76:81f0:f030:3054:6042::1/40","172.30.1.130/24"]},
             {"id":"8056c2e21c3f9a71","name":"","status":"ACCESS_DENIED","assignedAddresses":[]},
             {"id":"pas-un-id","status":"OK"}]
            """;
        var nets = ZtJson.ParseNetworks(json);

        Assert.Equal(2, nets.Count);
        Assert.Equal("172.30.1.130", nets[0].IPv4);
        Assert.True(nets[0].IsReady);
        Assert.False(nets[1].IsReady);
    }

    [Fact]
    public void ParsePeers_tells_direct_from_relay()
    {
        const string json = """
            [{"address":"aaaaaaaaaa","latency":22,"role":"LEAF","paths":[{"active":true,"expired":false}]},
             {"address":"bbbbbbbbbb","latency":-1,"role":"LEAF","paths":[]},
             {"address":"cccccccccc","latency":80,"role":"LEAF","paths":[{"active":true,"expired":true}]}]
            """;
        var peers = ZtJson.ParsePeers(json);

        Assert.Equal(new ZtPeer("aaaaaaaaaa", 22, true, "LEAF"), peers[0]);
        Assert.Null(peers[1].LatencyMs);
        Assert.False(peers[1].HasDirectPath);
        Assert.False(peers[2].HasDirectPath);
    }
}
