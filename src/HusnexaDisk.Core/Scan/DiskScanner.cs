using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace HusnexaDisk.Core.Scan;

public static class DiskScanner
{
    public static bool IsAdministrator { get; } = CheckAdministrator();

    /// <summary>
    /// Scans a drive ("C:\") or a folder. A whole NTFS drive is read through its file table when the app
    /// runs as administrator; everything else, and any trouble with the table, goes folder by folder.
    /// </summary>
    public static ScanResult Scan(string path, ScanProgress progress, CancellationToken cancel, bool allowFast = true)
    {
        var clock = Stopwatch.StartNew();
        path = Path.GetFullPath(path);
        string? problem = null;

        if (allowFast && IsAdministrator && IsWholeNtfsDrive(path))
        {
            try
            {
                progress.Where = path;
                using var volume = new RawVolume(path[0]);
                var fast = new MftScanner(volume).Scan(path, progress, cancel);
                return new ScanResult(fast, true, clock.Elapsed, 0, null);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or Win32Exception
                or UnauthorizedAccessException or OverflowException or AggregateException)
            {
                problem = e.Message;
                progress.Reset();
            }
        }

        var root = FolderWalker.Scan(path, progress, cancel);
        return new ScanResult(root, false, clock.Elapsed, CountUnreadable(root), problem);
    }

    private static bool IsWholeNtfsDrive(string path)
    {
        try { return path.Length == 3 && new DriveInfo(path).DriveFormat == "NTFS"; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    private static int CountUnreadable(DiskNode root) => root.FoldersFromTop().Count(f => f.Has(NodeFlags.Unreadable));

    private static bool CheckAdministrator()
    {
        using var me = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
