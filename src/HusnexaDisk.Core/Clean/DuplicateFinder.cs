using System.Security.Cryptography;
using HusnexaDisk.Core.Safety;

namespace HusnexaDisk.Core.Clean;

public sealed record DuplicateGroup(long FileSize, IReadOnlyList<DiskNode> Copies)
{
    /// <summary>Space that comes free when only the first copy stays.</summary>
    public long Wasted => Copies.Skip(1).Sum(c => c.Size);
}

public sealed class DuplicateProgress
{
    public long BytesToRead, BytesRead;
}

/// <summary>Finds files with exactly the same content: same size, then same start, then same SHA-256 of everything.</summary>
public sealed class DuplicateFinder(SafetyGuard guard)
{
    private const int StartLength = 64 * 1024;

    public List<DuplicateGroup> Find(DiskNode folder, long minimumBytes, DuplicateProgress progress, CancellationToken cancel)
    {
        var bySize = Candidates(guard, folder, minimumBytes, cancel).GroupBy(f => f.Size).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList();

        var sameStart = new List<List<DiskNode>>();
        foreach (var g in Split(bySize, f => Hash(f, StartLength, null, cancel), cancel)) sameStart.Add(g);

        progress.BytesToRead = sameStart.Where(g => g[0].Size > StartLength).Sum(g => g.Sum(f => f.Size));
        var groups = new List<DuplicateGroup>();
        foreach (var g in Split(sameStart, f => f.Size <= StartLength ? "" : Hash(f, long.MaxValue, progress, cancel), cancel))
            groups.Add(new DuplicateGroup(g[0].Size, g.OrderBy(f => f.Modified).ThenBy(f => f.FullPath.Length).ToList()));
        groups.Sort((a, b) => b.Wasted.CompareTo(a.Wasted));
        return groups;
    }

    /// <summary>
    /// Leaves out what is not the user's own to sort: protected places, app data, hidden tool folders such as .git,
    /// and files that only exist in the cloud (reading them would download them).
    /// </summary>
    internal static List<DiskNode> Candidates(SafetyGuard guard, DiskNode top, long minimumBytes, CancellationToken cancel = default)
    {
        var found = new List<DiskNode>();
        var stack = new Stack<(DiskNode Node, string Path)>();
        stack.Push((top, top.FullPath));
        const NodeFlags skip = NodeFlags.HardLink | NodeFlags.CloudOnly | NodeFlags.Link;
        while (stack.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var (node, path) = stack.Pop();
            foreach (var c in node.Children)
            {
                if ((c.Flags & skip) != 0 || c.Size < minimumBytes) continue;
                string child = path.EndsWith('\\') ? path + c.Name : path + "\\" + c.Name;
                if (c.IsFolder)
                {
                    if (c.Name.StartsWith('.') || c.Name.StartsWith('$') || c.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                        || c.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!guard.CheckName(child).ContentMayGo) continue;
                    stack.Push((c, child));
                }
                else if (guard.CheckName(child).Verdict == Verdict.Allowed) found.Add(c);
            }
        }
        return found;
    }

    private static IEnumerable<List<DiskNode>> Split(List<List<DiskNode>> groups, Func<DiskNode, string?> key, CancellationToken cancel)
    {
        var all = groups.SelectMany((g, i) => g.Select(f => (Group: i, File: f))).ToArray();
        var keys = new string?[all.Length];
        // Two at a time: more would only make a hard disk jump back and forth.
        Parallel.For(0, all.Length, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = cancel }, i => keys[i] = key(all[i].File));
        return all.Zip(keys).Where(x => x.Second is not null)
            .GroupBy(x => (x.First.Group, x.Second)).Where(g => g.Count() > 1)
            .Select(g => g.Select(x => x.First.File).ToList()).ToList();
    }

    /// <summary>null = the file changed or could not be read, so it takes no part.</summary>
    private static string? Hash(DiskNode file, long limit, DuplicateProgress? progress, CancellationToken cancel)
    {
        try
        {
            using var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            if (stream.Length != file.Size) return null;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[(int)Math.Min(1024 * 1024, limit)];
            long left = Math.Min(limit, stream.Length);
            while (left > 0)
            {
                cancel.ThrowIfCancellationRequested();
                int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (n == 0) return null;
                sha.AppendData(buffer, 0, n);
                left -= n;
                if (progress is not null) Interlocked.Add(ref progress.BytesRead, n);
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The last check before copies are moved. Returns only the files that may go: a group whose copies are all
    /// chosen, or whose remaining copy changed or vanished since the search, gives nothing.
    /// </summary>
    public static List<DiskNode> SafeToRemove(IEnumerable<DuplicateGroup> groups, Func<DiskNode, bool> chosen, CancellationToken cancel, DuplicateProgress? progress = null)
    {
        var result = new List<DiskNode>();
        var work = groups.Where(g => g.Copies.Any(chosen)).ToList();
        if (progress is not null) progress.BytesToRead = work.Sum(g => g.FileSize * (g.Copies.Count(chosen) + 1));
        foreach (var g in work)
        {
            var go = g.Copies.Where(chosen).ToList();
            string? content = null;
            foreach (var stay in g.Copies.Where(c => !chosen(c)))
                if ((content = Hash(stay, long.MaxValue, progress, cancel)) is not null) break;
            if (content is null) continue;
            result.AddRange(go.Where(f => Hash(f, long.MaxValue, progress, cancel) == content));
        }
        return result;
    }
}
