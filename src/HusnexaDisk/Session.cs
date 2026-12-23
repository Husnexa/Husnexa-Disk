using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Changes;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Explain;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;
using HusnexaDisk.Core.Space;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk;

/// <summary>What the pages share: the last scan, the safety rules, the Recycle Bin and the undo list.</summary>
public sealed class Session(UndoLog? log = null, SnapshotStore? store = null, SpaceHistory? space = null)
{
    public SafetyGuard Guard { get; } = new();
    public SpaceHistory Space { get; } = space ?? new SpaceHistory();
    public UndoLog Log { get; } = log ?? new UndoLog();
    public RecycleBin Bin => _bin ??= new RecycleBin(Guard);
    private RecycleBin? _bin;

    public ScanResult? Scan { get; private set; }
    public event Action? ScanChanged;
    /// <summary>Items were moved or put back.</summary>
    public event Action<string, UndoEntry?>? Moved;

    /// <summary>Earlier scans, for the comparison.</summary>
    public SnapshotStore Store { get; } = store ?? new SnapshotStore();
    public SnapNode? Sizes { get; private set; }
    /// <summary>Finishes when the current scan is on the disk; its result is null when that did not work.</summary>
    public Task<SnapshotInfo?> Saved { get; private set; } = Task.FromResult<SnapshotInfo?>(null);

    /// <summary>For a window that takes over from another one, after a change of the language.</summary>
    public void ChangeWindow(Action open)
    {
        ScanChanged = null;
        Moved = null;
        Go = null;
        CompareWith = null;
        JunkFound = null;
        JunkSearch?.Cancel();
        JunkKnown = null; // its texts are in the language of before
        open();
        if (Scan is not null) ScanChanged?.Invoke();
    }

    public Core.Update.Updater Updater { get; init; } = new(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Husnexa Disk"), UpdateBar.Now);
    /// <summary>A newer version that waits for the user's click.</summary>
    public Core.Update.NewVersion? Found { get; set; }

    /// <summary>A page sends the user to the place where something can be done.</summary>
    public event Action<Help>? Go;
    public void GoTo(Help place) { if (place == Help.WindowsStorage) OpenWindowsStorage(); else Go?.Invoke(place); }

    /// <summary>Another list for the sample pictures, so that they never show this PC.</summary>
    internal Func<CancellationToken, List<JunkGroup>>? SampleJunk { get; set; }
    public List<JunkGroup> FindJunk(CancellationToken cancel) => SampleJunk is { } sample ? sample(cancel) : new JunkFinder(Guard).Find(cancel);

    /// <summary>What the search after a scan found: until something is moved, and not for long, because files change.</summary>
    public List<JunkGroup>? JunkKnown
    {
        get => DateTime.UtcNow - _junkTime < TimeSpan.FromMinutes(10) ? _junk : null;
        set { _junk = value; _junkTime = DateTime.UtcNow; }
    }
    /// <summary>The search after a scan. It stops when its result would be out of date before it is there.</summary>
    internal CancellationTokenSource? JunkSearch { get; set; }
    private List<JunkGroup>? _junk;
    private DateTime _junkTime;

    /// <summary>The Clean up tab, with what was already found if that is still fresh.</summary>
    public event Action? JunkFound;
    public void ShowJunk() => JunkFound?.Invoke();

    /// <summary>The Changes tab with one of the earlier scans.</summary>
    public event Action<SnapshotInfo>? CompareWith;
    public void ShowChanges(SnapshotInfo since) => CompareWith?.Invoke(since);

    /// <summary>What came on top since a scan of another day, or null.</summary>
    public async Task<Growth?> FindGrowth()
    {
        if (this is not { Scan: { } scan, Sizes: { } now }) return null;
        await Saved;
        return await Task.Run(() =>
        {
            try { return Growth.Choose(Store.List(scan.Root.Name), scan.Fast, DateTime.Now) is { } since ? Growth.From(since, Comparison.Compare(SnapshotStore.Load(since), now)) : null; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
        });
    }

    public void SetScan(ScanResult scan)
    {
        Scan = scan;
        // Taken now, because the tree changes when items are moved to the Recycle Bin.
        var sizes = Sizes = Snapshot.From(scan.Root);
        int files = scan.Root.FileCount;
        var now = DateTime.Now;
        Saved = Task.Run(() => Store.Save(sizes, files, scan.Fast, now));
        ScanChanged?.Invoke();
    }

    /// <summary>Shows the full list, asks, moves to the Recycle Bin or deletes for good. Returns the paths that are really gone.</summary>
    public HashSet<string> ReviewAndMove(Window owner, string what, IEnumerable<Candidate> candidates)
    {
        var list = WithoutNested(candidates);
        var moved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (list.Count == 0) return moved;

        var review = new ReviewWindow(this, what, list) { Owner = owner };
        review.ShowDialog();
        if (review.Outcomes is not { } outcomes) return moved;

        foreach (var o in outcomes.Where(o => o.Moved)) moved.Add(o.Path);
        if (moved.Count > 0) JunkKnown = null;
        DiskNode.Detach(list.Where(c => moved.Contains(c.Path)).Select(c => c.Node).OfType<DiskNode>());
        if (moved.Count > 0 && review.ForGood)
            Moved?.Invoke(T("Deleted {0} ({1}) for good.", Format.Items(moved.Count), Format.Bytes(outcomes.Where(o => o.Moved).Sum(o => o.Bytes))), null);
        else if (moved.Count > 0 && review.Target is { } target)
            Moved?.Invoke(T("Moved {0} ({1}) to {2}.", Format.Items(moved.Count), Format.Bytes(outcomes.Where(o => o.Moved).Sum(o => o.Bytes)), Ltr(target)), Log.Add(what, outcomes));
        else if (moved.Count > 0)
        {
            var entry = Log.Add(what, outcomes);
            Moved?.Invoke(T("Moved {0} ({1}) to the Recycle Bin.", Format.Items(moved.Count), Format.Bytes(entry!.Bytes)), entry);
        }
        else if (outcomes.Exists(o => o is { Partial: true, NewPath: not null })) Log.Add(what, outcomes);
        TellUnsaved(owner);
        return moved;
    }

    private void TellUnsaved(Window owner)
    {
        if (Log.Unsaved is { } problem) Say.Info(owner, T("The undo list could not be saved, so it only lasts until you close the app: {0}", problem));
    }

    public void Undo(UndoEntry entry, Window owner)
    {
        var mover = new DriveMover(Guard);
        var problems = entry.ToOtherDrive ? BusyWindow.Run(owner, (progress, cancel) => Log.Undo(entry, Bin, mover, progress, cancel)) : Log.Undo(entry, Bin, mover);
        int back = entry.Items.Count(i => i.Restored);
        Moved?.Invoke(back > 0 ? T("Put back {0}. Scan again to see them on the map.", Format.Items(back)) : T("Nothing could be put back."), null);
        TellUnsaved(owner);
        if (problems.Count > 0)
            Say.Info(owner, T("{0} could not be put back:", Format.Items(problems.Count)) + "\n\n"
                + string.Join("\n\n", problems.Take(8).Select(p => Ltr(p.Item.Path) + "\n" + p.Problem)));
    }

    /// <summary>A file inside a folder that is also on the list goes with the folder.</summary>
    internal static List<Candidate> WithoutNested(IEnumerable<Candidate> candidates)
    {
        var all = candidates.DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var paths = all.Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.FindAll(c =>
        {
            for (string? p = Path.GetDirectoryName(c.Path); p is not null; p = Path.GetDirectoryName(p))
                if (paths.Contains(p)) return false;
            return true;
        });
    }

    /// <summary>Windows' own page for its leftovers.</summary>
    public static void OpenWindowsStorage() => Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true })?.Dispose();

    /// <summary>The page of the developer, in the browser of the user.</summary>
    public static void OpenMaker()
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/Husnexa") { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { /* no browser */ }
    }

    /// <summary>In the program the user has for pictures. Only for files the similar pictures search has read as a picture.</summary>
    public static void OpenPicture(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { ShowInExplorer(path); }
    }

    public static void ShowInExplorer(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            Say.Info(Application.Current.MainWindow!, T("This item is no longer there:") + "\n" + Ltr(path));
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
    }
}

public sealed record Candidate(string Path, long Bytes, DiskNode? Node = null, bool MustBeEmpty = false);

/// <summary>A line with a tick box, used by the large files, duplicates and clean up lists.</summary>
public class TickRow(string path, long bytes, DateTime modified, SafetyAnswer safety, DiskNode? node = null) : INotifyPropertyChanged
{
    private bool _ticked;
    public string Path { get; } = path;
    public long Bytes { get; } = bytes;
    public DiskNode? Node { get; } = node;
    public string Name => Ltr(System.IO.Path.GetFileName(Path));
    public string Folder => Ltr(System.IO.Path.GetDirectoryName(Path) ?? "");
    public string ShownPath => Ltr(Path);
    public string Size => Format.Bytes(Bytes);
    public string Date => modified == DateTime.MinValue ? "" : modified.ToString("d");
    public bool CanTick => !safety.IsBlocked;
    public string Note => safety.Reason;

    public bool Ticked
    {
        get => _ticked;
        set { if (_ticked != (value && CanTick)) { _ticked = value && CanTick; Raise(); } }
    }

    public override string ToString() => Speech.Join(Name, Size, Date, Folder, Note, Ticked ? T("chosen") : "");
    public Candidate ToCandidate() => new(Path, Bytes, Node);
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
