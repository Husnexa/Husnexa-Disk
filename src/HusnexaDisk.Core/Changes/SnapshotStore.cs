using System.IO.Compression;

namespace HusnexaDisk.Core.Changes;

/// <summary>Keeps the sizes of earlier scans in the app's own folder, on this PC only.</summary>
public sealed class SnapshotStore(string? folder = null)
{
    private const string Mark = "HusnexaDisk scan 1", Extension = ".hxscan";
    public const int KeepPerPlace = 20;

    private readonly string _folder = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Husnexa Disk", "scans");

    /// <summary>Saves a scan and lets the oldest ones of the same place go. Returns null when the disk does not allow it.</summary>
    public SnapshotInfo? Save(DiskNode root, bool fast, DateTime time) => Save(Snapshot.From(root), root.FileCount, fast, time);

    public SnapshotInfo? Save(SnapNode root, int fileCount, bool fast, DateTime time)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            string file = Path.Combine(_folder, time.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N")[..6] + Extension);
            var info = new SnapshotInfo(file, root.Name, time, fast, root.Allocated, fileCount);
            using (var stream = File.Create(file + ".new")) Write(stream, info, root);
            File.Move(file + ".new", file);
            foreach (var old in List(root.Name).Skip(KeepPerPlace)) File.Delete(old.File);
            return info;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Earlier scans of one place, newest first. Damaged files are passed over.</summary>
    public List<SnapshotInfo> List(string root)
    {
        var found = new List<SnapshotInfo>();
        if (!Directory.Exists(_folder)) return found;
        foreach (string file in Directory.GetFiles(_folder, "*" + Extension))
        {
            try
            {
                using var stream = File.OpenRead(file);
                using var reader = new BinaryReader(stream);
                if (ReadInfo(reader, file) is { } info && info.Root.Equals(root, StringComparison.OrdinalIgnoreCase)) found.Add(info);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FormatException) { }
        }
        found.Sort((a, b) => b.Time.CompareTo(a.Time));
        return found;
    }

    /// <summary>Throws <see cref="InvalidDataException"/> when the file is damaged.</summary>
    public static SnapNode Load(SnapshotInfo info)
    {
        try
        {
            using var stream = File.OpenRead(info.File);
            using var head = new BinaryReader(stream);
            if (ReadInfo(head, info.File) is null) throw new InvalidDataException("Not a saved scan.");
            using var body = new BinaryReader(new GZipStream(stream, CompressionMode.Decompress));
            int count = body.ReadInt32();
            var way = new List<SnapNode>();
            for (int i = 0; i < count; i++)
            {
                int depth = body.Read7BitEncodedInt();
                var node = new SnapNode(body.ReadString(), body.ReadBoolean(), body.ReadInt64());
                if (depth > way.Count || depth == 0 != (i == 0)) throw new InvalidDataException("The saved scan is damaged.");
                way.RemoveRange(depth, way.Count - depth);
                if (depth > 0) way[^1].Children.Add(node);
                way.Add(node);
            }
            return way.Count > 0 ? way[0] : throw new InvalidDataException("The saved scan is empty.");
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("The saved scan is damaged.", e);
        }
    }

    /// <summary>Removes the app's own saved scans of one place.</summary>
    public void Forget(string root)
    {
        foreach (var info in List(root)) File.Delete(info.File);
    }

    private static void Write(Stream stream, SnapshotInfo info, SnapNode root)
    {
        var all = new List<(int Depth, SnapNode Node)>();
        var open = new Stack<(int, SnapNode)>();
        open.Push((0, root));
        while (open.TryPop(out var x))
        {
            all.Add(x);
            for (int i = x.Item2.Children.Count - 1; i >= 0; i--) open.Push((x.Item1 + 1, x.Item2.Children[i]));
        }

        using var head = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        head.Write(Mark);
        head.Write(info.Root);
        head.Write(info.Time.ToBinary());
        head.Write(info.Fast);
        head.Write(info.Allocated);
        head.Write(info.FileCount);
        head.Flush();
        using var body = new BinaryWriter(new GZipStream(stream, CompressionLevel.Fastest, leaveOpen: true));
        body.Write(all.Count);
        foreach (var (depth, node) in all)
        {
            body.Write7BitEncodedInt(depth);
            body.Write(node.Name);
            body.Write(node.IsFolder);
            body.Write(node.Allocated);
        }
    }

    private static SnapshotInfo? ReadInfo(BinaryReader r, string file) =>
        r.ReadString() != Mark ? null
        : new SnapshotInfo(file, r.ReadString(), DateTime.FromBinary(r.ReadInt64()), r.ReadBoolean(), r.ReadInt64(), r.ReadInt32());
}
