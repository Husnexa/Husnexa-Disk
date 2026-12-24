using System.Text.Json;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Safety;

public sealed class UndoItem
{
    public string Path { get; set; } = "";
    public string? BinPath { get; set; }
    /// <summary>Its place on another drive, when it was moved there instead of to the Recycle Bin.</summary>
    public string? MovedTo { get; set; }
    public long Bytes { get; set; }
    public bool Restored { get; set; }
}

public sealed class UndoEntry
{
    public DateTime Time { get; set; }
    public string What { get; set; } = "";
    public List<UndoItem> Items { get; set; } = [];

    public long Bytes => Items.Sum(i => i.Bytes);
    public bool ToOtherDrive => Items.Exists(i => i.MovedTo is not null);
    public bool CanUndo => Items.Exists(i => !i.Restored && (i.MovedTo ?? i.BinPath) is { } p && (File.Exists(p) || Directory.Exists(p)));
}

/// <summary>Remembers what was moved to the Recycle Bin or to another drive, also after the app is closed.</summary>
public sealed class UndoLog
{
    private const int Keep = 200;
    private readonly string _file;
    public List<UndoEntry> Entries { get; private set; } = [];

    public UndoLog(string? file = null)
    {
        _file = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Husnexa Disk", "history.json");
        try
        {
            using var alone = Alone();
            if (File.Exists(_file)) Entries = JsonSerializer.Deserialize<List<UndoEntry>>(File.ReadAllText(_file)) ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* not readable now; the next save takes it in */ }
        catch (JsonException)
        {
            // Keep the damaged file for a look instead of writing over it.
            try { File.Move(_file, _file + ".damaged", true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        TakeInNotes();
    }

    /// <summary>What was moved before the app or the PC stopped in the middle.</summary>
    private void TakeInNotes()
    {
        try
        {
            if (!Directory.Exists(Path.GetDirectoryName(_file))) return;
            foreach (string notes in Directory.GetFiles(Path.GetDirectoryName(_file)!, Path.GetFileName(_file) + ".*.part"))
            {
                if (UndoNotes.Read(notes) is not { } entry) continue;
                if (entry.Items.Count > 0) Add(entry);
                if (entry.Items.Count == 0 || Unsaved is null) UndoNotes.Remove(notes);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* next time */ }
    }

    /// <summary>For one run: every item is noted as soon as it is gone.</summary>
    public UndoNotes Begin(string what) => new(this, $"{_file}.{Guid.NewGuid():N}.part", what);

    // A copy that is complete is noted as well, even when a part of the original could not be removed.
    internal static UndoItem? ItemOf(MoveOutcome o) => o.Moved || o is { Partial: true, NewPath: not null }
        ? new() { Path = o.Path, BinPath = o.BinPath, MovedTo = o.NewPath, Bytes = o.Bytes } : null;

    public UndoEntry? Add(string what, IEnumerable<MoveOutcome> outcomes)
    {
        var items = outcomes.Select(ItemOf).OfType<UndoItem>().ToList();
        if (items.Count == 0) return null;
        var entry = new UndoEntry { Time = DateTime.Now, What = what, Items = items };
        Add(entry);
        return entry;
    }

    internal void Add(UndoEntry entry)
    {
        Entries.Insert(0, entry);
        Save();
    }

    /// <summary>Puts an entry back. Returns what could not be restored, with the reason.</summary>
    public List<(UndoItem Item, string Problem)> Undo(UndoEntry entry, RecycleBin bin, DriveMover mover, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        Refresh(); // another window may have put it back already
        var problems = new List<(UndoItem, string)>();
        double all = Math.Max(1, entry.Items.Sum(i => (double)i.Bytes)), before = 0;
        foreach (var item in entry.Items.Where(i => !i.Restored))
        {
            double start = before;
            string? problem = cancel.IsCancellationRequested ? T("Stopped before this item")
                : item.MovedTo is { } place ? mover.MoveBack(place, item.Path, f => progress?.Report((start + f * item.Bytes) / all), cancel)
                : item.BinPath is null ? T("Windows did not say where it was put; look in the Recycle Bin")
                : bin.Restore(item.BinPath, item.Path);
            if (problem is null) item.Restored = true;
            else problems.Add((item, problem));
            before += item.Bytes;
        }
        Save();
        return problems;
    }

    /// <summary>Why the list could not be written the last time, or null. The entries then last as long as the app is open.</summary>
    public string? Unsaved { get; private set; }

    /// <summary>Takes in what another window of the app has noted in the meantime.</summary>
    public void Refresh()
    {
        try { using var alone = Alone(); Merge(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the own entries are still there */ }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            using var alone = Alone();
            Merge();
            string next = _file + ".new";
            File.WriteAllText(next, JsonSerializer.Serialize(Entries, new JsonSerializerOptions { WriteIndented = true }));
            Replace(next);
            Unsaved = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Unsaved = e.Message; }
    }

    /// <summary>A virus scanner or a backup may hold the list for a moment, so it is tried for half a second.</summary>
    private void Replace(string next)
    {
        for (int tries = 0; ; tries++)
        {
            try { File.Move(next, _file, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 20) { Thread.Sleep(25); }
        }
    }

    private void Merge()
    {
        if (!File.Exists(_file)) return;
        List<UndoEntry> there;
        try { there = JsonSerializer.Deserialize<List<UndoEntry>>(File.ReadAllText(_file)) ?? []; }
        catch (JsonException) { return; }
        static (DateTime, string, string?) Key(UndoEntry e) => (e.Time, e.What, e.Items.FirstOrDefault()?.Path);
        var own = Entries.DistinctBy(Key).ToDictionary(Key);
        foreach (var e in there)
        {
            if (!own.TryGetValue(Key(e), out var mine)) { Entries.Add(e); continue; }
            foreach (var (a, b) in mine.Items.Zip(e.Items)) a.Restored |= b.Restored;
        }
        Entries = [.. Entries.DistinctBy(Key).OrderByDescending(e => e.Time).Take(Keep)];
    }

    /// <summary>One window at a time. A file and not a mutex, because one of them may run as administrator.</summary>
    private FileStream? Alone()
    {
        if (!Directory.Exists(Path.GetDirectoryName(_file))) return null;
        for (int tries = 0; ; tries++)
        {
            try { return new FileStream(_file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 60) { Thread.Sleep(25); }
        }
    }
}
