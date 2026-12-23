using HusnexaDisk.Core;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Explain;
using HusnexaDisk.Core.Safety;

namespace HusnexaDisk.Tests;

public class ExplainTests
{
    private const long MB = 1L << 20;
    private static DiskNode F(string name, long mb) => new() { Name = name, Size = mb * MB, Allocated = mb * MB };
    private static DiskNode D(string name, params DiskNode[] children) => new() { Name = name, Flags = NodeFlags.Folder, Children = children };

    private static DiskNode Drive()
    {
        var root = D(@"C:\",
            F("hiberfil.sys", 6_000), F("pagefile.sys", 9_000),
            D("Windows", D("WinSxS", F("a.dll", 8_000)), D("Installer", F("b.msi", 2_000)), D("SoftwareDistribution", F("u.cab", 3_000)), F("c.exe", 1_000)),
            D("Work", D("Windows", F("clip.mp4", 700)), D("app", D("node_modules", F("x.js", 300)), D(".git", F("pack", 200)))),
            D("Users", D("Sam",
                D("Downloads", F("film.mp4", 4_000), F("ubuntu.iso", 5_000)),
                D("Videos", D("Trip", F("1.mp4", 7_000)), F("2.mkv", 500)),
                D("AppData", D("Local", D("Temp", F("t.tmp", 900)), D("Docker", F("ext4.vhdx", 30_000)), D("Editor", D("Index", F("i.db", 2_500))), D("Packages", F("p.dat", 100)))))));
        root.Total();
        return root;
    }

    private static DiskNode At(DiskNode root, string path) => path.Split('\\').Aggregate(root, (n, part) => n.Children.Single(c => c.Name == part));

    [Theory]
    [InlineData("hiberfil.sys", "Hibernation file")]
    [InlineData(@"Windows\WinSxS\a.dll", "Windows itself")]
    [InlineData(@"Windows\SoftwareDistribution", "Windows Update downloads")]
    [InlineData(@"Work\Windows\clip.mp4", null)] // a folder that only has the same name
    [InlineData(@"Work\app\node_modules\x.js", "Developer packages")]
    [InlineData(@"Work\app\.git", "Project history")]
    [InlineData(@"Users\Sam\Downloads\ubuntu.iso", "Disc image")]
    [InlineData(@"Users\Sam\Downloads\film.mp4", "Downloads")]
    [InlineData(@"Users\Sam\AppData\Local\Docker\ext4.vhdx", "Disks of virtual machines")]
    [InlineData(@"Users\Sam\AppData\Local\Temp", "Temporary files")]
    [InlineData(@"Users\Sam\Videos\2.mkv", null)]
    [InlineData("Users", null)]
    public void Knows_well_known_places(string path, string? title) => Assert.Equal(title, Explainer.Explain(At(Drive(), path))?.ToString());

    [Fact]
    public void Sums_every_file_once()
    {
        var root = Drive();
        var all = Reasons.Find(root, 100);
        Assert.Equal(root.Allocated, all.Sum(r => r.Bytes));
        long Of(string title) => all.Single(r => r.About.ToString() == title).Bytes / MB;
        Assert.Equal(30_000, Of("Disks of virtual machines"));
        Assert.Equal(11_000, Of("Windows itself")); // with its store of parts and the setup files, without the downloads
        Assert.Equal(9_000, Of("Downloads")); // the film and the disc image too
        Assert.Equal(8_200, Of("Videos"));
        Assert.Equal(2_600, Of("App data"));

        var top = Reasons.Find(root);
        Assert.Equal(5, top.Count);
        Assert.Equal(top.OrderByDescending(r => r.Bytes), top);
        Assert.Equal("ext4.vhdx", top[0].Largest.Name);
        Assert.Equal("Trip", all.Single(r => r.About.ToString() == "Videos").Largest.Name);
        Assert.Equal("Index", all.Single(r => r.About.ToString() == "App data").Largest.Name);
    }

    [Fact]
    public void A_scan_that_starts_inside_a_known_place_counts_as_that_place()
    {
        var root = D(@"D:\Users\Sam\Downloads", F("a.mp4", 500));
        root.Total();
        Assert.Equal("Downloads", Assert.Single(Reasons.Find(root)).About.ToString());
    }

    [Fact]
    public void Offers_caches_of_apps_and_tools_but_not_their_data()
    {
        using var t = new TempFolder();
        string At(string p) => Path.Combine(t.Path, p);
        foreach (string f in new[] { @"r\discord\Cache\a", @"r\discord\GPUCache\a", @"r\discord\Local Storage\keep", @"r\discord\settings.json", @"r\Code\CachedData\x\a", @"r\Code\User\keep",
            @"l\npm-cache\_cacache\a", @"l\npm-cache\_logs\keep", @"p\.nuget\packages\lib\a", @"p\.gradle\gradle.properties" }) t.File(f, 1_000);
        var finder = new JunkFinder(new SafetyGuard());
        var groups = new List<JunkGroup>();
        finder.AddApps(groups, At("r"), p => p == "Code", default);
        finder.AddDeveloper(groups, At("l"), At("p"), default);
        Assert.Equal(["Discord cache", "Visual Studio Code cache", "Developer caches"], groups.Select(g => g.Title));
        Assert.Equal([At(@"r\discord\Cache"), At(@"r\discord\GPUCache"), At(@"r\Code\CachedData"), At(@"l\npm-cache\_cacache"), At(@"p\.nuget\packages")], groups.SelectMany(g => g.Items).Select(i => i.Path));
        Assert.All(groups, g => Assert.False(g.TickedAtStart));
        Assert.Equal([false, true, false], groups.Select(g => g.Notice is not null));
    }
}
