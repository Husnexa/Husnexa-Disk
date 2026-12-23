using HusnexaDisk.Core.Safety;

namespace HusnexaDisk.Tests;

public class SafetyTests
{
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly SafetyGuard _guard = new();

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\WINDOWS\System32\kernel32.dll")]
    [InlineData(@"C:\Windows\Temp\x.tmp")]
    [InlineData(@"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Program Files (x86)\App")]
    [InlineData(@"D:\Program Files\Game\game.exe")]
    [InlineData(@"C:\ProgramData\x")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\pagefile.sys")]
    [InlineData(@"C:\$MFT")]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21\$R1.txt")]
    [InlineData(@"C:\Stuff\..\Windows\notepad.exe")]
    [InlineData(@"C:\Stuff\name.")]
    [InlineData(@"C:\Stuff\a.txt:stream")]
    [InlineData(@"\\server\share\file")]
    [InlineData(@"\\?\C:\Windows")]
    [InlineData(@"relative.txt")]
    [InlineData("")]
    public void Blocks(string path) => Assert.True(_guard.CheckName(path).IsBlocked, path);

    [Theory]
    [InlineData("")]
    [InlineData("Documents")]
    [InlineData("Downloads")]
    [InlineData("AppData")]
    [InlineData(@"AppData\Local")]
    [InlineData(@"AppData\Local\Temp")]
    [InlineData(@"AppData\Local\Programs\Tool\tool.exe")]
    [InlineData(@"AppData\Local\Microsoft\Windows\Explorer\x.db")]
    [InlineData("NTUSER.DAT")]
    public void Blocks_in_the_profile(string path) => Assert.True(_guard.CheckName(Path.Combine(Profile, path)).IsBlocked, path);

    [Fact]
    public void Allows_own_files_and_warns_about_app_data()
    {
        Assert.Equal(Verdict.Allowed, _guard.CheckName(Path.Combine(Profile, @"Downloads\film.mp4")).Verdict);
        Assert.Equal(Verdict.Allowed, _guard.CheckName(Path.Combine(Profile, @"AppData\Local\Temp\x")).Verdict);
        Assert.Equal(Verdict.Allowed, _guard.CheckName(@"C:\WindowsProjects\a.txt").Verdict);
        Assert.Equal(Verdict.Careful, _guard.CheckName(Path.Combine(Profile, @"AppData\Roaming\Editor\cache")).Verdict);
        Assert.False(_guard.CheckName(Path.Combine(Profile, @"AppData\Local\Microsoft\Windows\WER\ReportArchive\r1")).IsBlocked);
    }

    [Fact]
    public void Sees_through_a_junction_into_windows()
    {
        using var t = new TempFolder();
        string link = Path.Combine(t.Path, "innocent");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
            $"/c mklink /J \"{link}\" C:\\Windows") { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        try
        {
            Assert.True(_guard.Check(link).IsBlocked);
            Assert.True(_guard.Check(Path.Combine(link, "notepad.exe")).IsBlocked);
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public async Task Moves_to_the_bin_and_back()
    {
        using var t = new TempFolder();
        string file = t.File("letter.txt", 5_000, 42), inFolder = t.File(@"folder\inner\x.bin", 9_000, 7);
        string folder = Path.Combine(t.Path, "folder"), log = Path.Combine(t.Path, "history.json");
        var bin = new RecycleBin(_guard);

        var moved = await bin.MoveAsync([new(file, 5_000), new(folder, 9_000)], null, default);
        Assert.All(moved, m => Assert.Null(m.Problem));
        Assert.All(moved, m => Assert.True(RecycleBin.IsBinPath(m.BinPath!), m.BinPath));
        Assert.False(File.Exists(file) || Directory.Exists(folder));

        new UndoLog(log).Add("Test", moved);
        var reopened = new UndoLog(log);
        var entry = Assert.Single(reopened.Entries);
        Assert.True(entry.CanUndo);
        Assert.Empty(reopened.Undo(entry, bin, new DriveMover(_guard)));
        Assert.Equal(42, File.ReadAllBytes(file)[4_999]);
        Assert.Equal(9_000, new FileInfo(inFolder).Length);
        Assert.False(entry.CanUndo);
        Assert.All(moved, m => Assert.False(File.Exists(m.BinPath!.Replace("$R", "$I"))));
    }

    [Theory]
    [InlineData(0, 0, -1)]      // bin switched off
    [InlineData(100, 30, 70)]
    [InlineData(100, 130, 0)]   // over-full: nothing more goes in
    [InlineData(100, null, 0)]  // unknown counts as full
    public void The_bin_is_never_filled_past_its_limit(long capacity, int? used, long expected) =>
        Assert.Equal(expected, RecycleBin.FreeRoom(capacity, used));

    [Fact]
    public async Task Undo_never_writes_over_a_new_file()
    {
        using var t = new TempFolder();
        string file = t.File("a.txt", 10, 1);
        var bin = new RecycleBin(_guard);
        var moved = (await bin.MoveAsync([new(file, 10)], null, default)).Single();
        t.File("a.txt", 20, 2);
        Assert.NotNull(bin.Restore(moved.BinPath!, file));
        Assert.Equal(20, new FileInfo(file).Length);
        File.Delete(file);
        Assert.Null(bin.Restore(moved.BinPath!, file));
    }

    [Fact]
    public async Task A_file_in_use_or_protected_stays_and_says_why()
    {
        using var t = new TempFolder();
        string busy = t.File("busy.bin", 100);
        using var hold = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None);
        var results = await new RecycleBin(_guard).MoveAsync(
            [new(busy, 100), new(@"C:\Windows\notepad.exe", 1), new(Path.Combine(t.Path, "gone"), 1)], null, default);
        Assert.Equal("In use by another program", results[0].Problem);
        Assert.StartsWith("Protected", results[1].Problem);
        Assert.NotNull(results[2].Problem);
        Assert.True(File.Exists(busy) && File.Exists(@"C:\Windows\notepad.exe"));
    }

    [Theory]
    [InlineData(@"C:\Windows\notepad.exe")]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21-1\..\..\Windows\$Rx")]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21-1\desktop.ini")]
    public void Restore_only_takes_things_out_of_the_bin(string path)
    {
        Assert.False(RecycleBin.IsBinPath(path));
        Assert.NotNull(new RecycleBin(_guard).Restore(path, Path.Combine(Profile, @"Downloads\x")));
    }

    [Fact]
    public async Task Deletes_for_good_without_following_links()
    {
        using var t = new TempFolder();
        string kept = t.File(@"kept\photo.jpg", 50), file = t.File("one.txt", 10), locked = t.File(@"folder\deep\readonly.txt", 10);
        File.SetAttributes(locked, FileAttributes.ReadOnly | FileAttributes.Hidden);
        string folder = Path.Combine(t.Path, "folder"), link = Path.Combine(folder, "link");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(kept)}\"") { CreateNoWindow = true })!.WaitForExit();
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);

        var results = await new PermanentDelete(_guard).DeleteAsync([new(file, 10), new(folder, 10)], null, default);
        Assert.All(results, r => Assert.Null(r.Problem));
        Assert.False(File.Exists(file) || Directory.Exists(folder));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public async Task Deleting_for_good_leaves_busy_things_and_stops()
    {
        using var t = new TempFolder();
        t.File(@"folder\free.bin", 10);
        string busy = t.File(@"folder\busy.bin", 10), later = t.File("later.txt", 10);
        using (new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var results = await new PermanentDelete(_guard).DeleteAsync([new(Path.Combine(t.Path, "folder"), 20), new(Path.Combine(t.Path, "gone"), 1)], null, default);
            Assert.Equal("Only a part was deleted: In use by another program", results[0].Problem);
            Assert.NotNull(results[1].Problem);
            Assert.True(File.Exists(busy));
        }
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.NotNull((await new PermanentDelete(_guard).DeleteAsync([new(later, 10)], null, stop.Token)).Single().Problem);
        Assert.True(File.Exists(later));
    }

    [Fact]
    public async Task Deleting_for_good_refuses_protected_places()
    {
        // A made-up name: even a broken check could not remove anything real.
        var result = (await new PermanentDelete(_guard).DeleteAsync([new(@"C:\Windows\husnexa-disk-test-" + Guid.NewGuid().ToString("N"), 1)], null, default)).Single();
        Assert.StartsWith("Protected", result.Problem);
    }
}
