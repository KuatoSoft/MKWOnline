using System.Net;
using MkwOnline.Core.Game;
using MkwOnline.Core.Networking;
using MkwOnline.Core.Storage;
using MkwOnline.Core.Tests.Support;

namespace MkwOnline.Core.Tests.Game;

public class GameTests
{
    /// <summary>Fausse installation : mkw.exe vide, mkw.ini racine qui pointe vers un dossier game séparé.</summary>
    private static (TempDir Dir, GameInstall Game) FakeInstall(string gameIni = "[language]\nmenu_lang = fr\n")
    {
        var dir = new TempDir();
        var install = Directory.CreateDirectory(Path.Combine(dir.Path, "mkw-recomp")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(dir.Path, "data", "game")).FullName;
        File.WriteAllText(Path.Combine(install, "mkw.exe"), "");
        File.WriteAllText(Path.Combine(install, "mkw.ini"), $"[launcher]\ngame_dir = \"{game}\"\n");
        File.WriteAllText(Path.Combine(game, "mkw.ini"), gameIni);
        Directory.CreateDirectory(Path.Combine(game, "mods", "MonMod"));
        File.WriteAllText(Path.Combine(game, "mods", "MonMod", "mod.json"), "{}");
        Directory.CreateDirectory(Path.Combine(game, "mods", ".merged"));
        Directory.CreateDirectory(Path.Combine(game, "mods", "SansManifeste"));
        return (dir, GameInstall.FromFolder(install)!);
    }

    [Theory]
    [InlineData("""{"done":{"generate":"c9bbcb75a9ac9a49 1.0.0 5ecf578071b13718"},"port":"0.1.18"}""", "1.0.0", "0.1.18")]
    [InlineData("""{"done":{"compile":"c9bbcb75a9ac9a49 1.8.0 windows 6c8f4eb4473b1fac"}}""", "1.8.0", null)]
    [InlineData("""{"done":{"shaders":"1.8.0 09995a8f8e090b61"},"port":"pas une version"}""", "1.8.0", null)]
    public void Game_version_is_read_from_the_recomp_setup_state(string json, string game, string? port)
    {
        var version = GameInstall.ParseSetupState(json);
        Assert.NotNull(version);
        Assert.Equal(game, version!.Game);
        Assert.Equal(port, version.Port);
    }

    [Theory]
    [InlineData("""{"done":{}}""")]
    [InlineData("""{"done":{"generate":"pas de version ici"}}""")]
    [InlineData("""[]""")]
    [InlineData("""pas du json""")]
    public void Unprepared_or_broken_setup_state_gives_no_version(string json)
        => Assert.Null(GameInstall.ParseSetupState(json));

    [Fact]
    public void Game_version_is_found_in_the_game_folder_or_next_to_mkw_exe()
    {
        var (dir, game) = FakeInstall();
        using (dir)
        {
            Assert.Null(game.ReadVersion());
            File.WriteAllText(Path.Combine(game.InstallDir, "setup-state.json"), """{"done":{"generate":"x 1.0.0 y"}}""");
            Assert.Equal("1.0.0", game.ReadVersion()!.Game);
            File.WriteAllText(Path.Combine(game.GameDir, "setup-state.json"), """{"done":{"generate":"x 1.8.0 y"}}""");
            Assert.Equal("1.8.0", game.ReadVersion()!.Game); // le dossier « game » passe en premier
        }
    }

    [Theory]
    [InlineData("1.8.0", true)]
    [InlineData("10.20.300", true)]
    [InlineData("1.8", false)]
    [InlineData("1.8.0-beta", false)]
    [InlineData(null, false)]
    public void Only_plain_version_numbers_are_sent(string? text, bool ok) => Assert.Equal(ok, GameInstall.IsVersion(text));

    [Fact]
    public void FromFolder_follows_game_dir_from_the_root_ini()
    {
        var (dir, game) = FakeInstall();
        using (dir)
        {
            Assert.EndsWith(Path.Combine("data", "game"), game.GameDir);
        }
    }

    [Fact]
    public void FromFolder_needs_mkw_exe()
    {
        using var dir = new TempDir();
        Assert.Null(GameInstall.FromFolder(dir.Path));
    }

    [Fact]
    public void ListMods_only_keeps_real_mods()
    {
        var (dir, game) = FakeInstall();
        using (dir)
        {
            Assert.Equal(["MonMod"], game.ListMods());
        }
    }

    [Fact]
    public void WriteLanSettings_writes_where_the_game_menu_writes_and_makes_a_backup()
    {
        var (dir, game) = FakeInstall();
        using (dir)
        {
            GameLauncher.WriteLanSettings(game, IPAddress.Parse("172.30.4.12"));
            var text = File.ReadAllText(game.SettingsIni);

            Assert.Equal("1", IniFile.GetValue(text, "language", "lan"));
            Assert.Equal("172.30.4.12", IniFile.GetValue(text, "hacks", "lan_ip"));
            Assert.Equal("fr", IniFile.GetValue(text, "language", "menu_lang"));
            Assert.Equal("[language]\nmenu_lang = fr\n", File.ReadAllText(game.SettingsIni + GameLauncher.BackupSuffix));
        }
    }

    [Fact]
    public void WriteLanSettings_with_no_ip_turns_lan_off_and_keeps_the_old_ip()
    {
        var (dir, game) = FakeInstall("[language]\nlan = 1\n[hacks]\nlan_ip = 172.30.4.12\n");
        using (dir)
        {
            GameLauncher.WriteLanSettings(game, null);
            var text = File.ReadAllText(game.SettingsIni);
            Assert.Equal("0", IniFile.GetValue(text, "language", "lan"));
            Assert.Equal("172.30.4.12", IniFile.GetValue(text, "hacks", "lan_ip"));
        }
    }

    [Fact]
    public void ResolveLanIp_auto_uses_the_zerotier_ip_otherwise_the_chosen_card()
    {
        var cards = new[] { new NetworkAdapter("{eth}", "Ethernet", "Realtek", "192.168.1.67", false) };

        Assert.Equal(IPAddress.Parse("172.30.1.130"), NetworkAdapters.ResolveLanIp(AppSettings.AutoAdapter, "172.30.1.130", cards));
        Assert.Equal(IPAddress.Parse("192.168.1.67"), NetworkAdapters.ResolveLanIp("{eth}", "172.30.1.130", cards));
        Assert.Null(NetworkAdapters.ResolveLanIp("{carte-debranchee}", "172.30.1.130", cards));
        Assert.Null(NetworkAdapters.ResolveLanIp(AppSettings.AutoAdapter, null, cards));
    }

    [Fact]
    public void A_personal_mod_unticked_in_the_party_is_still_loaded_in_my_game()
    {
        // Le mod « graphismes allégés » n'est pas demandé aux autres, mais reste chargé chez moi.
        var mods = GameLauncher.ModsToLoad(["200cc"], ["LowGraphics", "200CC"]);
        Assert.Equal(["200cc", "LowGraphics"], mods);
    }

    [Fact]
    public void Without_party_mods_my_own_mods_are_still_loaded()
        => Assert.Equal(["LowGraphics"], GameLauncher.ModsToLoad([], ["LowGraphics", " "]));

    [Fact]
    public void The_players_own_network_choice_comes_back_exactly_after_the_party()
    {
        // Menu du jeu réglé sur l'Ethernet pour le LAN à la maison : après la partie en ligne, il doit le retrouver.
        var (dir, game) = FakeInstall("[language]\nmenu_lang = fr\nlan = 1\n[hacks]\nlan_ip = 192.168.1.67\n");
        using (dir)
        {
            var before = GameLauncher.ReadLanSettings(game);
            GameLauncher.WriteLanSettings(game, IPAddress.Parse("172.30.4.12"));   // la partie
            GameLauncher.RestoreLanSettings(game, before);                         // on quitte
            var text = File.ReadAllText(game.SettingsIni);
            Assert.Equal("1", IniFile.GetValue(text, "language", "lan"));
            Assert.Equal("192.168.1.67", IniFile.GetValue(text, "hacks", "lan_ip"));
            Assert.Equal("fr", IniFile.GetValue(text, "language", "menu_lang"));
        }
    }

    [Fact]
    public void Lines_the_player_never_had_are_removed_after_the_party()
    {
        // Jeu fraîchement installé, sans réglage LAN : on ne laisse pas l'IP d'une ancienne partie.
        var (dir, game) = FakeInstall();
        using (dir)
        {
            var before = GameLauncher.ReadLanSettings(game);
            GameLauncher.WriteLanSettings(game, IPAddress.Parse("172.30.4.12"));
            GameLauncher.RestoreLanSettings(game, before);
            var text = File.ReadAllText(game.SettingsIni);
            Assert.Null(IniFile.GetValue(text, "language", "lan"));
            Assert.Null(IniFile.GetValue(text, "hacks", "lan_ip"));
            Assert.Equal("fr", IniFile.GetValue(text, "language", "menu_lang"));
        }
    }

    [Fact]
    public void Nothing_is_restored_into_another_game_folder()
    {
        var (dir, game) = FakeInstall("[hacks]\nlan_ip = 172.30.4.12\n");
        using (dir)
        {
            GameLauncher.RestoreLanSettings(game, new GameLauncher.LanBackup(@"C:\autre\mkw.ini", "1", "10.0.0.5"));
            Assert.Equal("[hacks]\nlan_ip = 172.30.4.12\n", File.ReadAllText(game.SettingsIni));
        }
    }

    [Fact]
    public void RemoveKey_only_removes_that_key_in_that_section()
    {
        var text = "[language]\nlan = 1\nmenu_lang = fr\n[other]\nlan = 7\n";
        Assert.Equal("[language]\nmenu_lang = fr\n[other]\nlan = 7\n", IniFile.RemoveKey(text, "language", "lan"));
        Assert.Equal(text, IniFile.RemoveKey(text, "language", "absent"));
    }
}