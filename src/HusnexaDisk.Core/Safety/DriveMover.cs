using System.Runtime.InteropServices;
using HusnexaDisk.Core.Scan;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Safety;

/// <summary>
/// Moves files and folders to another drive: everything is copied, the copy is read back and compared, and only
/// then the original is deleted. When anything goes wrong before that, the copy is taken away and the original stays.
/// </summary>
public sealed class DriveMover(SafetyGuard guard)
{
    private const long Reserve = 100L << 20; // a drive is never filled to the last byte
    private const FileAttributes OnlyOnline = FileAttributes.Offline | (FileAttributes)0x00400000 | (FileAttributes)0x00040000;

    /// <summary>For tests: runs between the comparison and the removal of the original.</summary>
    internal Action? BeforeDelete;

    /// <summary>null when the items can be moved to this folder, otherwise the reason.</summary>
    public string? Problem(string target, IReadOnlyList<MoveRequest> items)
    {
        string root = Path.GetPathRoot(target) ?? "";
        if (items.Any(i => root.Equals(Path.GetPathRoot(i.Path), StringComparison.OrdinalIgnoreCase)))
            return T("This folder is on the same drive, so no space would come free. Choose a folder on another drive.");
        try
        {
            if (!guard.CheckName(target).ContentMayGo || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable))
                return T("Files cannot be moved to this place. Choose a normal folder on another drive.");
            return NoRoom(root, items.Sum(i => i.Bytes));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return e.Message; }
    }

    private static string? NoRoom(string root, long bytes)
    {
        long free = new DriveInfo(root).AvailableFreeSpace;
        return bytes + Reserve > free ? T("Not enough room there: {0} needed, {1} free.", Format.Bytes(bytes), Format.Bytes(free)) : null;
    }

    /// <param name="progress">From 0 to 1.</param>
    /// <param name="note">Told as soon as a copy is complete, before its original goes.</param>
    public Task<List<MoveOutcome>> MoveAsync(IReadOnlyList<MoveRequest> items, string target, IProgress<double>? progress, CancellationToken cancel, Action<MoveOutcome>? note = null) => Task.Run(() =>
    {
        var results = new List<MoveOutcome>(items.Count);
        double all = Math.Max(1, items.Sum(i => (double)i.Bytes)), before = 0;
        foreach (var item in items)
        {
            string? problem = null, place = null;
            bool copied = false;
            if (cancel.IsCancellationRequested) problem = T("Stopped before this item");
            else if (guard.CheckName(item.Path).Verdict == Verdict.Careful) problem = T("An app looks for it here, so it stays");
            else
            {
                double start = before;
                place = FreeName(target, Path.GetFileName(Path.TrimEndingDirectorySeparator(item.Path)));
                problem = MoveOne(item.Path, place, f => progress?.Report((start + f * item.Bytes) / all), cancel, out copied,
                    () => note?.Invoke(new(item.Path, item.Bytes, null, null, place)));
            }
            results.Add(new(item.Path, item.Bytes, null, problem, copied ? place : null, copied && problem is not null));
            before += item.Bytes;
            progress?.Report(before / all);
        }
        return results;
    });

    /// <summary>For Undo: back to exactly where it was. Never writes over something that is there now.</summary>
    public string? MoveBack(string from, string originalPath, Action<double>? progress, CancellationToken cancel)
    {
        var answer = guard.CheckName(originalPath);
        if (answer.IsBlocked) return T("Protected: {0}", answer.Reason);
        return MoveOne(from, originalPath, progress ?? (_ => { }), cancel, out _);
    }

    private static string FreeName(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        for (int n = 2; File.Exists(path) || Directory.Exists(path); n++)
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
        return path;
    }

    private sealed record Source(FileInfo File, string Copy, long Length, DateTime Written);

    private string? MoveOne(string path, string destination, Action<double> progress, CancellationToken cancel, out bool copied, Action? note = null)
    {
        copied = false;
        var answer = guard.Check(path);
        if (answer.IsBlocked) return T("Protected: {0}", answer.Reason);
        if (File.Exists(destination) || Directory.Exists(destination)) return T("Something with this name is there again");

        // From here on names count exactly as they are. Without this, Windows takes "a." for its neighbour "a".
        string root = Path.GetPathRoot(destination)!, shown = Path.GetDirectoryName(destination)!;
        path = FolderWalker.LongPath(path);
        destination = FolderWalker.LongPath(destination);
        var files = new List<Source>();
        var folders = new List<(DirectoryInfo From, string To)>(); // parents before children
        var madeFiles = new List<string>();
        var madeFolders = new List<string>();
        string? problem = null;
        try
        {
            problem = List(path, destination, files, folders);
            long all = files.Sum(f => f.Length);
            problem ??= NoRoom(root, all);
            if (problem is null)
            {
                MakeFolder(Path.GetDirectoryName(destination)!, madeFolders);
                foreach (var (_, to) in folders) MakeFolder(to, madeFolders);
                long done = 0;
                foreach (var f in files)
                {
                    CopyOne(f, done, n => progress(all == 0 ? 0 : n / (2.0 * all)), madeFiles, cancel);
                    done += f.Length;
                }
                done = 0;
                foreach (var f in files)
                {
                    long start = done;
                    if (!Same(f, n => progress(all == 0 ? 1 : 0.5 + (start + n) / (2.0 * all)), cancel)) { problem = T("The copy was not the same as the original"); break; }
                    done += f.Length;
                }
            }
            if (problem is null)
            {
                BeforeDelete?.Invoke();
                cancel.ThrowIfCancellationRequested();
                if (Changed(path, files, folders)) problem = T("It changed while it was being copied");
                else problem = CannotDelete([.. files.Select(f => f.File.FullName), .. folders.Select(f => f.From.FullName)]);
            }
        }
        catch (OperationCanceledException) { problem = T("Stopped before this item was finished"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = RecycleBin.Explain(e.HResult); }

        if (problem is not null)
        {
            TakeAway(madeFiles, madeFolders);
            return problem;
        }

        // From here on the copy is complete and stays, whatever happens to the original.
        copied = true;
        note?.Invoke();
        foreach (var (from, to) in Enumerable.Reverse(folders)) KeepDates(from, to);
        foreach (var f in files) problem = Delete(f.File) ?? problem;
        foreach (var (from, _) in Enumerable.Reverse(folders)) if (problem is null) problem = Delete(from);
        return problem is null ? null : T("The copy in {0} is complete, but a part of the original stayed: {1}", Ltr(shown), problem);
    }

    private static string? List(string path, string destination, List<Source> files, List<(DirectoryInfo, string)> folders)
    {
        var first = new FileInfo(path);
        if (first.Exists) return AddFile(first, destination);
        folders.Add((new DirectoryInfo(path), destination));
        for (int i = 0; i < folders.Count; i++)
        {
            var (folder, to) = folders[i];
            foreach (var entry in folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            {
                if (entry.LinkTarget is not null) return T("It contains a link to another place");
                string copy = Path.Combine(to, entry.Name);
                if (entry is DirectoryInfo d) folders.Add((d, copy));
                else if (AddFile((FileInfo)entry, copy) is { } problem) return problem;
            }
        }
        return null;

        string? AddFile(FileInfo f, string copy)
        {
            if ((f.Attributes & OnlyOnline) != 0) return T("It is only in the cloud, not on this PC");
            files.Add(new(f, copy, f.Length, f.LastWriteTimeUtc));
            return null;
        }
    }

    private static void MakeFolder(string path, List<string> made)
    {
        if (Directory.Exists(path)) return;
        if (Path.GetDirectoryName(path) is { } parent) MakeFolder(parent, made);
        Directory.CreateDirectory(path);
        made.Add(path);
    }

    private static void CopyOne(Source f, long before, Action<long> progress, List<string> made, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (File.Exists(f.Copy)) throw new IOException("", unchecked((int)0x80070050)); // not ours: never written over, never taken away
        made.Add(f.Copy);
        ProgressRoutine routine = (_, copied, _, _, _, _, _, _, _) => { progress(before + copied); return cancel.IsCancellationRequested ? 1 : 0; };
        int stop = 0;
        bool ok = CopyFileEx(FolderWalker.LongPath(f.File.FullName), FolderWalker.LongPath(f.Copy), routine, 0, ref stop, 1 /* fail if it exists */);
        int error = Marshal.GetLastWin32Error();
        GC.KeepAlive(routine);
        if (!ok && error is (80 or 183)) made.Remove(f.Copy); // appeared just now, so it is not ours
        cancel.ThrowIfCancellationRequested();
        if (!ok) throw new IOException("", unchecked((int)0x80070000) | error);
    }

    private static bool Same(Source f, Action<long> progress, CancellationToken cancel)
    {
        // Written through to the drive first: a copy that only exists in memory proves nothing.
        var attributes = File.GetAttributes(f.Copy);
        if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(f.Copy, attributes & ~FileAttributes.ReadOnly);
        try { using var flush = new FileStream(f.Copy, FileMode.Open, FileAccess.Write, FileShare.Read); flush.Flush(true); }
        finally { if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(f.Copy, attributes); }
        using var a = Open(f.File.FullName);
        using var b = Open(f.Copy);
        if (a.Length != f.Length || b.Length != f.Length) return false;
        byte[] left = new byte[1 << 20], right = new byte[1 << 20];
        for (long done = 0; ;)
        {
            cancel.ThrowIfCancellationRequested();
            int n = a.ReadAtLeast(left, left.Length, false);
            if (b.ReadAtLeast(right, right.Length, false) != n || !left.AsSpan(0, n).SequenceEqual(right.AsSpan(0, n))) return false;
            if (n == 0) return true;
            progress(done += n);
        }
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);

    /// <summary>Anything new, gone or written to since the list was made?</summary>
    private static bool Changed(string path, List<Source> files, List<(DirectoryInfo From, string To)> folders)
    {
        var filesNow = new List<Source>();
        var foldersNow = new List<(DirectoryInfo, string)>();
        if (List(path, "", filesNow, foldersNow) is not null || filesNow.Count != files.Count || foldersNow.Count != folders.Count) return true;
        var before = files.ToDictionary(f => f.File.FullName, StringComparer.Ordinal);
        return filesNow.Exists(f => !before.TryGetValue(f.File.FullName, out var b) || b.Length != f.Length || b.Written != f.Written);
    }

    /// <summary>Only what this move made itself. A folder that holds something else is not empty and stays.</summary>
    private static void TakeAway(List<string> files, List<string> folders)
    {
        foreach (string f in files) Delete(new FileInfo(f));
        foreach (string d in Enumerable.Reverse(folders)) Delete(new DirectoryInfo(d));
    }

    private static string? Delete(FileSystemInfo entry)
    {
        try
        {
            entry.Refresh();
            if (!entry.Exists) return null;
            if (entry.Attributes.HasFlag(FileAttributes.ReadOnly)) entry.Attributes &= ~FileAttributes.ReadOnly;
            entry.Delete(); // a folder has to be empty by now
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return RecycleBin.Explain(e.HResult); }
    }

    /// <summary>
    /// Asked before the first original goes: all of it or nothing. A file that a program holds open would
    /// otherwise leave half of a folder here.
    /// </summary>
    private static string? CannotDelete(List<string> paths)
    {
        foreach (string path in paths)
            for (int tries = 0; ; tries++)
            {
                using var handle = FolderWalker.CreateFile(FolderWalker.LongPath(path), 0x00010000 /* delete */, 7, 0, 3, 0x02200000 /* folders too, links as they are */, 0);
                if (!handle.IsInvalid) break;
                int error = Marshal.GetLastWin32Error();
                if (tries == 4) return RecycleBin.Explain(unchecked((int)0x80070000) | error);
                Thread.Sleep(100); // a virus scanner looks at a file only for a moment
            }
        return null;
    }

    private static void KeepDates(DirectoryInfo from, string to)
    {
        try { Directory.SetCreationTimeUtc(to, from.CreationTimeUtc); Directory.SetLastWriteTimeUtc(to, from.LastWriteTimeUtc); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only the date of a folder */ }
    }

    private delegate int ProgressRoutine(long total, long copied, long streamSize, long streamCopied, uint stream, uint reason, nint source, nint target, nint data);

    [DllImport("kernel32", EntryPoint = "CopyFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CopyFileEx(string from, string to, ProgressRoutine progress, nint data, ref int cancel, uint flags);
}
