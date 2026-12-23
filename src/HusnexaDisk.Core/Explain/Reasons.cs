namespace HusnexaDisk.Core.Explain;

/// <summary>One thing that fills the drive. <paramref name="Largest"/> is the best place to start looking.</summary>
public sealed record Reason(About About, long Bytes, DiskNode Largest, long LargestBytes);

/// <summary>Sums a scan up into a few things a person can do something about. Every file counts once.</summary>
public static class Reasons
{
    private const long Smallest = 100L << 20;

    public static List<Reason> Find(DiskNode root, int most = 5)
    {
        var sums = new Dictionary<About, long>();
        var parts = new Dictionary<(About About, DiskNode Place, DiskNode At), long>();
        var stack = new Stack<(DiskNode Folder, About? About, DiskNode Place)>();
        stack.Push((root, Explainer.OfPath(root.FullPath), root));
        while (stack.Count > 0)
        {
            var (folder, about, place) = stack.Pop();
            foreach (var n in folder.Children)
            {
                if (n.IsFolder)
                {
                    var own = Explainer.OfFolder(n);
                    // Inside Windows and the program folders only their own parts are told apart.
                    if (own is null || about is not null && !own.Alone && own != Explainer.Updates && own != Explainer.Temp && own != Explainer.Dumps) stack.Push((n, about, place));
                    else stack.Push((n, own.PartOf ?? own, n));
                    continue;
                }
                if (n.Allocated == 0) continue;
                var file = Explainer.OfFile(n);
                bool byItself = file is not null && (file.Alone || about is null);
                var counted = byItself ? file! : about ?? Explainer.Kinds[(int)FileKinds.Of(n.Name)];
                var at = byItself ? n : folder;
                var key = (counted, byItself || about is null ? at : place, at);
                sums[counted] = sums.GetValueOrDefault(counted) + n.Allocated;
                parts[key] = parts.GetValueOrDefault(key) + n.Allocated;
            }
        }

        var top = sums.Where(s => s.Value >= Smallest).OrderByDescending(s => s.Value).Take(most).ToList();
        var byAbout = parts.ToLookup(p => p.Key.About);
        return top.ConvertAll(t =>
        {
            var place = byAbout[t.Key].GroupBy(p => p.Key.Place).MaxBy(g => g.Sum(p => p.Value))!;
            var (largest, bytes) = Narrow(place.Key, place);
            return new Reason(t.Key, t.Value, largest, bytes);
        });
    }

    /// <summary>Goes down while one folder holds most of it: "AppData" says little, the app inside says a lot.</summary>
    private static (DiskNode, long) Narrow(DiskNode place, IEnumerable<KeyValuePair<(About, DiskNode, DiskNode At), long>> parts)
    {
        // Only what counts here: a virtual disk inside AppData is a line of its own.
        var below = new Dictionary<DiskNode, long>();
        foreach (var (key, bytes) in parts)
            for (var n = key.At; n is not null; n = n == place ? null : n.Parent) below[n] = below.GetValueOrDefault(n) + bytes;
        while (place.Children.Where(c => c.IsFolder).MaxBy(c => below.GetValueOrDefault(c)) is { } c && below.GetValueOrDefault(c) > below[place] * 0.6) place = c;
        return (place, below[place]);
    }
}
