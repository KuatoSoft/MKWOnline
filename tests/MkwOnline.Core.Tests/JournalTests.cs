using MkwOnline.Core;
using MkwOnline.Core.Tests.Support;

namespace MkwOnline.Core.Tests;

[Collection("Journal")] // le chemin du journal est partagé : pas de tests en parallèle ici
public class JournalTests
{
    [Fact]
    public void Lines_are_dated_and_kept_on_one_line()
    {
        using var dir = new TempDir();
        var previous = Journal.FilePath;
        try
        {
            Journal.FilePath = dir.File("journal.txt");
            Journal.Write("Lien Rejoindre reçu\npour 8056c2e21c000002", new DateTime(2026, 11, 24, 21, 5, 0));
            Assert.Equal("2026-11-24 21:05:00  Lien Rejoindre reçu | pour 8056c2e21c000002" + Environment.NewLine, File.ReadAllText(Journal.FilePath));
        }
        finally { Journal.FilePath = previous; }
    }

    [Fact]
    public void A_full_journal_is_set_aside_instead_of_growing_forever()
    {
        using var dir = new TempDir();
        var previous = Journal.FilePath;
        try
        {
            Journal.FilePath = dir.File("journal.txt");
            File.WriteAllText(Journal.FilePath, new string('x', (int)Journal.MaxBytes + 10));
            Journal.Write("nouvelle ligne");
            Assert.True(File.Exists(dir.File("journal.old.txt")));
            Assert.Contains("nouvelle ligne", File.ReadAllText(Journal.FilePath));
            Assert.True(new FileInfo(Journal.FilePath).Length < 200);
        }
        finally { Journal.FilePath = previous; }
    }
}
