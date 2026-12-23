using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using HusnexaDisk.Core;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

internal static class ColumnHead
{
    /// <summary>Keeps column names above their numbers, with and without a scroll bar beside the list.</summary>
    public static void Follow(ListBox list, FrameworkElement head) =>
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is ScrollViewer v)
                head.Margin = new Thickness(head.Margin.Left, head.Margin.Top, 8 + v.ActualWidth - v.ViewportWidth, head.Margin.Bottom);
        }));
}

/// <summary>One visible line of the folder tree.</summary>
public sealed class TreeRow(DiskNode node, int depth)
{
    public DiskNode Node { get; } = node;
    public int Depth { get; } = depth;
    public bool IsOpen { get; set; }
    public bool CanOpen => Node.IsFolder && Node.Children.Length > 0;

    public string Name => Ltr(Node.Name);
    public string Tip => Ltr(Node.Name) + (Node.Parent is { } p ? "\n" + T("{0}% of {1}", (100 * Share).ToString("0.#"), Ltr(p.Name)) : "") + (Node.Has(NodeFlags.Unreadable) ? "\n" + T("Windows did not allow this folder to be read") : Node.Has(NodeFlags.Link) ? "\n" + T("A link to another place") : "");
    public string Size => Node.Has(NodeFlags.Unreadable) ? "?" : Format.Bytes(Node.Allocated);
    public string Count => Node.IsFolder ? Format.Count(Node.FileCount) : "";
    public FontWeight Weight => Node.IsFolder ? FontWeights.SemiBold : FontWeights.Normal;
    public Thickness Indent => new(Depth * 14, 0, 0, 0);
    /// <summary>Share of the parent folder.</summary>
    private double Share => Node.Parent is { Allocated: > 0 } p ? (double)Node.Allocated / p.Allocated : 0;
    public double BarWidth => 60 * Share;
    public Visibility BarVisibility => Node.Parent is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ExpanderVisibility => CanOpen ? Visibility.Visible : Visibility.Hidden;
    public double Angle => IsOpen ? 90 : 0;
    public override string ToString() => Speech.Join(Name, Size, Node.IsFolder ? Format.Files(Node.FileCount) : "", CanOpen ? IsOpen ? T("open") : T("closed") : "");
}

/// <summary>
/// The open part of the tree as a flat list, so the list box only builds the lines on screen,
/// even for folders with a hundred thousand files.
/// </summary>
public sealed class RowList : List<TreeRow>, INotifyCollectionChanged
{
    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    private void Tell() => CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Reset));

    public void Show(DiskNode root)
    {
        Clear();
        Add(new TreeRow(root, 0));
        Open(0);
        Tell();
    }

    public void Toggle(TreeRow row)
    {
        int i = IndexOf(row);
        if (i < 0 || !row.CanOpen) return;
        if (row.IsOpen) Close(i); else Open(i);
        Tell();
    }

    /// <summary>Opens every folder above the node and returns its line.</summary>
    public TreeRow? Reveal(DiskNode node)
    {
        var way = new Stack<DiskNode>();
        for (var n = node; n is not null; n = n.Parent) way.Push(n);
        int i = 0;
        bool changed = false;
        while (way.TryPop(out var n))
        {
            i = FindIndex(i, r => ReferenceEquals(r.Node, n));
            if (i < 0) return null;
            if (way.Count > 0 && !this[i].IsOpen) { Open(i); changed = true; }
        }
        if (changed) Tell();
        return this[i];
    }

    public TreeRow? ParentOf(TreeRow row)
    {
        int i = IndexOf(row);
        return i <= 0 ? null : FindLast(r => ReferenceEquals(r.Node, row.Node.Parent));
    }

    /// <summary>Builds the lines again after items left the tree; open folders stay open.</summary>
    public void Refresh()
    {
        if (Count == 0) return;
        var open = this.Where(r => r.IsOpen).Select(r => r.Node).ToHashSet();
        var root = this[0].Node;
        Clear();
        Add(new TreeRow(root, 0));
        for (int i = 0; i < Count; i++)
            if (open.Contains(this[i].Node) && this[i].CanOpen) Open(i);
        Tell();
    }

    private void Open(int i)
    {
        var row = this[i];
        row.IsOpen = true;
        InsertRange(i + 1, row.Node.Children.Select(c => new TreeRow(c, row.Depth + 1)));
    }

    private void Close(int i)
    {
        this[i].IsOpen = false;
        int end = i + 1;
        while (end < Count && this[end].Depth > this[i].Depth) end++;
        RemoveRange(i + 1, end - i - 1);
    }
}
