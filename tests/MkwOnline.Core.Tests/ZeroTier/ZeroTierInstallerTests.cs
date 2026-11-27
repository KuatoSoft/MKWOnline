using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Tests.ZeroTier;

public class ZeroTierInstallerTests
{
    [Theory]
    [InlineData("CN=\"ZeroTier, Inc.\", O=\"ZeroTier, Inc.\", L=Irvine, S=California, C=US", true)]
    [InlineData("CN=ZEROTIER, INC., O=ZEROTIER, INC., C=US", true)]
    [InlineData("CN=\"ZeroTier, Inc. Fake\", O=Evil Corp, C=US", false)]
    [InlineData("CN=Evil Corp, O=Evil Corp, C=US", false)]
    [InlineData("CN=ZeroTierr Inc, C=US", false)]
    [InlineData(null, false)]
    public void Only_zerotier_inc_is_trusted(string? subject, bool expected)
        => Assert.Equal(expected, ZeroTierInstaller.IsTrustedPublisher(subject));

    [Theory]
    [InlineData(0, true)]
    [InlineData(3010, true)]
    [InlineData(1603, false)]
    public void Msi_exit_codes(int code, bool ok) => Assert.Equal(ok, ZeroTierInstaller.IsMsiSuccess(code));

    [Theory]
    [InlineData(1602)]
    [InlineData(1223)]
    public void Saying_no_to_windows_is_a_cancel(int code) => Assert.True(ZeroTierInstaller.IsUserCancel(code));

    [Fact]
    public void An_unsigned_file_is_refused()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "pas un installateur");
            Assert.False(ZeroTierInstaller.IsSignedByZeroTier(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
