namespace HusnexaDisk.Core;

[Flags]
public enum NodeFlags : byte
{
    None = 0,
    Folder = 1,
    /// <summary>Another name of a file that is already counted somewhere else.</summary>
    HardLink = 2,
    /// <summary>Junction or symbolic link: shown, never followed.</summary>
    Link = 4,
    /// <summary>The folder could not be opened, so its size is unknown.</summary>
    Unreadable = 8,
    /// <summary>The content is in the cloud (OneDrive and similar), not on this disk.</summary>
    CloudOnly = 16,
}

/// <summary>One file or folder of a finished scan. Folder numbers include everything below.</summary>
public sealed class DiskNode
{
    public static readonly DiskNode[] NoChildren = [];

    public required string Name { get; init; }
    public DiskNode? Parent { get; internal set; }
    public DiskNode[] Children { get; internal set; } = NoChildren;

    /// <summary>Length of the content in bytes.</summary>
    public long Size { get; internal set; }

    /// <summary>Bytes really taken on the disk.</summary>
    public long Allocated { get; internal set; }

    /// <summary>Last write, as a UTC file time.</summary>
    public long Modified { get; internal set; }

    public int FileCount { get; internal set; }
    public NodeFlags Flags { get; internal set; }
    internal long FileId;
    internal long Created;

    public bool IsFolder => (Flags & NodeFlags.Folder) != 0;
    public bool Has(NodeFlags flag) => (Flags & flag) != 0;

    public DateTime ModifiedTime => TimeOf(Modified);

    /// <summary>Damaged files can carry times that Windows itself does not know.</summary>
    internal static DateTime TimeOf(long fileTime) => fileTime is > 0 and < 2650467743990000000 ? DateTime.FromFileTime(fileTime) : DateTime.MinValue;

    public string FullPath
    {
        get
        {
            if (Parent is null) return Name;
            var parts = new Stack<string>();
            DiskNode node = this;
            while (node.Parent is not null) { parts.Push(node.Name); node = node.Parent; }
            return node.Name.TrimEnd('\\') + "\\" + string.Join('\\', parts);
        }
    }

    public bool IsInside(DiskNode folder)
    {
        for (var n = this; n is not null; n = n.Parent)
            if (ReferenceEquals(n, folder)) return true;
        return false;
    }

    /// <summary>Every file below this node (or the node itself when it is a file).</summary>
    public IEnumerable<DiskNode> Files()
    {
        var stack = new Stack<DiskNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (!n.IsFolder) { yield return n; continue; }
            foreach (var c in n.Children) stack.Push(c);
        }
    }

    /// <summary>Takes the node out of the tree and corrects the numbers of every folder above it.</summary>
    public void Detach()
    {
        if (Parent is null) return;
        Parent.Children = Array.FindAll(Parent.Children, c => !ReferenceEquals(c, this));
        bool counted = !Has(NodeFlags.HardLink);
        for (var p = Parent; p is not null; p = p.Parent)
        {
            if (counted) { p.Size -= Size; p.Allocated -= Allocated; }
            p.FileCount -= IsFolder ? FileCount : 1;
        }
        Parent = null;
    }

    /// <summary>The same for many nodes at once: each folder is gone through only one time.</summary>
    public static void Detach(IEnumerable<DiskNode> nodes)
    {
        foreach (var group in nodes.Where(n => n.Parent is not null).Distinct().GroupBy(n => n.Parent!).ToList())
        {
            var gone = group.ToHashSet();
            long size = 0, allocated = 0;
            int files = 0;
            foreach (var n in gone)
            {
                if (!n.Has(NodeFlags.HardLink)) { size += n.Size; allocated += n.Allocated; }
                files += n.IsFolder ? n.FileCount : 1;
                n.Parent = null;
            }
            group.Key.Children = Array.FindAll(group.Key.Children, c => !gone.Contains(c));
            for (var p = group.Key; p is not null; p = p.Parent) { p.Size -= size; p.Allocated -= allocated; p.FileCount -= files; }
        }
    }

    /// <summary>
    /// Adds up all folders below and sorts children, largest first. Works through a list instead of
    /// calling itself, because folders can be nested deeper than the call stack is.
    /// </summary>
    internal void Total()
    {
        var folders = FoldersFromTop();
        for (int i = folders.Count - 1; i >= 0; i--) folders[i].AddUp();
    }

    /// <summary>This folder and every folder below; a folder always comes before its content.</summary>
    internal List<DiskNode> FoldersFromTop()
    {
        var folders = new List<DiskNode>();
        if (IsFolder) folders.Add(this);
        for (int i = 0; i < folders.Count; i++)
            foreach (var c in folders[i].Children) if (c.IsFolder) folders.Add(c);
        return folders;
    }

    private void AddUp()
    {
        long size = 0, allocated = 0;
        int files = 0;
        foreach (var c in Children)
        {
            c.Parent = this;
            files += c.IsFolder ? c.FileCount : 1;
            if (c.Has(NodeFlags.HardLink)) continue;
            size += c.Size;
            allocated += c.Allocated;
        }
        Size = size;
        Allocated = allocated;
        FileCount = files;
        Array.Sort(Children, BySize);
    }

    private static int BySize(DiskNode a, DiskNode b)
    {
        int r = b.Allocated.CompareTo(a.Allocated);
        if (r == 0) r = b.Size.CompareTo(a.Size);
        return r != 0 ? r : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    public override string ToString() => FullPath;
}
