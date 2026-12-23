using System.Buffers.Binary;
using System.Text;
using HusnexaDisk.Core.Scan;

namespace HusnexaDisk.Tests;

/// <summary>Writes a tiny NTFS volume, byte by byte, so the fast scan can be tested without administrator rights.</summary>
public sealed class FakeNtfs : IVolumeSource
{
    public const int Cluster = 4096, Record = 1024, PerCluster = Cluster / Record;
    private readonly byte[] _disk = new byte[400 * Cluster];
    private readonly Dictionary<int, byte[]> _records = [];

    /// <summary>Pieces of the file table: (first cluster on disk, number of clusters).</summary>
    public (int Lcn, int Count)[] MftPieces = [(4, 8), (100, 8), (50, 8)];
    /// <summary>Pieces described in a continuation record instead of record 0.</summary>
    public int PiecesInContinuation = 0;
    public const int ContinuationRecord = 15;

    public void Read(long offset, Span<byte> buffer)
    {
        Assert.Equal(0, offset % 512);
        Assert.Equal(0, buffer.Length % 512);
        _disk.AsSpan((int)offset, buffer.Length).CopyTo(buffer);
    }

    public static long Ref(int record, ushort sequence = 1) => (long)sequence << 48 | (uint)record;

    public void Add(int number, bool folder, params byte[][] attributes) => Put(number, 1, folder ? 3 : 1, 0, attributes);

    public void Put(int number, ushort sequence, int flags, long baseRef, params byte[][] attributes)
    {
        var r = new byte[Record];
        "FILE"u8.CopyTo(r);
        U16(r, 4, 0x30); U16(r, 6, 3);
        U16(r, 0x10, sequence); U16(r, 0x14, 0x38); U16(r, 0x16, (ushort)flags);
        BinaryPrimitives.WriteInt64LittleEndian(r.AsSpan(0x20), baseRef);
        int at = 0x38;
        foreach (var a in attributes) { a.CopyTo(r, at); at += a.Length; }
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(at), 0xFFFFFFFF);
        // swap the block ends the way NTFS does
        U16(r, 0x30, 0x0707);
        for (int i = 1; i <= 2; i++) { r.AsSpan(i * 512 - 2, 2).CopyTo(r.AsSpan(0x30 + i * 2)); U16(r, i * 512 - 2, 0x0707); }
        _records[number] = r;
    }

    public void Damage(int number) => _records[number][510] ^= 0xFF;

    public FakeNtfs Finish()
    {
        var boot = _disk.AsSpan();
        "NTFS    "u8.CopyTo(boot[3..]);
        U16(_disk, 0x0B, 512); _disk[0x0D] = 8;
        BinaryPrimitives.WriteInt64LittleEndian(boot[0x30..], MftPieces[0].Lcn);
        _disk[0x40] = unchecked((byte)-10);

        long bytes = MftPieces.Sum(p => (long)p.Count) * Cluster;
        int inFirst = MftPieces.Length - PiecesInContinuation;
        var data = NonResident(0x80, bytes, bytes, MftPieces[..inFirst], 0);
        if (PiecesInContinuation == 0) Add(0, false, Name(5, "$MFT"), data);
        else
        {
            int vcn = MftPieces[..inFirst].Sum(p => p.Count);
            byte[] Entry(long firstVcn, int record)
            {
                var e = new byte[32];
                U16(e, 0, 0x80); U16(e, 4, 32); e[7] = 26;
                BinaryPrimitives.WriteInt64LittleEndian(e.AsSpan(8), firstVcn);
                BinaryPrimitives.WriteInt64LittleEndian(e.AsSpan(16), Ref(record));
                return e;
            }
            Add(0, false, Resident(0x20, [.. Entry(0, 0), .. Entry(vcn, ContinuationRecord)]), Name(5, "$MFT"), data);
            Put(ContinuationRecord, 1, 1, Ref(0), NonResident(0x80, bytes, bytes, MftPieces[inFirst..], vcn));
        }
        Add(5, true, Name(5, "."));

        foreach (var (number, record) in _records)
        {
            int cluster = number / PerCluster;
            foreach (var (lcn, count) in MftPieces)
            {
                if (cluster < count) { record.CopyTo(_disk, (lcn + cluster) * Cluster + number % PerCluster * Record); break; }
                cluster -= count;
            }
        }
        return this;
    }

    // ---------- attributes ----------

    public static byte[] Resident(int type, byte[] value, string stream = "")
    {
        int offset = 0x18 + stream.Length * 2;
        offset = (offset + 7) & ~7;
        var a = new byte[(offset + value.Length + 7) & ~7];
        U16(a, 0, (ushort)type); U16(a, 4, (ushort)a.Length);
        a[9] = (byte)stream.Length; U16(a, 0x0A, 0x18);
        U16(a, 0x10, (ushort)value.Length); U16(a, 0x14, (ushort)offset);
        Encoding.Unicode.GetBytes(stream).CopyTo(a, 0x18);
        value.CopyTo(a, offset);
        return a;
    }

    public static byte[] Info(DateTime modified, uint attributes = 0x20)
    {
        var v = new byte[0x30];
        BinaryPrimitives.WriteInt64LittleEndian(v.AsSpan(8), modified.ToFileTimeUtc());
        BinaryPrimitives.WriteUInt32LittleEndian(v.AsSpan(0x20), attributes);
        return Resident(0x10, v);
    }

    public static byte[] Name(int parent, string name, byte space = 1, ushort parentSequence = 1)
    {
        var v = new byte[0x42 + name.Length * 2];
        BinaryPrimitives.WriteInt64LittleEndian(v, Ref(parent, parentSequence));
        v[0x40] = (byte)name.Length; v[0x41] = space;
        Encoding.Unicode.GetBytes(name).CopyTo(v, 0x42);
        return Resident(0x30, v);
    }

    public static byte[] NonResident(int type, long size, long allocated, (int Lcn, int Count)[] pieces, long firstVcn = 0,
        string stream = "", long? reallyAllocated = null)
    {
        int runs = ((reallyAllocated is null ? 0x40 : 0x48) + stream.Length * 2 + 7) & ~7;
        var a = new byte[runs + pieces.Length * 7 + 8 & ~7];
        U16(a, 0, (ushort)type); U16(a, 4, (ushort)a.Length); a[8] = 1; a[9] = (byte)stream.Length;
        U16(a, 0x20, (ushort)runs);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x10), firstVcn);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x28), allocated);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x30), size);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x38), size);
        if (reallyAllocated is { } real)
        {
            U16(a, 0x0C, 0x8000);
            BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x40), real);
        }
        int p = runs, last = 0;
        foreach (var (lcn, count) in pieces)
        {
            a[p] = 0x42; U16(a, p + 1, (ushort)count);
            BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(p + 3), lcn - last);
            last = lcn; p += 7;
        }
        return a;
    }

    private static void U16(byte[] b, int at, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), v);
}
