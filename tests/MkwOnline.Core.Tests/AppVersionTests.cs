using MkwOnline.Core;

namespace MkwOnline.Core.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("0.2.0", "2026-11-24T20:50", "v0.2.0 · 24/11 20:50")]
    [InlineData("0.2.1", null, "v0.2.1")]
    [InlineData("0.2.1", "pas une date", "v0.2.1")]
    [InlineData(null, "2026-11-24T20:50", "v? · 24/11 20:50")]
    public void The_version_shows_the_number_and_the_build_time(string? version, string? stamp, string expected)
        => Assert.Equal(expected, AppVersion.Label(version, stamp));
}
