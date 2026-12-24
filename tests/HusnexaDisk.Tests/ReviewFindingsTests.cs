using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HusnexaDisk.Core.Cloud;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Update;

namespace HusnexaDisk.Tests;

/// <summary>One test for each fault found in the review of 1.13.0.</summary>
public class ReviewFindingsTests
{
    private static MoveOutcome Gone(string name) => new(@"C:\a\" + name, 7, @"C:\$Recycle.Bin\S-1-5\$R" + name, null);
    private static string[] Files(TempFolder t) => [.. Directory.GetFiles(t.Path).Select(f => Path.GetFileName(f)!).Order()];

    [Fact]
    public void Undo_knows_what_was_moved_before_the_app_ended()
    {
        using var t = new TempFolder();
        string file = Path.Combine(t.Path, "history.json"), left = Path.Combine(t.Path, "left");
        var notes = new UndoLog(file).Begin("Duplicates");
        notes.Add(Gone("1"));
        notes.Add(new(@"C:\a\stayed", 1, null, "In use"));
        notes.Add(Gone("2"));
        // While that run is still going on, another window leaves its notes alone.
        Assert.Empty(new UndoLog(file).Entries);

        // What a power cut leaves behind: the notes without an end, the last line cut off.
        string part = Directory.GetFiles(t.Path, "*.part").Single();
        Assert.NotNull(notes.Finish());
        string[] lines = ["""{"Time":"2026-12-24T10:00:00","What":"Duplicates","Items":[]}""", .. new[] { "1", "2" }.Select(n => $$"""{"Path":"C:\\a\\{{n}}","BinPath":"C:\\$Recycle.Bin\\S-1-5\\$R{{n}}","Bytes":7}"""), """{"Path":"C:\\a\\3","Bi"""];
        File.Delete(file);
        File.WriteAllText(part, string.Join("\n", lines));
        var entry = new UndoLog(file).Entries.Single();
        Assert.Equal(("Duplicates", 14L), (entry.What, entry.Bytes));
        Assert.Equal([@"C:\a\1", @"C:\a\2"], entry.Items.Select(i => i.Path));
        Assert.Equal(["history.json"], Files(t));

        // Taken in twice, for example by two windows at once, it is still one entry.
        File.WriteAllText(part, string.Join("\n", lines));
        Assert.Single(new UndoLog(file).Entries);
    }

    [Fact]
    public void A_run_that_ends_normally_leaves_one_entry_and_no_notes()
    {
        using var t = new TempFolder();
        string file = Path.Combine(t.Path, "history.json");
        var log = new UndoLog(file);
        var notes = log.Begin("Large files");
        for (int i = 0; i < 5_000; i++) notes.Add(Gone(i.ToString()));
        Assert.Equal(5_000, notes.Finish()!.Items.Count);
        Assert.Equal(5_000, new UndoLog(file).Entries.Single().Items.Count);
        Assert.Null(log.Begin("Nothing moved").Finish());
        Assert.Equal(["history.json"], Files(t));
    }

    [Fact]
    public async Task A_move_to_another_drive_is_noted_before_the_original_goes()
    {
        using var t = new TempFolder();
        string a = t.File(@"from\a.bin", 100), to = Path.Combine(t.Path, "to");
        bool original = false, copy = false;
        var outcome = (await new DriveMover(new SafetyGuard()).MoveAsync([new(a, 100)], to, null, default,
            o => (original, copy) = (File.Exists(a), File.Exists(o.NewPath)))).Single();
        Assert.True(outcome.Moved && original && copy && !File.Exists(a));
    }

    [Fact]
    public async Task The_bin_tells_each_item_at_once()
    {
        using var t = new TempFolder();
        string busy = t.File("busy.bin", 10);
        using var hold = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None);
        var told = new List<MoveOutcome>();
        var all = await new RecycleBin(new SafetyGuard()).MoveAsync([new(busy, 10), new(Path.Combine(t.Path, "gone"), 1)], null, default, told.Add);
        Assert.Equal(all, told);
    }

    [Theory, InlineData(@"D:\Cloud\a.txt", true), InlineData(@"d:\cloud", true), InlineData(@"D:\", true), InlineData(@"D:\Cloudy\a.txt", false),
        InlineData(@"D:\Other", false), InlineData(@"G:\My Drive\a.txt", true)]
    public void Knows_what_is_in_a_cloud_folder(string path, bool inside) => Assert.Equal(inside, CloudList.Touches(path, [@"D:\Cloud", @"G:\"]));

    [Fact]
    public void An_app_for_all_users_is_recognised_in_any_folder()
    {
        using var r = new TestRegistry();
        Assert.False(Updater.IsForEverybody(@"D:\Apps\Husnexa Disk", r.Machine));
        using (var k = r.Machine.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7D2C1E5B-3A64-4F0E-9B57-6C1D8F20A9E3}_is1")) k.SetValue("InstallLocation", @"D:\Apps\Husnexa Disk\");
        Assert.True(Updater.IsForEverybody(@"d:\apps\Husnexa Disk", r.Machine));
        Assert.False(Updater.IsForEverybody(@"D:\Other", r.Machine));
    }

    [Fact]
    public void Every_file_names_the_same_version()
    {
        static string Me([CallerFilePath] string me = "") => me;
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Me())!, @"..\.."));
        string Find(string file, string pattern) => Regex.Match(File.ReadAllText(Path.Combine(root, file)), pattern).Groups[1].Value;
        string version = Find("CHANGELOG.md", @"(?m)^## (\d+\.\d+\.\d+)");
        Assert.NotEmpty(version);
        Assert.Equal(version, Find(@"src\HusnexaDisk\HusnexaDisk.csproj", "<Version>(.+?)<"));
        Assert.Equal(version, Find(@"src\HusnexaDisk.Core\HusnexaDisk.Core.csproj", "<Version>(.+?)<"));
        Assert.Equal(version + ".0", Find(@"src\HusnexaDisk\app.manifest", "assemblyIdentity version=\"(.+?)\""));
        Assert.Equal(version, Find(@"installer\HusnexaDisk.iss", "#define AppVersion \"(.+?)\""));
        Assert.Equal(version, Find("README.md", @"Setup-(\d+\.\d+\.\d+)\.exe"));
    }
}
