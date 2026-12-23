using HusnexaDisk.Core.Safety;

namespace HusnexaDisk.Tests;

/// <summary>Both "drives" are folders the tests make themselves; <see cref="DriveMover.Problem"/> is what asks for a real second drive.</summary>
public class MoveTests
{
    private readonly SafetyGuard _guard = new();
    private DriveMover Mover(Action? beforeDelete = null) => new(_guard) { BeforeDelete = beforeDelete };

    [Fact]
    public async Task Moves_a_folder_and_brings_it_back()
    {
        using var t = new TempFolder();
        string a = t.File(@"from\album\a.bin", 3_000_000, 4), empty = t.File(@"from\album\sub\empty.txt", 0), locked = t.File(@"from\album\sub\fixed.txt", 700, 9);
        string folder = Path.Combine(t.Path, "from", "album"), target = Path.Combine(t.Path, "to"), log = Path.Combine(t.Path, "history.json");
        var date = new DateTime(2020, 5, 6, 7, 8, 9);
        File.SetLastWriteTime(a, date);
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        Directory.CreateDirectory(target);

        var moved = await Mover().MoveAsync([new(folder, 3_000_700)], target, null, default);
        Assert.Null(moved.Single().Problem);
        string now = Path.Combine(target, "album");
        Assert.Equal(now, moved.Single().NewPath);
        Assert.False(Directory.Exists(folder));
        Assert.Equal(date, File.GetLastWriteTime(Path.Combine(now, "a.bin")));
        Assert.True(File.Exists(Path.Combine(now, "sub", "empty.txt")));

        new UndoLog(log).Add("Test", moved);
        var reopened = new UndoLog(log);
        var entry = Assert.Single(reopened.Entries);
        Assert.True(entry.CanUndo && entry.ToOtherDrive);
        Assert.Empty(reopened.Undo(entry, new RecycleBin(_guard), Mover()));
        Assert.All(File.ReadAllBytes(a), b => Assert.Equal(4, b));
        Assert.True(File.Exists(empty) && File.GetAttributes(locked).HasFlag(FileAttributes.ReadOnly));
        Assert.False(Directory.Exists(now) || entry.CanUndo);
        File.SetAttributes(locked, FileAttributes.Normal);
    }

    [Fact]
    public async Task Never_writes_over_a_file_with_the_same_name()
    {
        using var t = new TempFolder();
        string file = t.File(@"from\x.txt", 10, 1), there = t.File(@"to\x.txt", 20, 2);
        var moved = (await Mover().MoveAsync([new(file, 10)], Path.Combine(t.Path, "to"), null, default)).Single();
        Assert.Equal("x (2).txt", Path.GetFileName(moved.NewPath));
        Assert.Equal(20, new FileInfo(there).Length);
        t.File(@"from\x.txt", 30, 3);
        Assert.NotNull(Mover().MoveBack(moved.NewPath!, file, null, default));
        Assert.Equal(30, new FileInfo(file).Length);
        Assert.Equal(10, new FileInfo(moved.NewPath!).Length);
    }

    [Theory, InlineData("write"), InlineData("add"), InlineData("remove")]
    public async Task A_change_in_the_middle_keeps_the_original(string change)
    {
        using var t = new TempFolder();
        string a = t.File(@"from\f\a.bin", 100, 1), b = t.File(@"from\f\b.bin", 100, 1);
        void Change()
        {
            if (change == "write") t.File(@"from\f\a.bin", 101, 5);
            else if (change == "add") t.File(@"from\f\new.bin", 5);
            else File.Delete(b);
        }
        var moved = (await Mover(Change).MoveAsync([new(Path.Combine(t.Path, "from", "f"), 200)], Path.Combine(t.Path, "to"), null, default)).Single();
        Assert.NotNull(moved.Problem);
        Assert.True(File.Exists(a));
        Assert.Equal(change != "remove", File.Exists(b));
        Assert.False(Directory.Exists(Path.Combine(t.Path, "to"))); // the copy and the folders made for it are gone
    }

    [Fact]
    public async Task Stopping_and_files_in_use_keep_the_original()
    {
        using var t = new TempFolder();
        string a = t.File(@"from\a.bin", 5_000_000, 1), b = t.File(@"from\b.bin", 10, 1), to = Path.Combine(t.Path, "to");
        using var stop = new CancellationTokenSource();
        var moved = await new DriveMover(_guard) { BeforeDelete = stop.Cancel }.MoveAsync([new(a, 5_000_000), new(b, 10)], to, null, stop.Token);
        Assert.All(moved, m => Assert.NotNull(m.Problem));
        Assert.True(File.Exists(a) && File.Exists(b) && !Directory.Exists(to));

        using (File.Open(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.NotNull((await Mover().MoveAsync([new(a, 5_000_000)], to, null, default)).Single().Problem);
        Assert.True(File.Exists(a) && !Directory.Exists(to));

        // Readable but not deletable: known before the original is touched, so no second copy is left behind.
        using (File.Open(b, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.NotNull((await Mover().MoveAsync([new(b, 10)], to, null, default)).Single().Problem);
        Assert.True(File.Exists(b) && !Directory.Exists(to));
    }

    [Fact]
    public async Task Links_app_data_and_protected_places_stay()
    {
        using var t = new TempFolder();
        string outside = t.File(@"outside\keep.txt", 10), folder = Path.Combine(t.Path, "from"), link = Path.Combine(folder, "link");
        t.File(@"from\a.txt", 10);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
            $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(outside)}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SomeApp"), windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var moved = await Mover().MoveAsync([new(folder, 10), new(app, 10), new(Path.Combine(windows, "notepad.exe"), 10)], Path.Combine(t.Path, "to"), null, default);
        Assert.All(moved, m => Assert.NotNull(m.Problem));
        Assert.True(File.Exists(outside) && File.Exists(Path.Combine(folder, "a.txt")) && File.Exists(Path.Combine(windows, "notepad.exe")));
        Directory.Delete(link);
    }

    [Fact]
    public void The_same_drive_is_not_offered()
    {
        using var t = new TempFolder();
        Assert.NotNull(Mover().Problem(t.Path, [new(t.File("a.txt", 10), 10)]));
        Assert.NotNull(Mover().Problem(@"\\server\share", [new(@"C:\a.txt", 10)]));
    }
}
