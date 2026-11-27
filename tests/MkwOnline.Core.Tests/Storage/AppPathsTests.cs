using MkwOnline.Core.Storage;
using MkwOnline.Core.Tests.Support;

namespace MkwOnline.Core.Tests.Storage;

public class AppPathsTests
{
    [Fact]
    public void Journal_lives_in_its_own_logs_folder_next_to_the_exe()
    {
        Assert.Equal(Path.Combine(AppPaths.AppDir, "logs"), AppPaths.LogsDir);
        Assert.NotEqual(AppPaths.DataDir, AppPaths.LogsDir);
    }

    [Fact]
    public void Old_journal_in_data_is_moved_to_logs_once()
    {
        using var dir = new TempDir();
        var data = dir.File("data");
        var logs = dir.File("logs");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "journal.txt"), "ancien");
        File.WriteAllText(Path.Combine(data, "journal.old.txt"), "très ancien");
        File.WriteAllText(Path.Combine(data, "settings.json"), "{}");

        AppPaths.MoveOldJournal(data, logs);

        Assert.Equal("ancien", File.ReadAllText(Path.Combine(logs, "journal.txt")));
        Assert.Equal("très ancien", File.ReadAllText(Path.Combine(logs, "journal.old.txt")));
        Assert.False(File.Exists(Path.Combine(data, "journal.txt")));
        Assert.True(File.Exists(Path.Combine(data, "settings.json"))); // les réglages restent dans data
    }

    [Fact]
    public void A_journal_already_in_logs_is_never_overwritten()
    {
        using var dir = new TempDir();
        var data = dir.File("data");
        var logs = dir.File("logs");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(data, "journal.txt"), "ancien");
        File.WriteAllText(Path.Combine(logs, "journal.txt"), "nouveau");

        AppPaths.MoveOldJournal(data, logs);

        Assert.Equal("nouveau", File.ReadAllText(Path.Combine(logs, "journal.txt")));
        Assert.True(File.Exists(Path.Combine(data, "journal.txt")));
    }

    [Fact]
    public void Nothing_to_move_is_fine()
    {
        using var dir = new TempDir();
        AppPaths.MoveOldJournal(dir.File("data"), dir.File("logs"));
        Assert.False(Directory.Exists(dir.File("logs")));
    }
}
