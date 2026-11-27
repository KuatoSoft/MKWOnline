using System.Globalization;

namespace MkwOnline.Core.Tests;

public class UiLangTests
{
    [Theory]
    [InlineData("fr-FR", "fr")]
    [InlineData("fr-CA", "fr")]
    [InlineData("de-AT", "de")]
    [InlineData("it-IT", "it")]
    [InlineData("es-MX", "es")]
    [InlineData("pt-PT", "pt-BR")] // tout portugais : la version Brésil
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("ja-JP", "en")]     // pas dans la liste : anglais
    public void Windows_language_picks_the_closest_app_language(string culture, string expected)
        => Assert.Equal(expected, UiLang.FromCulture(new CultureInfo(culture)));

    [Fact]
    public void Saved_language_wins_over_windows_and_unknown_is_ignored()
    {
        Assert.Equal("it", UiLang.Resolve("it", new CultureInfo("de-DE")));
        Assert.Equal("de", UiLang.Resolve(null, new CultureInfo("de-DE")));
        Assert.Equal("de", UiLang.Resolve("xx", new CultureInfo("de-DE")));
    }

    [Fact]
    public void Every_language_has_a_native_name()
    {
        Assert.Equal(6, UiLang.All.Count);
        Assert.Equal(6, UiLang.All.Select(UiLang.NativeName).Distinct().Count());
        Assert.Equal("Português (Brasil)", UiLang.NativeName("pt-BR"));
    }

    /// <summary>Chaque ligne de textes.tsv a une case par langue (sinon une langue montrerait du français par erreur).</summary>
    [Fact]
    public void Translation_table_is_complete()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "MKWOnline.slnx"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var lines = File.ReadAllLines(Path.Combine(dir!, "src", "MkwOnline.App", "Theme", "Strings", "textes.tsv")).Where(l => l.Trim().Length > 0).ToList();
        var header = lines[0].Split('\t');
        Assert.Equal(["fr", "en", "de", "it", "es", "pt-BR"], header.Skip(1));
        var keys = new HashSet<string>();
        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split('\t');
            Assert.True(cells.Length == header.Length, $"Ligne incomplète : {cells[0]}");
            Assert.All(cells, c => Assert.False(string.IsNullOrWhiteSpace(c), $"Case vide : {cells[0]}"));
            Assert.True(keys.Add(cells[0]), $"Clé en double : {cells[0]}");
            // Les valeurs {0}, {1}… doivent être les mêmes dans toutes les langues.
            var holes = System.Text.RegularExpressions.Regex.Matches(cells[1], @"\{\d\}").Select(m => m.Value).Order().ToList();
            foreach (var cell in cells.Skip(2))
                Assert.Equal(holes, System.Text.RegularExpressions.Regex.Matches(cell, @"\{\d\}").Select(m => m.Value).Order().ToList());
        }
    }
}
