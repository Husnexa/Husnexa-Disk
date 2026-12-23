using System.Text.Json;

namespace HusnexaDisk.Core.Space;

public sealed record DriveSpace(string Name, long Free, long Total);

public sealed record SpacePoint(DateOnly Day, long Free);

/// <summary>One number per drive and day, enough to say when a drive will be full at its present pace.</summary>
public sealed class SpaceHistory
{
    private const int KeepDays = 60, UseDays = 30;
    private readonly string _file;
    private Dictionary<string, List<SpacePoint>> _drives = [];

    public SpaceHistory(string? file = null)
    {
        _file = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Husnexa Disk", "space.json");
        try { if (File.Exists(_file)) _drives = JsonSerializer.Deserialize<Dictionary<string, List<SpacePoint>>>(File.ReadAllText(_file)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { /* starts again from today */ }
    }

    /// <summary>The built-in drives of this PC.</summary>
    public static List<DriveSpace> Now()
    {
        var list = new List<DriveSpace>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try { if (d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 0) list.Add(new(d.Name, d.AvailableFreeSpace, d.TotalSize)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* locked or just unplugged */ }
        }
        return list;
    }

    // The size is part of the name: another drive with the same letter starts its own list.
    private static string Key(DriveSpace d) => d.Name + d.Total;

    public void Record(IEnumerable<DriveSpace> drives, DateOnly today)
    {
        foreach (var d in drives)
        {
            if (!_drives.TryGetValue(Key(d), out var points)) _drives[Key(d)] = points = [];
            points.RemoveAll(p => p.Day >= today || p.Day < today.AddDays(-KeepDays));
            points.Add(new(today, d.Free));
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".new", JsonSerializer.Serialize(_drives));
            File.Move(_file + ".new", _file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* tomorrow again */ }
    }

    /// <summary>How much less is free than about a week ago; null when that is not known or under 1 GB.</summary>
    public (long Bytes, DateOnly Since)? Lost(DriveSpace drive, DateOnly today)
    {
        if (!_drives.TryGetValue(Key(drive), out var points)) return null;
        var before = points.Where(p => p.Day <= today.AddDays(-6) && p.Day >= today.AddDays(-UseDays)).MaxBy(p => p.Day);
        return before is not null && before.Free - drive.Free >= 1L << 30 ? (before.Free - drive.Free, before.Day) : null;
    }

    public int? DaysLeft(DriveSpace drive, DateOnly today) => _drives.TryGetValue(Key(drive), out var points) ? DaysLeft(points, drive.Free, today) : null;

    /// <summary>Under a tenth and under 20 GB: a tenth of a large drive is still plenty.</summary>
    public static bool IsNearlyFull(DriveSpace d) => d.Free < Math.Min(d.Total / 10, 20L << 30);

    /// <summary>
    /// null when it is too early to say, or when the drive is not filling up within three months. Counts from the last
    /// large clean-up and uses the middle of all slopes, so that one large download does not turn the answer around.
    /// </summary>
    internal static int? DaysLeft(IReadOnlyList<SpacePoint> all, long free, DateOnly today)
    {
        var points = all.Where(p => p.Day >= today.AddDays(-UseDays)).OrderBy(p => p.Day).ToList();
        int cleaned = points.Count - 1;
        while (cleaned > 0 && points[cleaned].Free - points[cleaned - 1].Free < 10L << 30) cleaned--;
        points.RemoveRange(0, Math.Max(0, cleaned));
        if (points.Count < 4 || points[^1].Day.DayNumber - points[0].Day.DayNumber < 7) return null;
        var slopes = new List<double>();
        for (int i = 0; i < points.Count; i++)
            for (int k = i + 1; k < points.Count; k++)
                if (points[k].Day != points[i].Day) slopes.Add((double)(points[i].Free - points[k].Free) / (points[k].Day.DayNumber - points[i].Day.DayNumber));
        slopes.Sort();
        double perDay = slopes[slopes.Count / 2];
        return perDay > 0 && free / perDay is <= 90 and var days ? (int)days : null;
    }
}
