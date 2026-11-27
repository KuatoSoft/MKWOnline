namespace MkwOnline.Core.Tests;

public class ValidationTests
{
    [Theory]
    [InlineData("https://cdn.discordapp.com/avatars/123/abc.png?size=128", true)]
    [InlineData("https://cdn.discordapp.com/embed/avatars/2.png", true)]
    [InlineData("http://cdn.discordapp.com/avatars/123/abc.png", false)]
    [InlineData("https://cdn.discordapp.com.evil.example/a.png", false)]
    [InlineData("https://cdn.discordapp.com:8443/a.png", false)]
    [InlineData("file:///C:/image.png", false)]
    [InlineData(null, false)]
    public void Only_discord_avatars_are_shown(string? url, bool shown) => Assert.Equal(shown, Validation.DiscordAvatarUri(url) is not null);

    [Theory]
    [InlineData("8056c2e21c3f9a71", "8056c2e21c3f9a71")]
    [InlineData("  8056C2E21C3F9A71  ", "8056c2e21c3f9a71")]
    [InlineData("8056c2e21c3f9a7", null)]       // 15 caractères
    [InlineData("8056c2e21c3f9a71a", null)]     // 17 caractères
    [InlineData("8056c2e21c3f9a7z", null)]      // lettre hors a-f
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeNetworkId(string? input, string? expected)
        => Assert.Equal(expected, Validation.NormalizeNetworkId(input));

    [Theory]
    [InlineData("172.30.1.130", true)]
    [InlineData("192.168.1.67", true)]
    [InlineData("169.254.10.1", false)]          // adresse auto-attribuée
    [InlineData("0.0.0.0", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("1.2.3.4\nOtherKey = x", false)] // tentative d'injection dans mkw.ini (faille de la v1)
    [InlineData("1.2.3", false)]
    [InlineData("999.1.1.1", false)]
    [InlineData(" 172.30.1.130", false)]
    [InlineData("fc76::1", false)]
    public void TryParseUsableIPv4(string input, bool expected)
        => Assert.Equal(expected, Validation.TryParseUsableIPv4(input, out _));

    [Fact]
    public void FirstUsableIPv4_skips_ipv6_and_keeps_the_ipv4()
        => Assert.Equal("172.30.1.130", Validation.FirstUsableIPv4(["fc76:81f0::1/40", "172.30.1.130/24"]));

    [Theory]
    [InlineData("  Nova  ", "Nova")]
    [InlineData("Le   Roi\ndu\tdrift", "Le Roi du drift")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789", "abcdefghijklmnopqrstuvwxyz012345")]
    public void CleanPlayerName(string? input, string? expected)
        => Assert.Equal(expected, Validation.CleanPlayerName(input));
}
