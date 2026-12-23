using HusnexaDisk.Core;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;
using HusnexaDisk.Core.Space;

namespace HusnexaDisk.Tests;

public class SimilarAndSpaceTests
{
    private readonly SafetyGuard _guard = new();

    private static Picture Scene(int seed, int width, int height, int noise = 0, int brighter = 0)
    {
        var dice = new Random(seed);
        double a = 2 + dice.NextDouble() * 6, b = 2 + dice.NextDouble() * 6, c = dice.NextDouble() * 6, d = dice.NextDouble() * 6;
        var grain = new Random(seed * 31 + noise);
        var gray = new byte[Picture.Side * Picture.Side];
        for (int i = 0; i < gray.Length; i++)
            gray[i] = (byte)Math.Clamp(128 + 60 * Math.Sin(i % Picture.Side / a + c) + 50 * Math.Cos(i / Picture.Side / b + d) + (noise == 0 ? 0 : grain.Next(-noise, noise + 1)) + brighter, 0, 255);
        return new(width, height, gray);
    }

    [Fact]
    public void Finds_smaller_copies_but_not_other_pictures()
    {
        using var t = new TempFolder();
        var pictures = new Dictionary<string, Picture?>
        {
            [t.File("small.jpg", 40_000)] = Scene(1, 1200, 900, 3), [t.File("original.jpg", 90_000)] = Scene(1, 4000, 3000), [t.File("brighter.png", 50_000)] = Scene(1, 2000, 1500, 2, 4),
            [t.File("cut.jpg", 50_000)] = Scene(1, 1000, 1000), [t.File("damaged.jpg", 50_000)] = null,
            [t.File("white1.png", 50_000)] = new(100, 100, new byte[1024]), [t.File("white2.png", 50_000)] = new(100, 100, new byte[1024]),
        };
        for (int seed = 2; seed < 60; seed++) pictures[t.File($"other{seed}.jpg", 40_000)] = Scene(seed, 4000, 3000);
        t.File("icon.png", 500); t.File("text.txt", 50_000);

        var progress = new SimilarProgress();
        var root = FolderWalker.Scan(t.Path, new ScanProgress(), default);
        var groups = new SimilarFinder(_guard, p => pictures[p]).Find(root, progress, [], default);
        var g = Assert.Single(groups, g => g.Copies.Any(c => c.Name == "original.jpg"));
        Assert.Equal(["original.jpg", "brighter.png", "small.jpg"], g.Copies.Select(c => c.Name));
        Assert.Equal(90_000, g.Wasted);
        Assert.DoesNotContain(groups, g => g.Copies.Any(c => c.Name.StartsWith("white") || c.Name == "cut.jpg"));
        Assert.Equal((65, 65, 1), (progress.All, progress.Done, progress.Failed));
    }

    [Fact]
    public void Only_unchanged_pictures_go_and_one_stays()
    {
        using var t = new TempFolder();
        foreach (string n in new[] { "a", "b", "c" }) t.File(n + ".jpg", 30_000);
        var files = FolderWalker.Scan(t.Path, new ScanProgress(), default).Files().OrderBy(f => f.Name).ToArray();
        DuplicateGroup[] group = [new(30_000, files)];
        Assert.Equal(["b.jpg", "c.jpg"], SimilarFinder.SafeToRemove(group, f => f != files[0]).Select(f => f.Name));
        Assert.Empty(SimilarFinder.SafeToRemove(group, _ => true));
        t.File("b.jpg", 30_001);
        Assert.Equal(["c.jpg"], SimilarFinder.SafeToRemove(group, f => f != files[0]).Select(f => f.Name));
        File.Delete(files[0].FullPath);
        Assert.Empty(SimilarFinder.SafeToRemove(group, f => f != files[0]));
    }

    private static readonly DateOnly Today = new(2026, 12, 23);
    private static List<SpacePoint> Points(int days, Func<int, double> gigabytes) =>
        [.. Enumerable.Range(0, days).Select(i => new SpacePoint(Today.AddDays(i - days + 1), (long)(gigabytes(i) * (1L << 30))))];

    [Fact]
    public void Says_when_a_drive_will_be_full()
    {
        const long GB = 1L << 30;
        Assert.Equal(20, SpaceHistory.DaysLeft(Points(20, i => 80 - 2 * i), 40 * GB, Today)); // 2 GB a day
        Assert.Equal(20, SpaceHistory.DaysLeft(Points(20, i => (i < 10 ? 30 : 90) - 2 * i), 40 * GB, Today)); // a clean-up in between
        Assert.Null(SpaceHistory.DaysLeft(Points(5, i => 80 - 2 * i), 40 * GB, Today)); // too early
        Assert.Null(SpaceHistory.DaysLeft(Points(20, _ => 50), 50 * GB, Today));
        Assert.Null(SpaceHistory.DaysLeft(Points(20, i => 50 + i), 70 * GB, Today));
        Assert.Null(SpaceHistory.DaysLeft(Points(20, i => 900 - 0.1 * i), 898 * GB, Today)); // years away
    }

    [Fact]
    public void Remembers_one_number_a_day()
    {
        using var t = new TempFolder();
        string file = Path.Combine(t.Path, "space.json");
        const long GB = 1L << 30;
        for (int i = 0; i < 12; i++)
        {
            var h = new SpaceHistory(file);
            h.Record([new(@"C:\", (60 - 3 * i) * GB, 500 * GB)], Today.AddDays(i - 11));
            h.Record([new(@"C:\", (60 - 3 * i) * GB, 500 * GB)], Today.AddDays(i - 11));
        }
        var read = new SpaceHistory(file);
        Assert.Equal(9, read.DaysLeft(new(@"C:\", 27 * GB, 500 * GB), Today));
        Assert.Null(read.DaysLeft(new(@"C:\", 27 * GB, 900 * GB), Today)); // another drive with this letter
        Assert.Contains("9", SpaceAlert.Message([new(@"C:\", 27 * GB, 500 * GB)], d => read.DaysLeft(d, Today)));
        Assert.Contains("D:", SpaceAlert.Message([new(@"C:\", 200 * GB, 500 * GB), new(@"D:\", 5 * GB, 500 * GB)], _ => null));
        Assert.Null(SpaceAlert.Message([new(@"C:\", 200 * GB, 4000 * GB)], _ => 60));
        File.WriteAllText(file, "damaged");
        Assert.Null(new SpaceHistory(file).DaysLeft(new(@"C:\", 1, 500 * GB), Today));
    }

    [Fact]
    public void The_check_at_sign_in_is_switched_on_and_off()
    {
        using var r = new TestRegistry();
        var alert = new SpaceAlert(r.User);
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        TestRegistry.Put(r.User, run, ("Other", "x.exe"));
        Assert.False(alert.IsOn);
        alert.Set(true, @"C:\My Apps\HusnexaDisk.exe");
        Assert.True(alert.IsOn);
        using (var k = r.User.OpenSubKey(run)!) Assert.Equal("\"C:\\My Apps\\HusnexaDisk.exe\" --check-space", k.GetValue("Husnexa Disk"));
        TestRegistry.Put(r.User, approved, ("Husnexa Disk", new byte[] { 3, 0, 0, 0 }), ("Other", new byte[] { 3 }));
        Assert.False(alert.IsOn); // switched off in Task Manager
        alert.Set(true, @"C:\a.exe");
        Assert.True(alert.IsOn);
        alert.Set(false, @"C:\a.exe");
        Assert.False(alert.IsOn);
        using (var k = r.User.OpenSubKey(run)!) Assert.Equal(["Other"], k.GetValueNames());
    }
}
