using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Scan;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Safety;

/// <summary>
/// Deletes for good, only after the user chose it and confirmed a second time. The same places are off
/// limits as for the Recycle Bin, and a link inside a folder is removed without touching where it leads.
/// </summary>
public sealed class PermanentDelete(SafetyGuard guard)
{
    public Task<List<MoveOutcome>> DeleteAsync(IReadOnlyList<MoveRequest> items, IProgress<int>? progress, CancellationToken cancel) => Task.Run(() =>
    {
        var results = new List<MoveOutcome>(items.Count);
        foreach (var item in items)
        {
            bool some = false;
            string? problem = cancel.IsCancellationRequested ? T("Stopped before this item") 
                : item.MustBeEmpty && !EmptyFolders.IsStillEmpty(item.Path) ? T("There is something in it now") : DeleteOne(item.Path, cancel, out some);
            results.Add(new(item.Path, item.Bytes, null, problem, null, problem is not null && some));
            progress?.Report(results.Count);
        }
        return results;
    });

    private string? DeleteOne(string path, CancellationToken cancel, out bool partly)
    {
        partly = false;
        var answer = guard.Check(path);
        if (answer.IsBlocked) return T("Protected: {0}", answer.Reason);

        // From here on names count exactly as they are. Without this, Windows takes "a." for its neighbour "a".
        path = FolderWalker.LongPath(path);
        string? problem = null;
        bool some = false;
        void Try(FileSystemInfo entry)
        {
            try
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReadOnly)) entry.Attributes &= ~FileAttributes.ReadOnly;
                entry.Delete(); // a folder must be empty by now; a link goes alone
                some = true;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { /* already gone */ }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem ??= RecycleBin.Explain(e.HResult); }
        }

        if (File.Exists(path)) Try(new FileInfo(path));
        else
        {
            var folders = new List<DirectoryInfo> { new(path) }; // parents before children
            for (int i = 0; i < folders.Count; i++)
            {
                if (cancel.IsCancellationRequested) break;
                try
                {
                    foreach (var entry in folders[i].EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                    {
                        if (cancel.IsCancellationRequested) break;
                        if (entry is DirectoryInfo d && d.LinkTarget is null) folders.Add(d);
                        else Try(entry);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem ??= RecycleBin.Explain(e.HResult); }
            }
            if (cancel.IsCancellationRequested) problem = T("Stopped before this item was finished");
            // After a problem the folders above it are not empty; their message would hide the real reason.
            for (int i = folders.Count - 1; i >= 0; i--)
                if (problem is null || IsEmpty(folders[i])) Try(folders[i]);
        }
        if (problem is null && (File.Exists(path) || Directory.Exists(path))) problem = T("Windows left this in place");
        partly = some;
        return problem is not null && some ? T("Only a part was deleted: {0}", problem) : problem;
    }

    private static bool IsEmpty(DirectoryInfo folder)
    {
        try { return !folder.EnumerateFileSystemInfos().Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
