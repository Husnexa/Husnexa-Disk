using HusnexaDisk.Core;
using HusnexaDisk.Core.Scan;
using static HusnexaDisk.Tests.FakeNtfs;

namespace HusnexaDisk.Tests;

public class MftScannerTests
{
    private static readonly DateTime Day = new(2026, 5, 4, 10, 0, 0, DateTimeKind.Utc);

    private static DiskNode Scan(FakeNtfs disk) => new MftScanner(disk.Finish()).Scan(@"X:\", new ScanProgress(), default);
    private static DiskNode? Find(DiskNode root, string path)
    {
        DiskNode? n = root;
        foreach (string part in path.Split('\\')) n = n?.Children.FirstOrDefault(c => c.Name == part);
        return n;
    }

    private static byte[] Data(long size) => NonResident(0x80, size, (size + 4095) / 4096 * 4096, [(300, 2)]);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Builds_the_tree_from_a_fragmented_table(int piecesInContinuation)
    {
        var disk = new FakeNtfs { PiecesInContinuation = piecesInContinuation };
        disk.Add(30, true, Info(Day), Name(5, "Photos"));
        // number 90 lies in the last piece of the table, before its parent is known
        disk.Add(90, false, Info(Day), Name(30, "beach.jpg"), Data(10_000));
        disk.Add(40, false, Info(Day), Name(5, "note.txt"), Resident(0x80, new byte[100]));

        var root = Scan(disk);

        var beach = Find(root, @"Photos\beach.jpg")!;
        Assert.Equal((10_000, 12_288), (beach.Size, beach.Allocated));
        Assert.Equal(@"X:\Photos\beach.jpg", beach.FullPath);
        Assert.Equal(Day.ToLocalTime(), beach.ModifiedTime);
        Assert.Equal((100, 0), (Find(root, "note.txt")!.Size, Find(root, "note.txt")!.Allocated));
        Assert.Equal(12_288, Find(root, "Photos")!.Allocated);
        Assert.Equal(1, Find(root, "Photos")!.FileCount);
    }

    [Fact]
    public void Counts_a_hard_linked_file_once_and_ignores_short_names()
    {
        var disk = new FakeNtfs();
        disk.Add(30, true, Name(5, "A"));
        disk.Add(31, true, Name(5, "B"));
        disk.Add(40, false, Name(30, "long file name.bin"), Name(30, "LONGFI~1.BIN", 2), Name(31, "same.bin"), Data(4096));
        var root = Scan(disk);
        Assert.Single(Find(root, "A")!.Children);
        Assert.Equal(4096, Find(root, "A")!.Allocated + Find(root, "B")!.Allocated);
        Assert.Single(root.Files(), f => f.Has(NodeFlags.HardLink));
    }

    [Fact]
    public void Leaves_out_deleted_damaged_and_orphaned_records()
    {
        var disk = new FakeNtfs();
        disk.Put(30, 1, 0, 0, Name(5, "deleted.bin"), Data(4096));
        disk.Add(31, false, Name(5, "damaged.bin"), Data(4096));
        disk.Damage(31);
        disk.Add(32, true, Name(5, "Folder"));
        disk.Add(33, false, Name(32, "of an older folder.bin", parentSequence: 9), Data(4096));
        disk.Add(34, false, Name(40, "no parent.bin"), Data(4096));
        var root = Scan(disk);
        Assert.Equal(["$MFT"], root.Files().Select(f => f.Name));
    }

    [Fact]
    public void Uses_real_space_for_sparse_and_compressed_files()
    {
        var disk = new FakeNtfs();
        disk.Add(30, false, Name(5, "sparse.vhdx"), NonResident(0x80, 1L << 40, 1L << 40, [(300, 2)], reallyAllocated: 8192));
        // "Compact" Windows files: empty main part, content in a second stream
        disk.Add(31, false, Name(5, "compact.dll"), NonResident(0x80, 50_000, 53_248, [], reallyAllocated: 0),
            NonResident(0x80, 20_000, 20_480, [(300, 5)], stream: "WofCompressedData"));
        var root = Scan(disk);
        Assert.Equal((1L << 40, 8192), (Find(root, "sparse.vhdx")!.Size, Find(root, "sparse.vhdx")!.Allocated));
        Assert.Equal((50_000, 20_480), (Find(root, "compact.dll")!.Size, Find(root, "compact.dll")!.Allocated));
    }

    [Fact]
    public void A_damaged_size_counts_as_nothing()
    {
        var disk = new FakeNtfs();
        disk.Add(30, false, Name(5, "good.bin"), Data(8192));
        disk.Add(31, false, Name(5, "negative.bin"), NonResident(0x80, -5, long.MinValue, [(300, 2)]));
        disk.Add(32, false, Name(5, "endless.bin"), NonResident(0x80, long.MaxValue, long.MaxValue, [(300, 2)]));
        var root = Scan(disk);
        Assert.True(root.Size is > 0 and < 1 << 20 && root.Allocated is > 0 and < 1 << 20);
        Assert.Equal((0, 0), (Find(root, "endless.bin")!.Size, Find(root, "negative.bin")!.Allocated));
    }

    [Fact]
    public void Joins_a_file_that_continues_in_a_second_record()
    {
        var disk = new FakeNtfs();
        disk.Add(30, false, Info(Day));
        disk.Put(80, 1, 1, Ref(30), Name(5, "big.iso"), Data(8192));
        // later part of the same content: must not be counted again
        disk.Put(81, 1, 1, Ref(30), NonResident(0x80, 0, 0, [(310, 2)], firstVcn: 2));
        var file = Find(Scan(disk), "big.iso")!;
        Assert.Equal((8192, 8192), (file.Size, file.Allocated));
    }

    [Fact]
    public void Marks_junctions_and_cloud_files()
    {
        var disk = new FakeNtfs();
        byte[] Tag(uint t) => Resident(0xC0, BitConverter.GetBytes(t));
        disk.Add(30, true, Info(Day, 0x410), Name(5, "Junction"), Tag(0xA0000003));
        disk.Add(31, true, Info(Day, 0x410), Name(5, "OneDrive"), Tag(0x9000001A));
        disk.Add(32, false, Info(Day, 0x400420), Name(31, "online.mp4"), Tag(0x9000001A), NonResident(0x80, 5000, 8192, [], reallyAllocated: 0));
        disk.Add(33, false, Info(Day, 0x40020), Name(5, "msedge.dll"), NonResident(0x80, 5000, 8192, []));
        var root = Scan(disk);
        Assert.False(Find(root, "msedge.dll")!.Has(NodeFlags.CloudOnly)); // only has extended attributes
        Assert.True(Find(root, "Junction")!.Has(NodeFlags.Link));
        Assert.False(Find(root, "OneDrive")!.Has(NodeFlags.Link));
        Assert.True(Find(root, @"OneDrive\online.mp4")!.Has(NodeFlags.CloudOnly));
    }

    [Fact]
    public void Refuses_a_drive_that_is_not_ntfs() =>
        Assert.Throws<InvalidDataException>(() => new MftScanner(new Empty()));

    private sealed class Empty : IVolumeSource { public void Read(long offset, Span<byte> buffer) => buffer.Clear(); }
}
