using MkwOnline.Core.Storage;

namespace MkwOnline.Core.Tests.Storage;

public class IniFileTests
{
    // Extrait du vrai game\mkw.ini du jeu.
    private const string GameIni =
        "romfs = C:\\Jeux\\romfs\n" +
        "pipe_autosave_s = 0\n" +
        "\n" +
        "[display]\n" +
        "fps = 60\n" +
        "\n" +
        "[language]\n" +
        "menu_lang = fr\n" +
        "lan = 0\n" +
        "\n" +
        "[hacks]\n" +
        "skip_movies = 1\n";

    [Fact]
    public void GetValue_reads_a_key_in_its_section()
    {
        Assert.Equal("0", IniFile.GetValue(GameIni, "language", "lan"));
        Assert.Equal("60", IniFile.GetValue(GameIni, "display", "fps"));
        Assert.Equal("0", IniFile.GetValue(GameIni, "", "pipe_autosave_s"));
        Assert.Null(IniFile.GetValue(GameIni, "display", "lan"));
    }

    [Fact]
    public void SetValue_replaces_an_existing_key_and_keeps_everything_else()
    {
        var result = IniFile.SetValue(GameIni, "language", "lan", "1");
        Assert.Equal(GameIni.Replace("lan = 0", "lan = 1"), result);
    }

    [Fact]
    public void SetValue_adds_a_missing_key_at_the_end_of_its_section()
    {
        var result = IniFile.SetValue(GameIni, "hacks", "lan_ip", "172.30.1.130");
        Assert.Equal("172.30.1.130", IniFile.GetValue(result, "hacks", "lan_ip"));
        Assert.Contains("skip_movies = 1\nlan_ip = 172.30.1.130\n", result);
    }

    [Fact]
    public void SetValue_adds_a_missing_section()
    {
        var result = IniFile.SetValue("a = 1\n", "network", "LAN", "1");
        Assert.Equal("a = 1\n\n[network]\nLAN = 1\n", result);
    }

    [Fact]
    public void SetValue_keeps_windows_line_endings()
    {
        var crlf = GameIni.Replace("\n", "\r\n");
        var result = IniFile.SetValue(crlf, "language", "lan", "1");
        Assert.DoesNotContain("\n[", result.Replace("\r\n", ""));
        Assert.Contains("lan = 1\r\n", result);
    }

    [Fact]
    public void SetValue_refuses_a_value_with_a_line_break()
        => Assert.Throws<ArgumentException>(() => IniFile.SetValue(GameIni, "hacks", "lan_ip", "1.2.3.4\nevil = 1"));

    [Fact]
    public void SetValue_on_an_empty_file_creates_the_section()
        => Assert.Equal("[hacks]\nlan_ip = 172.30.1.130\n", IniFile.SetValue("", "hacks", "lan_ip", "172.30.1.130"));
}
