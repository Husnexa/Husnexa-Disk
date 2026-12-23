using HusnexaDisk.Core;
using HusnexaDisk.Core.Changes;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Map;

namespace HusnexaDisk.Tests;

public class ChangesTests
{
    private const long MB = 1L << 20;

    private static DiskNode File(string name, long mb) => new() { Name = name, Size = mb * MB, Allocated = mb * MB };
    private static DiskNode Folder(string name, params DiskNode[] children) => new() { Name = name, Flags = NodeFlags.Folder, Children = children };
    private static DiskNode Drive(params DiskNode[] children) { var d = Folder(@"X:\", children); d.Total(); return d; }
    private static ChangeNode Compare(DiskNode a, DiskNode b) => Comparison.Compare(Snapshot.From(a), Snapshot.From(b));

    [Fact]
    public void Finds_what_grew_what_is_new_and_what_is_gone()
    {
        var before = Drive(Folder("Games", File("a.pak", 100)), Folder("Old", File("x.iso", 50)), Folder("Same", File("s.bin", 30)));
        var now = Drive(Folder("Games", File("a.pak", 100), File("b.pak", 400)), Folder("Same", File("s.bin", 30)));
        var top = Compare(before, now);

        Assert.Equal((350 * MB, 400 * MB, 50 * MB), (top.Difference, top.Added, top.Removed));
        Assert.Equal(["Games", "Old"], top.Children.Select(c => c.Name)); // "Same" is left out
        Assert.Equal(ChangeKind.New, top.Children[0].Children.Single().Kind);
        Assert.Equal(@"X:\Games\b.pak", top.Children[0].Children.Single().FullPath);
        Assert.Equal(ChangeKind.Gone, top.Children[1].Kind);
    }

    [Fact]
    public void Shows_changes_that_cancel_each_other_out()
    {
        var top = Compare(Drive(Folder("F", File("a", 200))), Drive(Folder("F", File("b", 200))));
        Assert.Equal(0, top.Difference);
        Assert.Equal((200 * MB, 200 * MB), (top.Added, top.Removed));
        Assert.Equal(2, top.Children.Single().Children.Count);
    }

    [Fact]
    public void Many_small_files_count_in_their_folder()
    {
        DiskNode Small(int n) => Folder("Cache", [.. Enumerable.Range(0, n).Select(i => new DiskNode { Name = i + ".tmp", Size = 1000, Allocated = 100_000 })]);
        var top = Compare(Drive(Small(100)), Drive(Small(900)));
        var cache = top.Children.Single();
        Assert.Equal(80_000_000, cache.Added);
        Assert.Empty(cache.Children);
    }

    [Fact]
    public void Nothing_changed_gives_an_empty_list() =>
        Assert.Empty(Compare(Drive(File("a", 5)), Drive(File("a", 5))).Children);

    [Fact]
    public void Saves_lists_and_loads_scans_of_the_same_place()
    {
        using var t = new TempFolder();
        var store = new SnapshotStore(t.Path);
        var day = new DateTime(2026, 5, 1, 9, 0, 0);
        var drive = Drive(Folder("Videos", File("ä 日本.mp4", 700), Folder("In", File("b.mp4", 20))), File("c.bin", 3));
        store.Save(drive, true, day);
        store.Save(Drive(File("c.bin", 3)), false, day.AddDays(1));
        var other = Folder(@"Y:\", File("z", 9)); other.Total();
        store.Save(other, false, day);
        t.File("broken.hxscan", 40, 200);

        var list = store.List(@"x:\");
        Assert.Equal([day.AddDays(1), day], list.Select(i => i.Time));
        Assert.True(list[1].Fast);
        Assert.Equal(723 * MB, list[1].Allocated);
        Assert.Empty(Comparison.Compare(SnapshotStore.Load(list[1]), Snapshot.From(drive)).Children);

        store.Forget(@"X:\");
        Assert.Empty(store.List(@"X:\"));
        Assert.Single(store.List(@"Y:\"));
    }

    [Fact]
    public void Keeps_a_limited_number_and_reports_damage()
    {
        using var t = new TempFolder();
        var store = new SnapshotStore(t.Path);
        var day = new DateTime(2026, 5, 1);
        var drive = Drive(Folder("F", File("a", 5), File("b", 6)));
        for (int i = 0; i < SnapshotStore.KeepPerPlace + 3; i++) store.Save(drive, false, day.AddDays(i));
        var list = store.List(@"X:\");
        Assert.Equal(SnapshotStore.KeepPerPlace, list.Count);
        Assert.Equal(day.AddDays(3), list[^1].Time);

        byte[] bytes = System.IO.File.ReadAllBytes(list[0].File);
        System.IO.File.WriteAllBytes(list[0].File, bytes[..(bytes.Length - 25)]);
        Assert.ThrowsAny<Exception>(() => SnapshotStore.Load(list[0]));
    }

    [Fact]
    public void Survives_folders_nested_a_hundred_thousand_deep()
    {
        DiskNode Chain(long mb)
        {
            var node = Folder("last", File("deep.bin", mb));
            for (int i = 0; i < 100_000; i++) node = Folder("d", node);
            return Drive(node);
        }
        DiskNode before = Chain(5), now = Chain(9);
        Assert.Equal(9 * MB, now.Allocated);
        Assert.Equal(0, JunkFinder.NewestTime(now));
        Assert.NotEmpty(Treemap.Layout(now, 800, 600));
        Assert.Equal(4 * MB, Compare(before, now).Added);
        using var t = new TempFolder();
        var store = new SnapshotStore(t.Path);
        Assert.Equal(4 * MB, Comparison.Compare(SnapshotStore.Load(store.Save(before, false, DateTime.Now)!), Snapshot.From(now)).Added);
    }

    [Fact]
    public void Compares_two_scans_of_real_files()
    {
        using var t = new TempFolder();
        Directory.CreateDirectory(Path.Combine(t.Path, "a"));
        void Write(string name, int mb) => System.IO.File.WriteAllBytes(Path.Combine(t.Path, name), new byte[mb * MB]);
        DiskNode Scan() => HusnexaDisk.Core.Scan.DiskScanner.Scan(t.Path, new(), CancellationToken.None, false).Root;
        Write(@"a\grows.bin", 2); Write("goes.bin", 3); Write("stays.bin", 2);
        var before = Snapshot.From(Scan());
        Write(@"a\grows.bin", 6); Write("comes.bin", 1); System.IO.File.Delete(Path.Combine(t.Path, "goes.bin"));

        var top = Comparison.Compare(before, Snapshot.From(Scan()));
        Assert.Equal((5 * MB, 3 * MB), (top.Added, top.Removed));
        Assert.Equal(["a", "goes.bin", "comes.bin"], top.Children.Select(c => c.Name));
        Assert.Equal(Path.Combine(t.Path, "a", "grows.bin"), top.Children[0].Children.Single().FullPath);
    }
}
