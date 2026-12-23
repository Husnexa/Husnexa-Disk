namespace HusnexaDisk.Core.Scan;

/// <summary>Live counters. The scanner writes, the window reads them on a timer.</summary>
public sealed class ScanProgress
{
    private long _files, _bytes;
    private volatile string _where = "";
    private double _fraction = double.NaN;

    public long Files => Interlocked.Read(ref _files);
    public long Bytes => Interlocked.Read(ref _bytes);
    public string Where { get => _where; set => _where = value; }

    /// <summary>0 to 1 when the total is known (fast scan), otherwise NaN.</summary>
    public double Fraction
    {
        get => Volatile.Read(ref _fraction);
        set => Volatile.Write(ref _fraction, value);
    }

    public void Reset()
    {
        Interlocked.Exchange(ref _files, 0);
        Interlocked.Exchange(ref _bytes, 0);
        Fraction = double.NaN;
    }

    public void Add(long files, long bytes)
    {
        Interlocked.Add(ref _files, files);
        Interlocked.Add(ref _bytes, bytes);
    }
}

public sealed record ScanResult(DiskNode Root, bool Fast, TimeSpan Elapsed, int UnreadableFolders, string? FastScanProblem);
