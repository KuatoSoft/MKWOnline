using MkwOnline.Core.Networking;

namespace MkwOnline.Core.Tests;

public class PingMeterTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData(5, 4)]
    [InlineData(40, 4)]
    [InlineData(55, 3)]
    [InlineData(90, 2)]
    [InlineData(250, 1)]
    public void Signal_bars(int? ms, int bars) => Assert.Equal(bars, PingMeter.Bars(ms));

    [Fact]
    public void A_single_spike_does_not_move_the_displayed_ping()
    {
        var meter = new PingMeter();
        meter.Record("172.30.1.83", 20);
        meter.Record("172.30.1.83", 22);
        Assert.Equal(22, meter.Record("172.30.1.83", 400));
    }

    [Fact]
    public void A_lost_ping_keeps_the_last_answers_and_all_lost_gives_unknown()
    {
        var meter = new PingMeter();
        meter.Record("172.30.1.83", 30);
        Assert.Equal(30, meter.Record("172.30.1.83", null));
        meter.Record("172.30.1.83", null);
        Assert.Null(meter.Record("172.30.1.83", null));
    }
}
