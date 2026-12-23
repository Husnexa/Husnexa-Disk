using System.Runtime.InteropServices;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Map;
using HusnexaDisk.Core.Scan;

namespace HusnexaDisk.Tests;

public class WalkerAndMapTests
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string name, string existing, nint security);

    [Fact]
    public void Walks_folders_and_counts_hard_links_once()
    {
        using var t = new TempFolder();
        string a = t.File(@"a\one.bin", 100_000);
        t.File(@"a\deep\er\two.mp4", 300_000);
        t.File("empty.txt", 0);
        Assert.True(CreateHardLink(Path.Combine(t.Path, "again.bin"), a, 0));

        var root = FolderWalker.Scan(t.Path, new ScanProgress(), default);
        Assert.Equal(400_000, root.Size);
        Assert.Equal(4, root.FileCount);
        Assert.InRange(root.Allocated, 400_000, 420_000);
        Assert.Equal("a", root.Children[0].Name);
        Assert.Equal(Path.Combine(t.Path, @"a\deep\er\two.mp4"), LargeFiles.Find(root, 200_000).Single().FullPath);
        Assert.Equal("two.mp4", LargeFiles.Find(root, 0, name: "*.MP4 tw").Single().Name);
        Assert.Empty(LargeFiles.Find(root, 0, name: "two nothing"));
    }

    [Fact]
    public void Does_not_follow_junctions()
    {
        using var t = new TempFolder();
        t.File(@"real\x.bin", 50_000);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
            $"/c mklink /J \"{t.Path}\\link\" \"{t.Path}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        var root = FolderWalker.Scan(t.Path, new ScanProgress(), default);
        Directory.Delete(Path.Combine(t.Path, "link"));
        Assert.Equal(1, root.FileCount);
        Assert.True(root.Children.Single(c => c.Name == "link").Has(NodeFlags.Link));
    }

    [Fact]
    public void A_missing_folder_is_an_error_not_an_empty_result() =>
        Assert.ThrowsAny<IOException>(() => FolderWalker.Scan(@"C:\does not exist 4711", new ScanProgress(), default));

    [Fact]
    public void Detach_corrects_every_folder_above()
    {
        using var t = new TempFolder();
        t.File(@"a\b\one.bin", 10_000);
        t.File(@"a\two.bin", 20_000);
        var root = FolderWalker.Scan(t.Path, new ScanProgress(), default);
        root.Children[0].Children.Single(c => c.Name == "b").Detach();
        Assert.Equal((20_000, 1), (root.Size, root.FileCount));
    }

    [Fact]
    public void Map_areas_match_sizes_and_tiles_stay_inside()
    {
        using var t = new TempFolder();
        var random = new Random(7);
        for (int i = 0; i < 60; i++) t.File($@"f{i % 7}\{i}.bin", random.Next(5_000, 400_000));
        var root = FolderWalker.Scan(t.Path, new ScanProgress(), default);
        var tiles = Treemap.Layout(root, 900, 600);

        Assert.All(tiles, x => Assert.True(x.Box.X >= -0.01 && x.Box.Y >= -0.01 && x.Box.Right <= 900.01 && x.Box.Bottom <= 600.01));
        foreach (var f in tiles.Where(x => x.Depth == 1))
            Assert.Equal((double)f.Node.Allocated / root.Allocated, f.Box.Width * f.Box.Height / (900 * 600), 3);
        var files = tiles.Where(x => !x.Node.IsFolder).ToList();
        Assert.Equal(60, files.Count);
        for (int i = 0; i < files.Count; i++)
            for (int j = i + 1; j < files.Count; j++)
            {
                Box a = files[i].Box, b = files[j].Box;
                double w = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X), h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                Assert.False(w > 0.01 && h > 0.01, "two files overlap");
            }
    }
}
