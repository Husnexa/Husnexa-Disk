using HusnexaDisk.Core.Changes;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Menu;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Space;

namespace HusnexaDisk.Tests;

public class EmptyFolderTests
{
    private readonly SafetyGuard _guard = new();
    private static string Make(TempFolder t, string path) => Directory.CreateDirectory(Path.Combine(t.Path, path)).FullName;
    private List<string> Find(TempFolder t, TimeSpan age = default, params string[] cloud) =>
        EmptyFolders.Find(_guard, [t.Path], [.. cloud.Select(c => Path.Combine(t.Path, c))], age, default).ConvertAll(i => Path.GetRelativePath(t.Path, i.Path));

    [Fact]
    public void Lists_only_the_topmost_folders_without_any_file()
    {
        using var t = new TempFolder();
        Make(t, @"a\b\c"); Make(t, @"a\d");
        Make(t, @"mixed\empty"); t.File(@"mixed\zero.txt", 0);      // a file of 0 bytes is still a file
        Make(t, @"code\.git\refs\tags"); t.File(@"code\main.c", 5); // git needs its empty folders
        Make(t, @"other\.git\refs");
        Make(t, @"cloud\x"); Make(t, @"$sys\y");
        Assert.Equal(["a", @"mixed\empty"], Find(t, default, "cloud"));
        Assert.Empty(Find(t, TimeSpan.FromDays(2))); // somebody just made them
    }

    [Fact]
    public void Leaves_a_folder_that_holds_a_link()
    {
        using var t = new TempFolder();
        string target = Make(t, "target"), link = Path.Combine(Make(t, "holds"), "link");
        t.File(@"target\file.txt", 3);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        Assert.True(Directory.Exists(link));
        Assert.Empty(Find(t));
        Assert.False(EmptyFolders.IsStillEmpty(Path.Combine(t.Path, "holds")));
        Directory.Delete(link);
    }

    [Fact]
    public async Task A_folder_that_got_a_file_since_the_search_stays()
    {
        using var t = new TempFolder();
        string stays = Make(t, "stays"), goes = Make(t, @"goes\deeper");
        goes = Path.GetDirectoryName(goes)!;
        Assert.Equal(2, Find(t).Count);
        string saved = t.File(@"stays\new.txt", 4);

        var done = await new PermanentDelete(_guard).DeleteAsync([new(stays, 0, true), new(goes, 0, true)], null, default);
        Assert.NotNull(done[0].Problem);
        Assert.Null(done[1].Problem);
        Assert.True(File.Exists(saved));
        Assert.False(Directory.Exists(goes));

        var binned = await new RecycleBin(_guard).MoveAsync([new(stays, 0, true)], null, default);
        Assert.NotNull(binned.Single().Problem);
        Assert.True(File.Exists(saved));
    }
}

public class ScanEntryTests
{
    private const string Program = @"C:\Program Files\Husnexa Disk\HusnexaDisk.exe";

    [Fact]
    public void Switches_its_own_entry_on_and_off_and_nothing_else()
    {
        using var r = new TestRegistry();
        TestRegistry.Put(r.User, @"Software\Classes\Directory\shell\Other", ("", "Other"));
        var entry = new ScanEntry(r.User);
        Assert.False(entry.IsOn(Program));
        entry.Set(true, Program, "Scan it");
        entry.Set(true, Program, "Scan it"); // again, as after a change of language
        Assert.True(entry.IsOn(Program));
        Assert.False(entry.IsOn(@"D:\old copy\HusnexaDisk.exe"));

        var menu = new ShellMenu(r.User, r.Machine);
        var shown = Assert.Single(menu.Read().Entries, e => e.Name == "Scan it");
        Assert.Equal(MenuPlace.Folders | MenuPlace.Drives, shown.Places);
        menu.Set(shown, false);
        Assert.False(entry.IsOn(Program));

        entry.Set(false, Program, "");
        using var shell = r.User.OpenSubKey(@"Software\Classes\Directory\shell");
        Assert.Equal(["Other"], shell!.GetSubKeyNames());
    }

    [Theory] // what Explorer puts in for %1, and what has to come out
    [InlineData(@"C:\")]
    [InlineData(@"C:\Users\A B")]
    public void Understands_what_Explorer_hands_over(string place) => Assert.Equal(place, ScanEntry.Folder(place + @"\."));
}

public class GrowthTests
{
    private const long MB = 1L << 20;
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0);
    private static SnapshotInfo Info(double daysAgo, bool fast = false) => new("f" + daysAgo, @"C:\", Now.AddDays(-daysAgo), fast, 0, 0);

    private static SnapNode Folder(string name, params SnapNode[] parts)
    {
        var f = new SnapNode(name, true, parts.Sum(p => p.Allocated));
        f.Children.AddRange(parts);
        return f;
    }
    private static SnapNode File(string name, long mb) => new(name, false, mb * MB);
    private static Growth? Compare(SnapNode before, SnapNode now) => Growth.From(Info(3), Comparison.Compare(before, now));

    [Fact]
    public void Compares_with_the_newest_scan_of_another_day_made_with_the_same_rights()
    {
        Assert.Equal(2, (Now - Growth.Choose([Info(0), Info(0.1), Info(1, true), Info(2), Info(9)], false, Now)!.Time).TotalDays);
        Assert.Null(Growth.Choose([Info(0), Info(0.5), Info(4, true)], false, Now));
    }

    [Fact]
    public void Names_the_place_that_explains_the_growth()
    {
        var before = Folder(@"C:\", Folder("Users", Folder("Sam", File("old.zip", 300))), Folder("Windows", File("a", 900)));
        var now = Folder(@"C:\", Folder("Users", Folder("Sam", File("old.zip", 300), Folder("Videos", File("1.mp4", 400), File("2.mp4", 420), File("3.mp4", 410)))), Folder("Windows", File("a", 1000)));
        var g = Compare(before, now)!;
        Assert.Equal((1330 * MB, @"C:\Users\Sam\Videos", 1230 * MB), (g.Difference, g.Place, g.PlaceDifference));
    }

    [Fact]
    public void Says_nothing_wrong_when_growth_is_spread_small_or_negative()
    {
        SnapNode Drive(long a, long b, long c) => Folder(@"C:\", File("a", a), File("b", b), File("c", c));
        Assert.Null(Compare(Drive(500, 500, 500), Drive(700, 700, 700))!.Place);
        Assert.Null(Compare(Drive(500, 500, 500), Drive(520, 500, 500)));
        var less = Compare(Drive(900, 500, 500), Drive(100, 600, 500))!;
        Assert.Equal((-700 * MB, null), (less.Difference, less.Place));
    }

    [Fact]
    public void Start_page_knows_how_much_free_space_went_in_a_week()
    {
        const long GB = 1L << 30;
        using var t = new TempFolder();
        var h = new SpaceHistory(Path.Combine(t.Path, "space.json"));
        var today = new DateOnly(2026, 12, 23);
        foreach (var (days, free) in new[] { (20, 90), (8, 60), (3, 45), (0, 40) }) h.Record([new(@"C:\", free * GB, 500 * GB)], today.AddDays(-days));
        Assert.Equal((20 * GB, today.AddDays(-8)), h.Lost(new(@"C:\", 40 * GB, 500 * GB), today));
        Assert.Null(h.Lost(new(@"C:\", 60 * GB, 500 * GB), today)); // nothing lost
        Assert.Null(h.Lost(new(@"D:\", 1 * GB, 100 * GB), today));
    }
}
