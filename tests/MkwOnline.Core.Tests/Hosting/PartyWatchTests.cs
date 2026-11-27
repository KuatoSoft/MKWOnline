using MkwOnline.Core.Hosting;
using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Tests.Hosting;

public class PartyWatchTests
{
    private const string Id = "8056c2e21c000001";

    private static ZtNetwork N(string status, string name = "Soirée 150cc") => new(Id, name, status, status == "OK" ? "172.30.1.83" : null, []);

    [Fact]
    public void Ended_party_is_reported_once()
    {
        var watch = new PartyWatch();
        watch.Update([N("OK")]);
        var loss = Assert.Single(watch.Update([N("ACCESS_DENIED")]));
        Assert.Equal(PartyLossKind.Ended, loss.Kind);
        Assert.Empty(watch.Update([N("ACCESS_DENIED")]));
    }

    [Fact]
    public void Deleted_party_keeps_its_last_known_name()
    {
        var watch = new PartyWatch();
        watch.Update([N("OK")]);
        var loss = Assert.Single(watch.Update([N("NOT_FOUND", name: "")]));
        Assert.Equal(PartyLossKind.Deleted, loss.Kind);
        Assert.Equal("Soirée 150cc", loss.Name);
    }

    [Theory]
    [InlineData("NOT_FOUND")]
    [InlineData("ACCESS_DENIED")]
    public void A_wrong_code_or_a_pending_request_is_not_a_loss(string status)
    {
        var watch = new PartyWatch();
        Assert.Empty(watch.Update([N(status)]));
        Assert.Empty(watch.Update([N(status)]));
    }
}
