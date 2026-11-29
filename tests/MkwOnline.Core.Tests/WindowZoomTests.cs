using MkwOnline.Core;
using static MkwOnline.Core.WindowZoom;

namespace MkwOnline.Core.Tests;

public class WindowZoomTests
{
    [Fact]
    public void Dragging_the_bottom_right_corner_keeps_16_10_and_the_top_left_in_place()
    {
        var r = KeepRatio(Edge.BottomRight, 100, 50, 100 + 1600, 50 + 700, minWidth: 600);
        Assert.Equal((100, 50, 1700, 1050), r);
    }

    [Fact]
    public void Dragging_the_top_edge_sets_the_height_and_keeps_the_bottom_in_place()
    {
        var r = KeepRatio(Edge.Top, 0, 200, 1120, 1000, minWidth: 600);
        Assert.Equal(800, r.Bottom - r.Top);
        Assert.Equal(1280, r.Right - r.Left);
        Assert.Equal(1000, r.Bottom);
        Assert.Equal(0, r.Left);
    }

    [Fact]
    public void Dragging_the_left_edge_keeps_the_right_side_in_place()
    {
        var r = KeepRatio(Edge.Left, 300, 0, 1420, 700, minWidth: 600);
        Assert.Equal(1420, r.Right);
        Assert.Equal(700, r.Bottom - r.Top);
    }

    [Fact]
    public void The_window_never_gets_smaller_than_the_minimum_and_keeps_the_ratio()
    {
        var r = KeepRatio(Edge.BottomRight, 0, 0, 200, 100, minWidth: 672);
        Assert.Equal(672, r.Right - r.Left);
        Assert.Equal(420, r.Bottom - r.Top);
    }

    [Theory]
    [InlineData(1920, 1032, 1.0)]    // écran 1080p : taille normale
    [InlineData(1366, 728, 0.774)]   // petit portable : réduit pour tenir
    [InlineData(3840, 2100, 1.0)]    // très grand écran : jamais agrandi tout seul
    public void Start_size_is_normal_and_only_shrinks_on_small_screens(double w, double h, double expected) => Assert.Equal(expected, StartScale(w, h), 2);

    [Theory]
    [InlineData(1500.0, 1500)]   // la taille de la dernière fois tient : on la garde
    [InlineData(2500.0, 1280)]   // plus large que l'écran (autre écran) : taille de départ
    [InlineData(300.0, 1280)]    // trop petite : taille de départ
    [InlineData(null, 1280)]     // jamais enregistrée
    public void Last_size_is_reused_when_it_still_fits(double? saved, double expected)
        => Assert.Equal(expected, StartWidth(saved, minWidth: 672, workWidth: 1920, workHeight: 1032), 0);

    [Theory]
    [InlineData(true, 1400, double.NegativeInfinity, 1400d)]       // taille normale : sa vraie largeur
    [InlineData(false, 0, 1500, 1500d)]                             // réduite ou agrandie : sa largeur « normale »
    [InlineData(false, 0, double.NegativeInfinity, null)]           // fenêtre déjà fermée : Windows renvoie l'infini
    [InlineData(false, 0, double.NaN, null)]
    public void Width_to_remember_is_never_infinite(bool normal, double actual, double restore, double? expected)
        => Assert.Equal(expected, WidthToRemember(normal, actual, restore));

    [Fact]
    public void An_infinite_width_can_never_break_saving_the_settings()
    {
        // Le bug « positive and negative infinity cannot be written as valid JSON » : la largeur infinie est refusée.
        var settings = new MkwOnline.Core.Storage.AppSettings { WindowWidth = double.NegativeInfinity };
        Assert.Null(settings.WindowWidth);
        using var dir = new MkwOnline.Core.Tests.Support.TempDir();
        settings.Save(dir.File("settings.json"));
        Assert.True(File.Exists(dir.File("settings.json")));
    }
}