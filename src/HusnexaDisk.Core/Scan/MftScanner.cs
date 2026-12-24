using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace HusnexaDisk.Core.Scan;

/// <summary>
/// Reads the NTFS master file table straight from the drive. The table has one record per file,
/// so the whole drive is known after one sequential read, without opening a single folder.
/// Nothing is ever written.
/// </summary>
public sealed class MftScanner
{
    private const int RootRecord = 5, BadClusterRecord = 8;
    private const ushort InUse = 1, IsDirectory = 2;

    private struct Rec
    {
        public long Size, Allocated, Modified;
        public uint Attributes, ReparseTag;
        public ushort Sequence, Flags;
    }

    private readonly record struct NameEntry(int Record, long ParentRef, string Name);
    private readonly record struct Extra(int BaseRecord, long Size, long Allocated, uint ReparseTag);
    private readonly record struct Run(long Vcn, long Lcn, long Clusters);

    private sealed class Chunk
    {
        public readonly List<NameEntry> Names = [];
        public readonly List<Extra> Extras = [];
    }

    private readonly IVolumeSource _volume;
    private readonly int _cluster, _recordSize, _sector;
    private readonly long _mftStart;
    private readonly List<Run> _runs = [];
    private long _mftLength;
    private const long Largest = 1L << 53; // 8 PB, more than NTFS can hold
    private readonly long _volumeSize = Largest;

    public MftScanner(IVolumeSource volume)
    {
        _volume = volume;
        var boot = new byte[4096];
        volume.Read(0, boot);
        if (!boot.AsSpan(3, 8).SequenceEqual("NTFS    "u8)) throw new InvalidDataException("This drive is not NTFS.");

        _sector = U16(boot, 0x0B);
        int perCluster = boot[0x0D];
        _cluster = _sector * (perCluster <= 0x80 ? perCluster : 1 << (256 - perCluster));
        int rec = (sbyte)boot[0x40];
        if (I64(boot, 0x28) is > 0 and var sectors && sectors < Largest / 4096) _volumeSize = sectors * _sector;
        _recordSize = rec > 0 ? rec * _cluster : 1 << -rec;
        _mftStart = I64(boot, 0x30) * _cluster;
        if (_mftStart < 0 || _sector is < 512 or > 4096 || _cluster < _sector || _recordSize is < 512 or > 65536)
            throw new InvalidDataException("The NTFS start sector has values this version does not know.");
        ReadMftLayout();
    }

    public DiskNode Scan(string rootName, ScanProgress progress, CancellationToken cancel)
    {
        int total = checked((int)(_mftLength / _recordSize));
        var records = new Rec[total];
        // A multiple of both sizes, so that neither a record nor a cluster is ever cut.
        int perChunk = Math.Max(4096, _cluster / _recordSize);
        int chunkCount = (total + perChunk - 1) / perChunk;
        var chunks = new Chunk[chunkCount];

        int parallel = Math.Clamp(Environment.ProcessorCount, 2, 8);
        using var slots = new SemaphoreSlim(parallel);
        var buffers = new System.Collections.Concurrent.ConcurrentBag<byte[]>();
        var tasks = new List<Task>(chunkCount);
        try
        {
            for (int c = 0; c < chunkCount; c++)
            {
                cancel.ThrowIfCancellationRequested();
                slots.Wait(cancel);
                if (!buffers.TryTake(out var buffer)) buffer = new byte[perChunk * _recordSize];
                int first = c * perChunk, count = Math.Min(perChunk, total - first), index = c;
                ReadMft((long)first * _recordSize, buffer, RoundUp(count * _recordSize));
                progress.Fraction = (double)(first + count) / total;
                tasks.Add(Task.Run(() =>
                {
                    try { chunks[index] = Parse(buffer, first, count, records, progress); }
                    finally { buffers.Add(buffer); slots.Release(); }
                }, CancellationToken.None));
            }
        }
        finally { Task.WaitAll([.. tasks], CancellationToken.None); }

        foreach (var chunk in chunks)
            foreach (var x in chunk.Extras)
            {
                if ((uint)x.BaseRecord >= (uint)total) continue;
                ref var r = ref records[x.BaseRecord];
                r.Size += x.Size;
                r.Allocated += x.Allocated;
                if (x.ReparseTag != 0) r.ReparseTag = x.ReparseTag;
            }
        cancel.ThrowIfCancellationRequested();
        return BuildTree(rootName, records, chunks);
    }

    // ---------- where the table is ----------

    private void ReadMftLayout()
    {
        int size = RoundUp(_recordSize);
        var buffer = new byte[size];
        _volume.Read(_mftStart, buffer);
        var record = buffer.AsSpan(0, _recordSize);
        if (!Repair(record)) throw new InvalidDataException("The first record of the file table is damaged.");

        byte[]? list = null;
        foreach (var a in new Attributes(record))
        {
            if (a.Type == 0x80 && a.NameLength == 0 && a.NonResident)
            {
                _mftLength = Math.Min(I64(a.Data, 0x30), I64(a.Data, 0x38));
                AddRuns(a.Data);
            }
            else if (a.Type == 0x20) list = ReadSmall(a.Data);
        }
        if (_runs.Count == 0 || _mftLength <= 0) throw new InvalidDataException("The file table could not be located.");

        // A very fragmented table continues in further records, named in the attribute list.
        if (list is not null)
        {
            var more = new SortedDictionary<long, long>();
            for (int p = 0; p + 26 <= list.Length;)
            {
                int length = U16(list, p + 4);
                if (length < 26) break;
                long vcn = I64(list, p + 8), target = I64(list, p + 16) & 0xFFFFFFFFFFFF;
                if (U32(list, p) == 0x80 && list[p + 6] == 0 && target != 0) more[vcn] = target;
                p += length;
            }
            foreach (long target in more.Values.Distinct())
            {
                long start = target * _recordSize, aligned = start / _cluster * _cluster;
                var b = new byte[RoundUp((int)(start - aligned) + _recordSize)];
                ReadMft(aligned, b, b.Length);
                var r = b.AsSpan((int)(start - aligned), _recordSize);
                if (!Repair(r)) throw new InvalidDataException("A continuation record of the file table is damaged.");
                foreach (var a in new Attributes(r))
                    if (a.Type == 0x80 && a.NameLength == 0 && a.NonResident) AddRuns(a.Data);
            }
        }
    }

    private byte[] ReadSmall(ReadOnlySpan<byte> attribute)
    {
        if (attribute[8] == 0) return attribute.Slice(U16(attribute, 0x14), (int)U32(attribute, 0x10)).ToArray();
        long length = I64(attribute, 0x30);
        if (length is <= 0 or > 16 * 1024 * 1024) throw new InvalidDataException("Unexpected attribute list size.");
        var data = new byte[RoundUp((int)length)];
        foreach (var run in Runs(attribute))
        {
            long at = run.Vcn * _cluster;
            if (at >= data.Length) break;
            int n = (int)Math.Min(run.Clusters * _cluster, data.Length - at);
            _volume.Read(run.Lcn * _cluster, data.AsSpan((int)at, n));
        }
        return data[..(int)length];
    }

    private void AddRuns(ReadOnlySpan<byte> attribute)
    {
        foreach (var run in Runs(attribute))
            if (!_runs.Exists(r => r.Vcn == run.Vcn)) _runs.Add(run);
        _runs.Sort((a, b) => a.Vcn.CompareTo(b.Vcn));
    }

    private static List<Run> Runs(ReadOnlySpan<byte> attribute)
    {
        var runs = new List<Run>();
        long vcn = I64(attribute, 0x10), lcn = 0;
        int p = U16(attribute, 0x20);
        while (p < attribute.Length && attribute[p] != 0)
        {
            int lengthBytes = attribute[p] & 15, offsetBytes = attribute[p] >> 4;
            p++;
            if (lengthBytes is 0 or > 8 || offsetBytes > 8 || p + lengthBytes + offsetBytes > attribute.Length) break;
            long clusters = Signed(attribute.Slice(p, lengthBytes));
            p += lengthBytes;
            if (offsetBytes > 0)
            {
                lcn += Signed(attribute.Slice(p, offsetBytes));
                runs.Add(new Run(vcn, lcn, clusters));
            }
            p += offsetBytes;
            vcn += clusters;
        }
        return runs;
    }

    private static long Signed(ReadOnlySpan<byte> bytes)
    {
        long v = (sbyte)bytes[^1];
        for (int i = bytes.Length - 2; i >= 0; i--) v = v << 8 | bytes[i];
        return v;
    }

    private void ReadMft(long position, byte[] buffer, int count)
    {
        int done = 0;
        foreach (var run in _runs)
        {
            if (done == count) return;
            long start = run.Vcn * _cluster, end = start + run.Clusters * _cluster, at = position + done;
            if (at < start || at >= end) continue;
            int n = (int)Math.Min(count - done, end - at);
            _volume.Read(run.Lcn * _cluster + (at - start), buffer.AsSpan(done, n));
            done += n;
        }
        if (done < count) throw new InvalidDataException("Part of the file table could not be located.");
    }

    private int RoundUp(int n) => (n + _cluster - 1) / _cluster * _cluster;

    // ---------- the records ----------

    /// <summary>Puts back the last two bytes of every 512-byte block, which NTFS swaps to detect torn writes.</summary>
    private static bool Repair(Span<byte> record)
    {
        if (!record[..4].SequenceEqual("FILE"u8)) return false;
        int offset = U16(record, 4), count = U16(record, 6);
        if (count < 1 || offset + count * 2 > record.Length || (count - 1) * 512 > record.Length) return false;
        ushort check = U16(record, offset);
        for (int i = 1; i < count; i++)
        {
            int end = i * 512 - 2;
            if (U16(record, end) != check) return false;
            record.Slice(offset + i * 2, 2).CopyTo(record[end..]);
        }
        return true;
    }

    /// <summary>A damaged record can claim any size. One that cannot be true counts as nothing.</summary>
    private static long Sane(long bytes, long most) => bytes >= 0 && bytes <= most ? bytes : 0;

    private Chunk Parse(byte[] buffer, int first, int count, Rec[] records, ScanProgress progress)
    {
        var chunk = new Chunk();
        long files = 0, bytes = 0;
        for (int i = 0; i < count; i++)
        {
            var span = buffer.AsSpan(i * _recordSize, _recordSize);
            if (!Repair(span)) continue;
            ushort flags = U16(span, 0x16);
            if ((flags & InUse) == 0) continue;

            int number = first + i;
            long baseRef = I64(span, 0x20) & 0xFFFFFFFFFFFF;
            int owner = baseRef == 0 ? number : (int)Math.Min(baseRef, int.MaxValue);
            long size = 0, allocated = 0, modified = 0;
            uint attributes = 0, tag = 0;

            foreach (var a in new Attributes(span))
            {
                switch (a.Type)
                {
                    case 0x10 when !a.NonResident && a.Value.Length >= 0x24:
                        modified = I64(a.Value, 0x08);
                        attributes = U32(a.Value, 0x20) & ~NtfsConstants.AttrExtended;
                        break;
                    case 0x30 when !a.NonResident && a.Value.Length >= 0x42:
                        int length = a.Value[0x40];
                        // Namespace 2 is only the old 8.3 name of the same entry.
                        if (a.Value[0x41] == 2 || 0x42 + length * 2 > a.Value.Length) break;
                        chunk.Names.Add(new NameEntry(owner, I64(a.Value, 0),
                            new string(MemoryMarshal.Cast<byte, char>(a.Value.Slice(0x42, length * 2)))));
                        break;
                    case 0x80 when !a.NonResident:
                        if (a.NameLength == 0) size += a.Value.Length;
                        break;
                    case 0x80 when I64(a.Data, 0x10) == 0:
                        if (a.NameLength == 0) size += Sane(I64(a.Data, 0x30), Largest);
                        bool holes = (U16(a.Data, 0x0C) & 0x8001) != 0 && a.Data.Length >= 0x48;
                        allocated += Sane(I64(a.Data, holes ? 0x40 : 0x28), _volumeSize);
                        break;
                    case 0xC0 when !a.NonResident && a.Value.Length >= 4:
                        tag = U32(a.Value, 0);
                        break;
                }
            }
            if (number == BadClusterRecord) size = allocated = 0; // its "size" is the whole drive

            if (baseRef != 0)
            {
                if (size != 0 || allocated != 0 || tag != 0) chunk.Extras.Add(new Extra(owner, size, allocated, tag));
            }
            else
            {
                records[number] = new Rec
                {
                    Size = size, Allocated = allocated, Modified = modified, Attributes = attributes,
                    ReparseTag = tag, Flags = flags, Sequence = U16(span, 0x10),
                };
                if ((flags & IsDirectory) == 0) files++;
            }
            bytes += allocated;
        }
        progress.Add(files, bytes);
        return chunk;
    }

    private static DiskNode BuildTree(string rootName, Rec[] records, Chunk[] chunks)
    {
        var folders = new DiskNode?[records.Length];
        var counted = new bool[records.Length];
        var childCount = new int[records.Length];
        folders[RootRecord] = new DiskNode { Name = rootName, Flags = NodeFlags.Folder };

        int ParentOf(in NameEntry e)
        {
            long parent = e.ParentRef & 0xFFFFFFFFFFFF;
            if (parent >= records.Length || (uint)e.Record >= (uint)records.Length || e.Record == RootRecord) return -1;
            ref var p = ref records[parent];
            bool valid = (p.Flags & (InUse | IsDirectory)) == (InUse | IsDirectory)
                && p.Sequence == (ushort)(e.ParentRef >> 48) && (records[e.Record].Flags & InUse) != 0;
            return valid ? (int)parent : -1;
        }

        var nodes = new List<(int Parent, DiskNode Node)>(records.Length);
        foreach (var chunk in chunks)
            foreach (var e in chunk.Names)
            {
                int parent = ParentOf(e);
                if (parent < 0) continue;
                ref var r = ref records[e.Record];
                bool isFolder = (r.Flags & IsDirectory) != 0;
                if (isFolder && folders[e.Record] is not null) continue;
                var node = new DiskNode
                {
                    Name = e.Name, Modified = r.Modified, FileId = e.Record,
                    Flags = NtfsConstants.FlagsFor(r.Attributes, r.ReparseTag, isFolder),
                };
                if (isFolder) folders[e.Record] = node;
                else
                {
                    node.Size = r.Size;
                    if (counted[e.Record]) node.Flags |= NodeFlags.HardLink;
                    else node.Allocated = r.Allocated;
                    counted[e.Record] = true;
                }
                nodes.Add((parent, node));
                childCount[parent]++;
            }

        foreach (var (parent, node) in nodes)
        {
            if (folders[parent] is not { } p) continue;
            if (p.Children.Length == 0) p.Children = new DiskNode[childCount[parent]];
            p.Children[--childCount[parent]] = node;
        }
        var root = folders[RootRecord]!;
        root.Total();
        return root;
    }

    // ---------- small helpers ----------

    private static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
    private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
    private static long I64(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadInt64LittleEndian(b[at..]);

    private readonly ref struct Attribute(ReadOnlySpan<byte> data)
    {
        public readonly ReadOnlySpan<byte> Data = data;
        public uint Type => U32(Data, 0);
        public bool NonResident => Data[8] != 0;
        public int NameLength => Data[9];
        public ReadOnlySpan<byte> Value
        {
            get
            {
                int offset = U16(Data, 0x14);
                long length = U32(Data, 0x10);
                return offset + length <= Data.Length ? Data.Slice(offset, (int)length) : default;
            }
        }
    }

    /// <summary>Walks the attributes of one record; stops at the end mark or at anything that does not fit.</summary>
    private ref struct Attributes(ReadOnlySpan<byte> record)
    {
        private readonly ReadOnlySpan<byte> _record = record;
        private int _next = U16(record, 0x14), _at;
        public readonly Attributes GetEnumerator() => this;
        public readonly Attribute Current => new(_record.Slice(_at, _next - _at));

        public bool MoveNext()
        {
            _at = _next;
            if (_at + 0x18 > _record.Length || U32(_record, _at) == 0xFFFFFFFF) return false;
            long length = U32(_record, _at + 4);
            if (length < 0x18 || _at + length > _record.Length) return false;
            if (_record[_at + 8] != 0 && length < 0x40) return false;
            _next = _at + (int)length;
            return true;
        }
    }
}
