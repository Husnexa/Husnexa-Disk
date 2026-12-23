namespace HusnexaDisk.Core.Clean;

public static class LargeFiles
{
    /// <summary>The largest files of a scan, largest first.</summary>
    /// <param name="name">Parts of the name in any order; "*.mp4" works too.</param>
    public static List<DiskNode> Find(DiskNode root, long minimumBytes, FileKind? kind = null, int count = 1000, string name = "")
    {
        string[] parts = name.Split([' ', '*'], StringSplitOptions.RemoveEmptyEntries);
        var best = new PriorityQueue<DiskNode, long>();
        foreach (var f in root.Files())
        {
            if (f.Allocated < minimumBytes || f.Has(NodeFlags.HardLink)) continue;
            if (kind is { } k && FileKinds.Of(f.Name) != k) continue;
            if (!Array.TrueForAll(parts, p => f.Name.Contains(p, StringComparison.CurrentCultureIgnoreCase))) continue;
            if (best.Count < count) best.Enqueue(f, f.Allocated);
            else best.EnqueueDequeue(f, f.Allocated);
        }
        var list = new List<DiskNode>(best.Count);
        while (best.TryDequeue(out var f, out _)) list.Add(f);
        list.Reverse();
        return list;
    }
}
