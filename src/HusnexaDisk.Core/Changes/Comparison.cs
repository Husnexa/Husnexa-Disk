namespace HusnexaDisk.Core.Changes;

public enum ChangeKind { Changed, New, Gone }

public sealed class ChangeNode
{
    public required string Name { get; init; }
    public required bool IsFolder { get; init; }
    public required ChangeKind Kind { get; init; }
    public ChangeNode? Parent { get; init; }
    public long Before { get; init; }
    public long Now { get; init; }
    public long Difference => Now - Before;

    /// <summary>What was added and what went away below, which can cancel out in <see cref="Difference"/>.</summary>
    public long Added { get; internal set; }
    public long Removed { get; internal set; }

    /// <summary>Only parts with a change worth showing, largest first.</summary>
    public List<ChangeNode> Children { get; } = [];

    public string FullPath
    {
        get
        {
            var parts = new Stack<string>();
            var n = this;
            for (; n.Parent is not null; n = n.Parent) parts.Push(n.Name);
            return parts.Count == 0 ? n.Name : n.Name.TrimEnd('\\') + "\\" + string.Join('\\', parts);
        }
    }
}

public static class Comparison
{
    public static ChangeNode Compare(SnapNode before, SnapNode now)
    {
        var top = new ChangeNode { Name = now.Name, IsFolder = true, Kind = ChangeKind.Changed, Before = before.Allocated, Now = now.Allocated };
        var order = new List<ChangeNode>();
        var open = new Stack<(ChangeNode Node, SnapNode? Before, SnapNode? Now)>();
        open.Push((top, before, now));
        while (open.TryPop(out var x))
        {
            order.Add(x.Node);
            var old = new Dictionary<(string, bool), SnapNode>();
            foreach (var c in x.Before?.Children ?? []) old[(c.Name, c.IsFolder)] = c;
            foreach (var c in x.Now?.Children ?? [])
            {
                old.Remove((c.Name, c.IsFolder), out var was);
                Add(x.Node, was, c);
            }
            foreach (var gone in old.Values) Add(x.Node, gone, null);
        }

        // From the bottom up, so that every folder finds its children finished.
        for (int i = order.Count - 1; i >= 0; i--)
        {
            var n = order[i];
            long explained = 0;
            foreach (var c in n.Children) { n.Added += c.Added; n.Removed += c.Removed; explained += c.Difference; }
            long rest = n.Difference - explained; // the item itself, or parts too small to be remembered
            if (rest > 0) n.Added += rest; else n.Removed -= rest;
            n.Children.RemoveAll(c => c.Added + c.Removed < Snapshot.Smallest);
            n.Children.Sort((a, b) => Weight(b).CompareTo(Weight(a)));
        }
        return top;

        void Add(ChangeNode parent, SnapNode? was, SnapNode? isNow)
        {
            var some = isNow ?? was!;
            var node = new ChangeNode
            {
                Name = some.Name, IsFolder = some.IsFolder, Parent = parent, Before = was?.Allocated ?? 0, Now = isNow?.Allocated ?? 0,
                Kind = was is null ? ChangeKind.New : isNow is null ? ChangeKind.Gone : ChangeKind.Changed,
            };
            parent.Children.Add(node);
            open.Push((node, was, isNow));
        }
    }

    private static long Weight(ChangeNode n) => Math.Max(n.Added, n.Removed);
}
