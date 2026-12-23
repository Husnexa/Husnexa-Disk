using System.Numerics;
using HusnexaDisk.Core.Safety;

namespace HusnexaDisk.Core.Clean;

/// <param name="Gray">The whole picture as 32 x 32 grey values, row by row.</param>
public sealed record Picture(int Width, int Height, byte[] Gray)
{
    public const int Side = 32;
    public long Pixels => (long)Width * Height;
}

public sealed class SimilarProgress
{
    public int All, Done, Failed;
}

/// <summary>
/// Finds pictures that look the same although their files differ: a smaller copy, one sent through a chat app,
/// one saved again, several shots of the same moment. It is a guess, so nothing is chosen for the user.
/// </summary>
public sealed class SimilarFinder(SafetyGuard guard, Func<string, Picture?> read)
{
    private const long SmallestFile = 20 * 1024; // icons and buttons
    private static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".heic", ".heif", ".tif", ".tiff", ".avif" };

    private sealed record Look(DiskNode File, Picture Picture, ulong Across, ulong Down);

    /// <summary>The best picture of each group comes first: most pixels, then the larger file, then the older one.</summary>
    public List<DuplicateGroup> Find(DiskNode folder, SimilarProgress progress, Dictionary<DiskNode, Picture> pictures, CancellationToken cancel)
    {
        var files = DuplicateFinder.Candidates(guard, folder, SmallestFile, cancel).FindAll(f => Kinds.Contains(Path.GetExtension(f.Name)));
        progress.All = files.Count;
        var looks = new Look?[files.Count];
        Parallel.For(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = cancel }, i =>
        {
            if (read(files[i].FullPath) is not { } p) Interlocked.Increment(ref progress.Failed);
            else if (HasContent(p.Gray)) looks[i] = new(files[i], p, Slopes(p.Gray, false), Slopes(p.Gray, true));
            Interlocked.Increment(ref progress.Done);
        });

        var sorted = looks.OfType<Look>().OrderByDescending(l => l.Picture.Pixels).ThenByDescending(l => l.File.Size).ThenBy(l => l.File.Modified).ToList();
        var taken = new bool[sorted.Count];
        var groups = new List<DuplicateGroup>();
        for (int i = 0; i < sorted.Count; i++)
        {
            if (taken[i]) continue;
            cancel.ThrowIfCancellationRequested();
            List<DiskNode>? like = null;
            // Each one is compared with the best of its group, so a chain of small steps cannot join different pictures.
            for (int k = i + 1; k < sorted.Count; k++)
                if (!taken[k] && Alike(sorted[i], sorted[k])) { taken[k] = true; (like ??= [sorted[i].File]).Add(sorted[k].File); }
            if (like is null) continue;
            groups.Add(new(sorted[i].File.Size, like));
        }
        foreach (var l in sorted) pictures[l.File] = l.Picture;
        groups.Sort((a, b) => b.Wasted.CompareTo(a.Wasted));
        return groups;
    }

    private static bool Alike(Look a, Look b)
    {
        if (BitOperations.PopCount(a.Across ^ b.Across) + BitOperations.PopCount(a.Down ^ b.Down) > 12) return false;
        double shapeA = (double)a.Picture.Width / a.Picture.Height, shapeB = (double)b.Picture.Width / b.Picture.Height;
        if (Math.Abs(shapeA - shapeB) > 0.03 * shapeA) return false;
        long difference = 0;
        for (int i = 0; i < a.Picture.Gray.Length; i++) difference += Math.Abs(a.Picture.Gray[i] - b.Picture.Gray[i]);
        return difference <= 9 * a.Picture.Gray.Length;
    }

    /// <summary>A blank or almost blank picture is like every other one, so it takes no part.</summary>
    private static bool HasContent(byte[] gray)
    {
        double mean = gray.Average(g => (double)g);
        return gray.Average(g => (g - mean) * (g - mean)) > 25;
    }

    /// <summary>64 answers to "is it brighter than its neighbour?" on a grid of 9 x 8 fields.</summary>
    private static ulong Slopes(byte[] gray, bool down)
    {
        ulong bits = 0;
        for (int line = 0; line < 8; line++)
        {
            double last = Field(line, 0);
            for (int step = 1; step <= 8; step++)
            {
                double next = Field(line, step);
                bits = bits << 1 | (next > last ? 1UL : 0);
                last = next;
            }
        }
        return bits;

        double Field(int line, int step)
        {
            int from = step * Picture.Side / 9, to = (step + 1) * Picture.Side / 9, sum = 0;
            for (int l = line * 4; l < line * 4 + 4; l++)
                for (int s = from; s < to; s++) sum += gray[down ? s * Picture.Side + l : l * Picture.Side + s];
            return (double)sum / (4 * (to - from));
        }
    }

    /// <summary>
    /// The last check before pictures are removed: only files that are still as they were at the scan, from groups
    /// where one picture stays that is also unchanged.
    /// </summary>
    public static List<DiskNode> SafeToRemove(IEnumerable<DuplicateGroup> groups, Func<DiskNode, bool> chosen) =>
        [.. groups.Where(g => g.Copies.Any(c => !chosen(c) && Unchanged(c))).SelectMany(g => g.Copies.Where(c => chosen(c) && Unchanged(c)))];

    private static bool Unchanged(DiskNode file)
    {
        try
        {
            var now = new FileInfo(file.FullPath);
            return now.Exists && now.Length == file.Size && now.LastWriteTimeUtc.ToFileTimeUtc() == file.Modified;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}
