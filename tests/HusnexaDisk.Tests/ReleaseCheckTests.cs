using HusnexaDisk.Core;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Safety;

namespace HusnexaDisk.Tests;

/// <summary>One test for each fault found in the check before the first release.</summary>
public class ReleaseCheckTests
{
    private static MoveOutcome Gone(string name) => new(@"C:\a\" + name, 1, @"C:\$Recycle.Bin\S-1-5\$R" + name, null);

    [Fact]
    public void Two_windows_keep_each_others_undo_entries()
    {
        using var t = new TempFolder();
        string file = Path.Combine(t.Path, "history.json");
        UndoLog first = new(file), second = new(file);
        first.Add("one", [Gone("1")]);
        second.Add("two", [Gone("2")]);
        first.Add("three", [Gone("3")]);
        second.Refresh();
        string[] all = ["three", "two", "one"];
        Assert.Equal(all, new UndoLog(file).Entries.Select(e => e.What));
        Assert.Equal(all, second.Entries.Select(e => e.What));
        Assert.Equal(["history.json"], Directory.GetFiles(t.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void Many_windows_at_the_same_moment_lose_nothing()
    {
        using var t = new TempFolder();
        for (int round = 0; round < 15; round++)
        {
            string file = Path.Combine(t.Path, round + ".json");
            // A window that opens while another one writes must not take the list for a damaged one.
            Parallel.For(0, 6, w => { for (int i = 0; i < 5; i++) { var log = new UndoLog(file); log.Add($"{w}-{i}", [Gone($"{w}-{i}")]); Assert.Null(log.Unsaved); } });
            Assert.False(File.Exists(file + ".damaged"));
            Assert.Equal(30, new UndoLog(file).Entries.Count);
        }
    }

    /// <summary>On a thread of its own: on a busy PC with few cores, a pool thread may come much too late.</summary>
    private static void After(int milliseconds, Action action) => new Thread(() => { Thread.Sleep(milliseconds); action(); }) { IsBackground = true }.Start();

    [Fact]
    public void A_window_that_opens_while_another_one_writes_keeps_the_list()
    {
        using var t = new TempFolder();
        string file = Path.Combine(t.Path, "history.json");
        new UndoLog(file).Add("x", [Gone("1")]);
        var writing = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Delete);
        After(300, () => { held.Dispose(); writing.Dispose(); });
        Assert.Single(new UndoLog(file).Entries);
        Assert.False(File.Exists(file + ".damaged"));
    }

    [Fact]
    public void A_short_hold_by_another_program_does_not_stop_the_saving()
    {
        using var t = new TempFolder();
        string file = Path.Combine(t.Path, "history.json");
        var log = new UndoLog(file);
        log.Add("x", [Gone("1")]);
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        After(150, held.Dispose);
        log.Add("y", [Gone("2")]);
        Assert.Null(log.Unsaved);
        Assert.Equal(2, new UndoLog(file).Entries.Count);
    }

    [Fact]
    public void A_list_that_cannot_be_saved_is_reported_and_still_works()
    {
        using var t = new TempFolder();
        string file = t.File("history.json", 0);
        File.WriteAllText(file, "[]");
        var log = new UndoLog(file);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.NotNull(log.Add("x", [Gone("1")]));
        Assert.NotNull(log.Unsaved);
        Assert.Single(log.Entries);
        log.Add("y", [Gone("2")]);
        Assert.Null(log.Unsaved);
        Assert.Equal(2, new UndoLog(file).Entries.Count);
    }

    [Fact]
    public async Task A_folder_with_an_open_file_is_moved_whole_or_not_at_all()
    {
        using var t = new TempFolder();
        string a = t.File(@"from\album\a.bin", 1000, 1), z = t.File(@"from\album\z.bin", 1000, 2), to = Path.Combine(t.Path, "to");
        Directory.CreateDirectory(to);
        var mover = new DriveMover(new SafetyGuard());
        using (new FileStream(z, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var o = (await mover.MoveAsync([new(Path.GetDirectoryName(a)!, 2000)], to, null, default)).Single();
            Assert.False(o.Moved || o.Partial);
            Assert.True(File.Exists(a) && File.Exists(z));
            Assert.Empty(Directory.EnumerateFileSystemEntries(to));
        }
        Assert.True((await mover.MoveAsync([new(Path.GetDirectoryName(a)!, 2000)], to, null, default)).Single().Moved);
    }

    [Fact]
    public async Task A_folder_deleted_in_part_says_so()
    {
        using var t = new TempFolder();
        string a = t.File(@"f\a.bin", 10), z = t.File(@"f\z.bin", 10);
        using (new FileStream(z, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var o = (await new PermanentDelete(new SafetyGuard()).DeleteAsync([new(Path.GetDirectoryName(a)!, 20)], null, default)).Single();
            Assert.True(o is { Moved: false, Partial: true } && !File.Exists(a) && File.Exists(z));
        }
    }

    [Fact]
    public void A_cache_with_an_unreadable_part_or_a_damaged_date_is_no_error()
    {
        var inside = new DiskNode { Name = "locked", Flags = NodeFlags.Folder | NodeFlags.Unreadable };
        var cache = new DiskNode { Name = @"C:\cache", Flags = NodeFlags.Folder, Children = [inside], Modified = new DateTime(2026, 1, 2).ToFileTime() };
        Assert.Equal(new DateTime(2026, 1, 2), JunkFinder.Newest(cache));
        Assert.Equal(DateTime.MinValue, JunkFinder.Newest(new DiskNode { Name = "x", Modified = long.MaxValue - 1 }));
        Assert.Equal(DateTime.MinValue, JunkFinder.Newest(new DiskNode { Name = "x", Modified = -5, Created = -5 }));
    }

    [Fact]
    public void The_portable_exe_protects_itself_and_not_the_folder_it_lies_in()
    {
        using var t = new TempFolder();
        string exe = t.File("HusnexaDisk-Portable.exe", 1);
        Assert.DoesNotContain(t.Path, SafetyGuard.OwnPlaces(t.Path, exe));
        Assert.Contains(exe, SafetyGuard.OwnPlaces(t.Path, exe));
        t.File("unins000.exe", 1);
        Assert.Contains(t.Path, SafetyGuard.OwnPlaces(t.Path, exe));
    }

    [Theory]
    [InlineData("Default", true), InlineData(@"Default\x.txt", true), InlineData("Zoe", true), InlineData(@"Zoe\Documents", true)]
    [InlineData(@"Zoe\AppData\Roaming\App", true), InlineData(@"Zoe\NTUSER.DAT", true), InlineData(@"Zoe\Documents\old.zip", false), InlineData(@"Zoe\Videos\a\b.mp4", false)]
    public void Other_accounts_are_protected_like_the_own_one(string path, bool blocked)
    {
        string users = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))!;
        Assert.Equal(blocked, new SafetyGuard().CheckName(Path.Combine(users, path)).IsBlocked);
    }
}
