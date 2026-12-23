using System.Diagnostics;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Changes;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;

namespace HusnexaDisk.Tests;

/// <summary>What makes such programs crash or stand still: strange names, very deep and very full folders, Cancel at a bad moment.</summary>
public class StressTests
{
    private readonly SafetyGuard _guard = new();
    private static DiskNode Scan(string path) => FolderWalker.Scan(path, new ScanProgress(), default);
    private static string L(string path) => FolderWalker.LongPath(path);

    /// <summary>Windows itself takes "a." for "a", so a careless program reads or removes the wrong one.</summary>
    private static string OddNames(TempFolder t)
    {
        string folder = Path.Combine(t.Path, "from", "odd");
        foreach (string sub in new[] { "...", ".. ", "sub", "sub." }) Directory.CreateDirectory(L(Path.Combine(folder, sub)));
        foreach (string name in new[] { "a", "a.", "a ", "con", "\U0001F600 اردو.txt", "half\uD83D.txt", @"sub\x", @"sub.\x", @"...\y" }) File.WriteAllText(L(folder + "\\" + name), "content of " + name.Length + (name[0] == 'a' ? "a" : ""));
        t.File(@"from\beside.txt", 10);
        t.File(@"beside.txt", 10);
        return folder;
    }

    [Fact]
    public async Task Deletes_folders_with_unusual_names_and_nothing_beside_them()
    {
        using var t = new TempFolder();
        string folder = OddNames(t);
        Assert.Equal(9, Scan(folder).FileCount);
        Assert.Null((await new PermanentDelete(_guard).DeleteAsync([new(folder, 10)], null, default)).Single().Problem);
        Assert.Equal(["beside.txt"], Directory.GetFileSystemEntries(Path.Combine(t.Path, "from")).Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(t.Path, "beside.txt")));
    }

    [Fact]
    public async Task Moves_folders_with_unusual_names_completely()
    {
        using var t = new TempFolder();
        string folder = OddNames(t), to = Path.Combine(t.Path, "to");
        Directory.CreateDirectory(to);
        Assert.Null((await new DriveMover(_guard).MoveAsync([new(folder, 10)], to, null, default)).Single().Problem);
        Assert.False(Directory.Exists(folder));
        Assert.Equal(9, Scan(to).FileCount);
        foreach (string name in new[] { "a", "a.", "a " }) Assert.Equal("content of " + name.Length + "a", File.ReadAllText(L(Path.Combine(to, "odd") + "\\" + name)));
        Assert.Null((await new PermanentDelete(_guard).DeleteAsync([new(Path.Combine(to, "odd"), 10)], null, default)).Single().Problem);
    }

    [Fact]
    public void A_broken_name_does_not_stop_the_scan_from_being_kept()
    {
        using var t = new TempFolder();
        var root = new DiskNode { Name = @"C:\", Flags = NodeFlags.Folder, Children = [new() { Name = "half\uD83D.bin", Size = 5 << 20, Allocated = 5 << 20 }] };
        root.Total();
        var info = new SnapshotStore(t.Path).Save(root, false, DateTime.Now);
        Assert.Equal(5 << 20, Assert.Single(SnapshotStore.Load(info!).Children).Allocated);
        var log = new UndoLog(Path.Combine(t.Path, "history.json"));
        Assert.NotNull(log.Add("Test", [new MoveOutcome(@"C:\half" + '\uD83D', 1, @"C:\$Recycle.Bin\S-1-5\$R1", null)]));
        Assert.Single(new UndoLog(Path.Combine(t.Path, "history.json")).Entries);
    }

    [Fact]
    public async Task Works_two_thousand_folders_deep()
    {
        using var t = new TempFolder();
        string deep = L(Path.Combine(t.Path, "deep"));
        Directory.CreateDirectory(deep);
        for (int i = 0; i < 2_000; i++) Directory.CreateDirectory(deep += @"\d");
        foreach (string name in new[] { "one", "two" }) File.WriteAllBytes(deep + "\\" + name, new byte[70_000]);
        var root = Scan(t.Path);
        Assert.Equal(2, root.FileCount);
        Assert.Equal(2, Assert.Single(new DuplicateFinder(_guard).Find(root, 1, new DuplicateProgress(), default)).Copies.Count);
        Assert.Null((await new PermanentDelete(_guard).DeleteAsync([new(Path.Combine(t.Path, "deep"), 140_000)], null, default)).Single().Problem);
        Assert.Empty(Directory.GetFileSystemEntries(t.Path));
    }

    [Fact]
    public async Task Survives_files_that_come_and_go_during_the_scan()
    {
        using var t = new TempFolder();
        for (int i = 0; i < 40; i++) t.File($@"d{i}\keep.bin", 10);
        using var stop = new CancellationTokenSource();
        var noise = Task.Run(() =>
        {
            for (int i = 0; !stop.IsCancellationRequested; i++)
            {
                string p = t.File($@"n{i % 20}\x.bin", 10);
                Directory.Delete(Path.GetDirectoryName(p)!, true);
            }
        });
        for (int i = 0; i < 60; i++) Assert.True(Scan(t.Path).FileCount >= 40);
        stop.Cancel();
        await noise;
    }

    [Fact]
    public void Cancel_ends_every_search_at_once()
    {
        using var t = new TempFolder();
        t.File("a", 100_000); t.File("b", 100_000);
        var root = Scan(t.Path);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FolderWalker.Scan(t.Path, new ScanProgress(), stop.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => new DuplicateFinder(_guard).Find(root, 1, new DuplicateProgress(), stop.Token));
        var group = new DuplicateGroup(100_000, root.Children);
        Assert.ThrowsAny<OperationCanceledException>(() => DuplicateFinder.SafeToRemove([group], f => f.Name == "a", stop.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => new JunkFinder(_guard).Find(stop.Token));
    }

    [Fact]
    public void Many_files_leave_the_map_at_once()
    {
        static DiskNode Entry(string name) => new() { Name = name, Size = 5, Allocated = 8 };
        var files = Enumerable.Range(0, 60_000).Select(i => Entry("f" + i)).ToArray();
        files[1].Flags = NodeFlags.HardLink;
        var full = new DiskNode { Name = "full", Flags = NodeFlags.Folder, Children = files };
        var other = new DiskNode { Name = "other", Flags = NodeFlags.Folder, Children = [Entry("x"), Entry("y")] };
        var root = new DiskNode { Name = @"C:\", Flags = NodeFlags.Folder, Children = [full, other] };
        root.Total();
        var clock = Stopwatch.StartNew();
        DiskNode.Detach([.. files.Take(59_990), files[0], other]);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), clock.Elapsed.ToString());
        Assert.Equal((50L, 80L, 10, 10), (root.Size, root.Allocated, root.FileCount, full.Children.Length));
        Assert.Same(full, Assert.Single(root.Children));
    }
}
