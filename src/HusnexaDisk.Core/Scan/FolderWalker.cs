using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HusnexaDisk.Core.Scan;

/// <summary>
/// The scan that works without administrator rights and on every file system: opens each folder
/// and lists it, several folders at a time.
/// </summary>
public static unsafe class FolderWalker
{
    private const int BufferSize = 256 * 1024;

    public static DiskNode Scan(string root, ScanProgress progress, CancellationToken cancel)
    {
        root = Path.GetFullPath(root);
        var top = new DiskNode { Name = root, Flags = NodeFlags.Folder };
        using var pending = new BlockingCollection<(DiskNode Node, string Path)>(new ConcurrentStack<(DiskNode, string)>());
        int open = 1;
        pending.Add((top, root), CancellationToken.None);

        Exception? failure = null;
        var workers = new Thread[Math.Clamp(Environment.ProcessorCount, 2, 16)];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = new Thread(() =>
            {
                byte* buffer = (byte*)NativeMemory.AlignedAlloc(BufferSize, 16);
                var names = new string?[1 << 14];
                try
                {
                    foreach (var (node, path) in pending.GetConsumingEnumerable())
                    {
                        if (!cancel.IsCancellationRequested && failure is null)
                        {
                            List(node, path, buffer, names, progress);
                            foreach (var c in node.Children)
                            {
                                if (!c.IsFolder || c.Has(NodeFlags.Link)) continue;
                                Interlocked.Increment(ref open);
                                pending.Add((c, path.EndsWith('\\') ? path + c.Name : path + "\\" + c.Name));
                            }
                        }
                        if (Interlocked.Decrement(ref open) == 0) pending.CompleteAdding();
                    }
                }
                catch (Exception e)
                {
                    failure = e;
                    pending.CompleteAdding();
                }
                finally { NativeMemory.AlignedFree(buffer); }
            }) { IsBackground = true, Name = "Folder scan" };
            workers[i].Start();
        }
        foreach (var w in workers) w.Join();

        cancel.ThrowIfCancellationRequested();
        if (failure is not null) throw new IOException(Words.T("The scan stopped: {0}", failure.Message), failure);
        if (top.Has(NodeFlags.Unreadable)) throw new IOException(Words.T("Windows did not allow {0} to be opened.", root));

        if (IsNtfs(root)) MarkHardLinks(top);
        top.Total();
        return top;
    }

    private static void List(DiskNode folder, string path, byte* buffer, string?[] names, ScanProgress progress)
    {
        progress.Where = path;
        using var handle = CreateFile(LongPath(path), 1 /* list */, 7, 0, 3, 0x02000000 /* backup semantics */, 0);
        if (handle.IsInvalid) { folder.Flags |= NodeFlags.Unreadable; return; }

        var found = new List<DiskNode>();
        long bytes = 0, files = 0;
        while (GetFileInformationByHandleEx(handle, 10 /* FileIdBothDirectoryInfo */, buffer, BufferSize))
        {
            byte* entry = buffer;
            while (true)
            {
                uint next = *(uint*)entry;
                var name = new ReadOnlySpan<char>(entry + 104, *(int*)(entry + 60) / 2);
                if (name is not "." and not "..")
                {
                    uint attributes = *(uint*)(entry + 56);
                    uint tag = (attributes & NtfsConstants.AttrReparse) != 0 ? *(uint*)(entry + 64) : 0;
                    bool isFolder = (attributes & NtfsConstants.AttrDirectory) != 0;
                    var node = new DiskNode
                    {
                        Name = Shared(name, names),
                        Parent = folder,
                        Flags = NtfsConstants.FlagsFor(attributes, tag, isFolder),
                        Created = *(long*)(entry + 8),
                        Modified = *(long*)(entry + 24),
                        FileId = *(long*)(entry + 96),
                    };
                    if (!isFolder)
                    {
                        node.Size = *(long*)(entry + 40);
                        node.Allocated = node.Has(NodeFlags.CloudOnly) ? 0 : *(long*)(entry + 48);
                        bytes += node.Allocated;
                        files++;
                    }
                    found.Add(node);
                }
                if (next == 0) break;
                entry += next;
            }
        }
        int error = Marshal.GetLastWin32Error();
        if (error != 18 /* no more files */ && found.Count == 0) folder.Flags |= NodeFlags.Unreadable;
        folder.Children = found.Count == 0 ? DiskNode.NoChildren : [.. found];
        progress.Add(files, bytes);
    }

    /// <summary>Many files have the same name (index.js, desktop.ini); one text for all of them saves memory.</summary>
    private static string Shared(ReadOnlySpan<char> name, string?[] names)
    {
        ref string? known = ref names[string.GetHashCode(name) & (names.Length - 1)];
        return known is not null && name.SequenceEqual(known) ? known : known = name.ToString();
    }

    /// <summary>The same file under several names takes its space only once.</summary>
    private static void MarkHardLinks(DiskNode top)
    {
        var seen = new HashSet<long>();
        foreach (var f in top.Files())
        {
            if (f.FileId == 0 || f.Allocated == 0) continue;
            if (!seen.Add(f.FileId)) { f.Flags |= NodeFlags.HardLink; f.Allocated = 0; }
        }
    }

    private static bool IsNtfs(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(path)!).DriveFormat == "NTFS"; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    internal static string LongPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path;

    [DllImport("kernel32", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, void* buffer, int size);
}
