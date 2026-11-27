using MkwOnline.Core.Storage;
using MkwOnline.Core.Tests.Support;

namespace MkwOnline.Core.Tests.Storage;

public class BanListAndSettingsTests
{
    [Fact]
    public void A_ban_survives_a_restart()
    {
        using var dir = new TempDir();
        var file = dir.File("bans.json");

        new BanList(file).Add("a1b2c3d4e5");

        Assert.True(new BanList(file).Contains("a1b2c3d4e5"));
    }

    [Fact]
    public void Unban_is_saved_too()
    {
        using var dir = new TempDir();
        var file = dir.File("bans.json");
        var bans = new BanList(file);
        bans.Add("a1b2c3d4e5");
        bans.Remove("a1b2c3d4e5");

        Assert.False(new BanList(file).Contains("a1b2c3d4e5"));
    }

    [Fact]
    public void A_broken_bans_file_is_ignored_and_invalid_ids_are_dropped()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("bad.json"), "{ pas du json");
        File.WriteAllText(dir.File("mixed.json"), "[\"a1b2c3d4e5\", \"pas-un-id\"]");

        Assert.Empty(new BanList(dir.File("bad.json")).Nodes);
        Assert.Equal(["a1b2c3d4e5"], new BanList(dir.File("mixed.json")).Nodes);
    }

    [Fact]
    public void A_ban_keeps_the_name_and_date_so_it_can_be_undone_later()
    {
        using var dir = new TempDir();
        var file = dir.File("bans.json");
        new BanList(file).Add("a1b2c3d4e5", "Nova\n");

        var entry = Assert.Single(new BanList(file).Entries);
        Assert.Equal("Nova", entry.DisplayName);
        Assert.NotNull(entry.BannedAt);

        new BanList(file).Remove("a1b2c3d4e5");
        Assert.Empty(new BanList(file).Entries);
    }

    [Fact]
    public void An_old_bans_file_still_works()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("old.json"), "[\"a1b2c3d4e5\"]");
        Assert.Equal("Joueur-d4e5", Assert.Single(new BanList(dir.File("old.json")).Entries).DisplayName);
    }

    [Fact]
    public void Ban_refuses_an_invalid_node_id()
    {
        using var dir = new TempDir();
        Assert.Throws<ArgumentException>(() => new BanList(dir.File("bans.json")).Add("xyz"));
    }

    [Fact]
    public void Settings_round_trip_and_default_to_automatic_adapter()
    {
        using var dir = new TempDir();
        var file = dir.File("settings.json");
        Assert.Equal(AppSettings.AutoAdapter, AppSettings.Load(file).AdapterId);

        new AppSettings { GameFolder = @"C:\Jeux\mkw-recomp", ModName = "MonMod" }.Save(file);
        var loaded = AppSettings.Load(file);

        Assert.Equal(@"C:\Jeux\mkw-recomp", loaded.GameFolder);
        Assert.Equal("MonMod", loaded.ModName);
    }
}
