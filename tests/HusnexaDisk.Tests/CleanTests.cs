using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;

namespace HusnexaDisk.Tests;

public class CleanTests
{
    private readonly SafetyGuard _guard = new();

    private List<DuplicateGroup> Duplicates(TempFolder t) =>
        new DuplicateFinder(_guard).Find(FolderWalker.Scan(t.Path, new ScanProgress(), default), 1_000, new DuplicateProgress(), default);

    [Fact]
    public void Finds_equal_content_only()
    {
        using var t = new TempFolder();
        string first = t.File("a.bin", 200_000, 5);
        t.File(@"sub\b.bin", 200_000, 5);
        t.File("other content.bin", 200_000, 6);
        // same size and same start, different end
        string late = t.File("late.bin", 200_000, 5);
        using (var f = File.OpenWrite(late)) { f.Position = 199_999; f.WriteByte(9); }
        t.File("small.txt", 10, 5); t.File("small2.txt", 10, 5);
        t.File(@"node_modules\c.bin", 200_000, 5);
        t.File(@".git\d.bin", 200_000, 5);
        File.SetLastWriteTime(first, DateTime.Now.AddYears(-1));

        var g = Assert.Single(Duplicates(t));
        Assert.Equal(["a.bin", "b.bin"], g.Copies.Select(c => c.Name));
        Assert.Equal(200_000, g.Wasted);
    }

    [Fact]
    public void One_copy_always_stays()
    {
        using var t = new TempFolder();
        string a = t.File("a.bin", 5_000), b = t.File("b.bin", 5_000);
        var groups = Duplicates(t);
        Assert.Empty(DuplicateFinder.SafeToRemove(groups, _ => true, default));
        Assert.Equal(["b.bin"], DuplicateFinder.SafeToRemove(groups, f => f.Name == "b.bin", default).Select(f => f.Name));
        File.WriteAllBytes(a, new byte[5_000]); // the copy that should stay changed meanwhile
        Assert.Empty(DuplicateFinder.SafeToRemove(groups, f => f.Name == "b.bin", default));
    }

    [Fact]
    public void Temporary_items_must_be_old_in_every_part()
    {
        using var t = new TempFolder();
        void Age(string path, int days)
        {
            var when = DateTime.Now.AddDays(-days);
            if (Directory.Exists(path)) { Directory.SetCreationTime(path, when); Directory.SetLastWriteTime(path, when); }
            else { File.SetCreationTime(path, when); File.SetLastWriteTime(path, when); }
        }
        Age(t.File("old.tmp", 10), 9);
        t.File("new.tmp", 10);
        Age(t.File(@"oldfolder\x.tmp", 10), 9); Age(Path.Combine(t.Path, "oldfolder"), 9);
        t.File(@"mixed\new.tmp", 10); Age(Path.Combine(t.Path, "mixed"), 9);

        var finder = new JunkFinder(_guard);
        Assert.Equal(["old.tmp", "oldfolder"], finder.Inside(t.Path, JunkFinder.TempAge, default).Select(i => i.Name).Order());
        Assert.Equal(["old.tmp"], finder.OldFiles(t.Path, JunkFinder.TempAge, default).Select(i => i.Name));
    }

    [Fact]
    public void Nothing_offered_is_protected()
    {
        foreach (var g in new JunkFinder(_guard).Find(default))
            Assert.All(g.Items, i => Assert.False(_guard.CheckName(i.Path).IsBlocked, i.Path));
    }
}
