using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace HusnexaDisk.Core.Safety;

/// <summary>
/// Notes each item the moment it is gone, so that Undo knows about it even when the PC loses power or the app is
/// ended in the middle. One line per item in a file of its own beside the undo list; <see cref="Finish"/> makes one
/// entry of it, and the next start does the same with notes that were left behind.
/// </summary>
public sealed class UndoNotes
{
    private readonly UndoLog _log;
    private readonly string _file;
    private readonly UndoEntry _entry;
    private readonly Stopwatch _sinceSafe = new();
    private FileStream? _stream;

    internal UndoNotes(UndoLog log, string file, string what)
    {
        _log = log;
        _file = file;
        _entry = new UndoEntry { Time = DateTime.Now, What = what };
    }

    /// <summary>Called from the thread that moves. A list that cannot be written never stops the move.</summary>
    public void Add(MoveOutcome o)
    {
        if (UndoLog.ItemOf(o) is not { } item) return;
        _entry.Items.Add(item);
        try
        {
            if (_stream is null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                _stream = new FileStream(_file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                Write(new UndoEntry { Time = _entry.Time, What = _entry.What });
            }
            Write(item);
            // Handed to Windows at once, which is enough when only the app ends; onto the disk once a second, for a power cut.
            bool safe = !_sinceSafe.IsRunning || _sinceSafe.ElapsedMilliseconds > 1000;
            _stream.Flush(safe);
            if (safe) _sinceSafe.Restart();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Finish still notes everything */ }
    }

    private void Write<T>(T line) => _stream!.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(line) + "\n"));

    /// <summary>One entry of everything that was noted, or null when nothing was moved.</summary>
    public UndoEntry? Finish()
    {
        if (_entry.Items.Count > 0) _log.Add(_entry);
        try { _stream?.Dispose(); } catch (IOException) { /* the disk is full */ }
        if (_stream is not null && _log.Unsaved is null) Remove(_file);
        return _entry.Items.Count > 0 ? _entry : null;
    }

    /// <summary>Notes of a run that did not come to its end. null while that run is still going on in another window.</summary>
    internal static UndoEntry? Read(string file)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None));
            if (Line<UndoEntry>(reader.ReadLine()) is not { } entry) return new UndoEntry();
            while (reader.ReadLine() is { } line)
                if (Line<UndoItem>(line) is { Path.Length: > 0 } item) entry.Items.Add(item);
            return entry;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The last line may be cut off by the power failure.</summary>
    private static T? Line<T>(string? text) where T : class
    {
        try { return string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<T>(text); }
        catch (JsonException) { return null; }
    }

    internal static void Remove(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* taken in again at the next start, which changes nothing */ }
    }
}
