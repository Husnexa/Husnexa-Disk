using System.Runtime.InteropServices;
using System.Text;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Scan;
using Microsoft.Win32;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Safety;

public sealed record MoveRequest(string Path, long Bytes, bool MustBeEmpty = false);

public sealed record MoveOutcome(string Path, long Bytes, string? BinPath, string? Problem, string? NewPath = null, bool Partial = false)
{
    /// <summary>All of it. When only a part is gone, this is false and Partial is true.</summary>
    public bool Moved => Problem is null;
}

/// <summary>
/// The normal way to remove something: into the Windows Recycle Bin. An item that Windows would
/// delete for good instead (too large, bin switched off, no bin on the drive) is left where it is.
/// The bin is also never filled past its limit, because Windows then deletes its oldest content for good.
/// </summary>
public sealed class RecycleBin(SafetyGuard guard)
{
    public Task<List<MoveOutcome>> MoveAsync(IReadOnlyList<MoveRequest> items, IProgress<int>? progress, CancellationToken cancel, Action<MoveOutcome>? note = null)
    {
        var done = new TaskCompletionSource<List<MoveOutcome>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(Move(items, progress, cancel, note)); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true, Name = "Recycle Bin" };
        thread.SetApartmentState(ApartmentState.STA); // the Windows shell asks for this
        thread.Start();
        return done.Task;
    }

    private List<MoveOutcome> Move(IReadOnlyList<MoveRequest> items, IProgress<int>? progress, CancellationToken cancel, Action<MoveOutcome>? note)
    {
        var results = new List<MoveOutcome>(items.Count);
        var room = new Dictionary<char, long>();
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (cancel.IsCancellationRequested) results.Add(new(item.Path, item.Bytes, null, T("Stopped before this item")));
            else { results.Add(MoveOne(item, room)); note?.Invoke(results[^1]); }
            progress?.Report(i + 1);
        }
        SHUpdateRecycleBinIcon();
        return results;
    }

    private MoveOutcome MoveOne(MoveRequest item, Dictionary<char, long> room)
    {
        MoveOutcome Fail(string why) => new(item.Path, item.Bytes, null, why);

        var answer = guard.Check(item.Path);
        if (answer.IsBlocked) return Fail(T("Protected: {0}", answer.Reason));
        if (item.MustBeEmpty && !EmptyFolders.IsStillEmpty(item.Path)) return Fail(T("There is something in it now"));

        char drive = char.ToUpperInvariant(item.Path[0]);
        if (!room.TryGetValue(drive, out long left)) room[drive] = left = FreeRoom(Capacity(drive), Used(drive));
        if (left < 0) return Fail(T("The Recycle Bin is switched off for this drive, so this could not be undone"));
        long bytes = MeasureNow(item.Path);
        if (bytes > left) return Fail(T("Not enough room in the Recycle Bin. Windows would delete older things in it for good"));

        var sink = new RecycleOnlySink();
        try
        {
            var iid = typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(item.Path, 0, ref iid, out var shellItem);
            var operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"))!)!;
            // Allow undo, no windows of its own, recycle instead of delete, stop at the first error.
            operation.SetOperationFlags(0x0040 | 0x0010 | 0x0004 | 0x0400 | 0x00080000 | 0x00100000);
            operation.Advise(sink);
            operation.DeleteItem(shellItem, 0);
            int hr = operation.PerformOperations();
            Marshal.FinalReleaseComObject(operation);
            Marshal.FinalReleaseComObject(shellItem);

            if (sink.Refused) return Fail(T("Windows would delete this for good, so it was left in place"));
            if (sink.Result < 0) return Fail(Explain(sink.Result));
            if (hr < 0) return Fail(Explain(hr));
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or InvalidCastException)
        {
            return Fail(Explain(e.HResult));
        }

        if (File.Exists(item.Path) || Directory.Exists(item.Path)) return Fail(T("Windows left this in place"));
        room[drive] = left - bytes;
        return new(item.Path, item.Bytes, sink.BinPath, null);
    }

    /// <summary>Real size now, not at scan time: the folder may have grown.</summary>
    private static long MeasureNow(string path)
    {
        path = FolderWalker.LongPath(path);
        try
        {
            if (File.Exists(path)) return new FileInfo(path).Length;
            var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return new DirectoryInfo(path).EnumerateFiles("*", all).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    internal static string Explain(int hr) => unchecked((uint)hr) switch
    {
        0x80270000 or 0x80004004 => T("Windows cancelled this item"),
        0x80070002 or 0x80070003 or 0x80270023 => T("No longer there"),
        0x80070020 or 0x80070021 or 0x80270027 or 0x80270028 => T("In use by another program"),
        0x80070005 or 0x80270021 or 0x80270022 => T("Windows does not allow this without administrator rights"),
        _ => T("Windows refused ({0})", $"0x{hr:X8}"),
    };

    /// <summary>How much the Recycle Bin of a drive may hold; 0 when it is off or missing.</summary>
    internal static long Capacity(char drive)
    {
        try
        {
            var info = new DriveInfo(drive.ToString());
            if (info.DriveType != DriveType.Fixed) return 0;
            var name = new StringBuilder(64);
            if (GetVolumeNameForVolumeMountPoint($@"{drive}:\", name, name.Capacity))
            {
                string volume = name.ToString();
                string id = volume[volume.IndexOf('{')..(volume.IndexOf('}') + 1)];
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + id);
                if (key?.GetValue("NukeOnDelete") is 1) return 0;
                if (key?.GetValue("MaxCapacity") is int megabytes) return (long)(uint)megabytes * 1024 * 1024;
            }
            // Not set up yet: stay below what Windows normally gives it.
            return info.TotalSize / 20;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { return 0; }
    }

    /// <summary>What still fits without pushing older things out; -1 when the drive has no working bin.</summary>
    internal static long FreeRoom(long capacity, long? used) =>
        capacity <= 0 ? -1 : used is { } u ? Math.Max(0, capacity - u) : 0;

    /// <summary>null when Windows does not say, which counts as full.</summary>
    private static long? Used(char drive)
    {
        var info = new BinInfo { Size = Marshal.SizeOf<BinInfo>() };
        return SHQueryRecycleBin($@"{drive}:\", ref info) == 0 ? info.Bytes : null;
    }

    public static (long Bytes, long Items) Contents()
    {
        var info = new BinInfo { Size = Marshal.SizeOf<BinInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.Bytes, info.Items) : (0, 0);
    }

    /// <summary>Empties the bin for good. Windows shows its own question first.</summary>
    public static void EmptyWithWindowsQuestion(nint window) => SHEmptyRecycleBin(window, null, 0);

    /// <summary>Moves one item back to where it was. Never writes over something that is there now.</summary>
    public string? Restore(string binPath, string originalPath)
    {
        if (!IsBinPath(binPath)) return T("This entry does not point into the Recycle Bin");
        var answer = guard.CheckName(originalPath);
        if (answer.IsBlocked) return T("Protected: {0}", answer.Reason);
        if (File.Exists(originalPath) || Directory.Exists(originalPath)) return T("Something with this name is there again");
        bool folder = Directory.Exists(binPath);
        if (!folder && !File.Exists(binPath)) return T("No longer in the Recycle Bin");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(originalPath)!);
            if (folder) Directory.Move(binPath, originalPath);
            else File.Move(binPath, originalPath);
            // $Rxxxx holds the content, $Ixxxx the note about where it came from.
            string note = Path.Combine(Path.GetDirectoryName(binPath)!, "$I" + Path.GetFileName(binPath)[2..]);
            try { File.Delete(note); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a leftover note */ }
            SHUpdateRecycleBinIcon();
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }

    internal static bool IsBinPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path != Path.GetFullPath(path)) return false;
        string[] parts = path.Split('\\');
        return parts.Length == 4 && parts[1].Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
            && parts[2].StartsWith("S-1-", StringComparison.Ordinal) && parts[3].StartsWith("$R", StringComparison.OrdinalIgnoreCase);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BinInfo { public int Size; public long Bytes, Items; }

    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, ref Guid iid, out IShellItem item);
    [DllImport("shell32", EntryPoint = "SHQueryRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref BinInfo info);
    [DllImport("shell32", EntryPoint = "SHEmptyRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(nint window, string? root, uint flags);
    [DllImport("shell32")]
    private static extern int SHUpdateRecycleBinIcon();
    [DllImport("kernel32", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mount, StringBuilder name, int size);
}
