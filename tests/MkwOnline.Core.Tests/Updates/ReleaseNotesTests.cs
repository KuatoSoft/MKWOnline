using MkwOnline.Core.Updates;

namespace MkwOnline.Core.Tests.Updates;

public class ReleaseNotesTests
{
    private const string Notes = "### English\n- New icon.\n\n### Français\n- Nouvelle icône.";

    [Fact]
    public void A_french_player_reads_the_french_part() => Assert.Equal("- Nouvelle icône.", ReleaseNotes.ForLanguage(Notes, "fr"));

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("pt-BR")]
    public void Every_other_language_reads_the_english_part(string lang) => Assert.Equal("- New icon.", ReleaseNotes.ForLanguage(Notes, lang));

    [Fact]
    public void Notes_in_a_single_language_are_shown_as_they_are()
        => Assert.Equal("- Correction.", ReleaseNotes.ForLanguage("- Correction.\n", "en"));

    [Fact]
    public void No_notes_means_nothing_to_show() => Assert.Equal("", ReleaseNotes.ForLanguage(null, "fr"));
}
