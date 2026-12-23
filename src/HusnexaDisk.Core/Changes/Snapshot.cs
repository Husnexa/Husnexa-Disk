namespace HusnexaDisk.Core.Changes;

/// <summary>One remembered file or folder.</summary>
public sealed class SnapNode(string name, bool isFolder, long allocated)
{
    public string Name { get; } = name;
    public bool IsFolder { get; } = isFolder;
    public long Allocated { get; } = allocated;
    public List<SnapNode> Children { get; } = [];
}

public sealed record SnapshotInfo(string File, string Root, DateTime Time, bool Fast, long Allocated, int FileCount);

/// <summary>The sizes of a scan without its small parts, which is all a comparison needs.</summary>
public static class Snapshot
{
    /// <summary>Anything smaller only counts in the size of its folder.</summary>
    public const long Smallest = 1L << 20;

    // No recursion here or in the comparison: folders can be nested thousands of levels deep.
    public static SnapNode From(DiskNode root)
    {
        var top = new SnapNode(root.Name, true, root.Allocated);
        var open = new Stack<(DiskNode From, SnapNode To)>();
        open.Push((root, top));
        while (open.TryPop(out var x))
            foreach (var c in x.From.Children)
            {
                if (c.Allocated < Smallest) break; // largest first
                var copy = new SnapNode(c.Name, c.IsFolder, c.Allocated);
                x.To.Children.Add(copy);
                if (c.IsFolder) open.Push((c, copy));
            }
        return top;
    }
}
