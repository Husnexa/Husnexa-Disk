using HusnexaDisk.Core.Cloud;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;

namespace HusnexaDisk.Core.Clean;

/// <summary>Finds folders without a single file at any depth, only in the places where people keep their own things.</summary>
public static class EmptyFolders
{
    internal static List<string> Places()
    {
        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var places = new[]
        {
            Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.MyDocuments), KnownFolders.Downloads,
            Folder(Environment.SpecialFolder.MyPictures), Folder(Environment.SpecialFolder.MyMusic), Folder(Environment.SpecialFolder.MyVideos),
        }.Where(p => !string.IsNullOrEmpty(p) && Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return places.FindAll(p => !places.Exists(o => IsBelow(p, o)));
    }

    public static List<JunkItem> Find(SafetyGuard guard, CancellationToken cancel) =>
        Find(guard, Places(), new CloudList().Folders().ConvertAll(f => f.Path), JunkFinder.TempAge, cancel);

    /// <param name="cloud">Left out, because a folder removed there also goes online and on other devices.</param>
    internal static List<JunkItem> Find(SafetyGuard guard, IEnumerable<string> places, IReadOnlyList<string> cloud, TimeSpan minimumAge, CancellationToken cancel)
    {
        var items = new List<JunkItem>();
        long limit = (DateTime.Now - minimumAge).ToFileTime();
        foreach (string place in places)
        {
            if (InCloud(place)) continue;
            DiskNode root;
            try { root = FolderWalker.Scan(place, new ScanProgress(), cancel); }
            catch (IOException) { continue; }

            var empty = Empty(root);
            var open = new Stack<DiskNode>([root]);
            while (open.TryPop(out var folder))
                foreach (var c in folder.Children)
                {
                    // Tools such as git keep empty folders on purpose and stop working without them.
                    if (!c.IsFolder || c.Has(NodeFlags.Link | NodeFlags.CloudOnly) || IsOfATool(c.Name)) continue;
                    string path = c.FullPath;
                    if (InCloud(path)) continue;
                    if (!empty.Contains(c)) { open.Push(c); continue; }
                    long newest = JunkFinder.NewestTime(c);
                    if (newest <= limit && guard.CheckName(path).Verdict == Verdict.Allowed) items.Add(new(path, 0, DateTime.FromFileTime(newest), true));
                }
        }
        items.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.CurrentCultureIgnoreCase));
        return items;

        bool InCloud(string path) => cloud.Any(c => path.Equals(c, StringComparison.OrdinalIgnoreCase) || IsBelow(path, c));
    }

    /// <summary>Asked again right before it goes: something may have been saved in it since the search. One that is gone holds nothing.</summary>
    public static bool IsStillEmpty(string path)
    {
        try { var root = FolderWalker.Scan(path, new ScanProgress(), default); return Empty(root).Contains(root); }
        catch (IOException) { return !Directory.Exists(path) && !File.Exists(path); }
    }

    private static HashSet<DiskNode> Empty(DiskNode root)
    {
        var empty = new HashSet<DiskNode>();
        foreach (var f in Enumerable.Reverse(root.FoldersFromTop())) // content before its folder
            if (!f.Has(NodeFlags.Unreadable | NodeFlags.Link | NodeFlags.CloudOnly) && Array.TrueForAll(f.Children, c => empty.Contains(c) && !IsOfATool(c.Name))) empty.Add(f);
        return empty;
    }

    private static bool IsOfATool(string name) => name.StartsWith('.') || name.StartsWith('$') || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase);
    private static bool IsBelow(string path, string folder) => path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
