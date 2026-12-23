using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Explain;
using HusnexaDisk.Core.Changes;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

/// <summary>One visible line of the comparison.</summary>
public sealed class ChangeRow(ChangeNode node, int depth)
{
    public ChangeNode Node { get; } = node;
    public int Depth { get; } = depth;
    public bool IsOpen { get; set; }
    public bool CanOpen => Node.Children.Count > 0;

    public string Name => Ltr(Node.Name);
    public override string ToString() => Speech.Join(Name, Kind, Change, CanOpen ? IsOpen ? T("open") : T("closed") : "");
    public string Kind => Node.Kind switch { ChangeKind.New => T("new"), ChangeKind.Gone => T("gone"), _ => "" };
    public string Change => Format.Difference(Node.Difference);
    public int Direction => Math.Sign(Node.Difference);
    public string Before => Node.Kind == ChangeKind.New ? "" : Format.Bytes(Node.Before);
    public string Now => Node.Kind == ChangeKind.Gone ? "" : Format.Bytes(Node.Now);
    public string Tip => Ltr(Node.Name) + "\n" + T("{0} added, {1} removed", Format.Bytes(Node.Added), Format.Bytes(Node.Removed));
    public FontWeight Weight => Node.IsFolder ? FontWeights.SemiBold : FontWeights.Normal;
    public Thickness Indent => new(Depth * 14, 0, 0, 0);
    public Visibility ExpanderVisibility => CanOpen ? Visibility.Visible : Visibility.Hidden;
    public double Angle => IsOpen ? 90 : 0;
}

/// <summary>The open part of the comparison as a flat list, like the folder tree of the map.</summary>
public sealed class ChangeRows : List<ChangeRow>, INotifyCollectionChanged
{
    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    private void Tell() => CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Reset));

    /// <summary>Opens the top and then follows the largest change while it explains most of its folder.</summary>
    public void Show(ChangeNode top)
    {
        Clear();
        if (top.Children.Count > 0)
        {
            Add(new ChangeRow(top, 0));
            Open(0);
            for (int i = 1; i < 8 && this[i].Node is var n; i++)
            {
                if (!this[i].CanOpen || Weight(n) < 0.6 * Weight(n.Parent!)) break;
                Open(i);
            }
        }
        Tell();
        static double Weight(ChangeNode n) => Math.Max(n.Added, n.Removed);
    }

    public void Toggle(ChangeRow row)
    {
        int i = IndexOf(row);
        if (i < 0 || !row.CanOpen) return;
        if (!row.IsOpen) Open(i);
        else
        {
            row.IsOpen = false;
            int end = i + 1;
            while (end < Count && this[end].Depth > row.Depth) end++;
            RemoveRange(i + 1, end - i - 1);
        }
        Tell();
    }

    public ChangeRow? ParentOf(ChangeRow row) => Find(r => ReferenceEquals(r.Node, row.Node.Parent));

    private void Open(int i)
    {
        var row = this[i];
        row.IsOpen = true;
        InsertRange(i + 1, row.Node.Children.Select(c => new ChangeRow(c, row.Depth + 1)));
    }
}

public partial class ChangesPage : UserControl
{
    private readonly Session _session;
    private readonly ChangeRows _rows = new();
    private List<SnapshotInfo> _earlier = [];
    private bool _stale = true, _filling;
    private int _run;
    private string? _wanted;

    public ChangesPage(Session session)
    {
        _session = session;
        InitializeComponent();
        List.ItemsSource = _rows;
        ColumnHead.Follow(List, Head);
        Tell(T("Scan a drive on the Map tab first. This tab then shows what grew or shrank since an earlier scan of the same drive."));
        session.ScanChanged += () => { _stale = true; if (IsVisible) Fill(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Fill(); };
    }

    /// <summary>Compares with this scan, now or as soon as the list is filled.</summary>
    internal void Choose(SnapshotInfo since)
    {
        int i = _stale ? -1 : _earlier.FindIndex(e => e.File == since.File);
        if (i >= 0) Earlier.SelectedIndex = i; else _wanted = since.File;
    }

    private void Choose_Click(object sender, RoutedEventArgs e) => _session.GoTo(Help.None);

    private void Tell(string text)
    {
        EmptyText.Text = text;
        ChooseButton.Visibility = _session.Scan is null ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = Visibility.Visible;
        Body.Visibility = Visibility.Collapsed;
    }

    /// <summary>Lists the earlier scans of the place that is shown on the map.</summary>
    internal async void Fill()
    {
        if (!_stale || _session.Scan is not { } scan) return;
        _stale = false;
        int run = ++_run;
        Tell(T("Looking for earlier scans…"));
        var saved = await _session.Saved;
        var all = await Task.Run(() => _session.Store.List(scan.Root.Name));
        if (run != _run) return;
        _earlier = all.FindAll(i => i.File != saved?.File);
        if (_earlier.Count == 0)
        {
            Tell(saved is null
                ? T("This scan could not be saved, so there is nothing to compare later. Is the system drive full?")
                : T("This is the first remembered scan of {0}\nScan it again in a few days and this tab shows what grew, what is new and what is gone.", scan.Root.Name));
            return;
        }
        _filling = true;
        Earlier.ItemsSource = _earlier.ConvertAll(i => Ltr($"{i.Time:g}   ({Format.Bytes(i.Allocated)})"));
        // A normal scan sees less than one as administrator, so the same kind is compared first.
        int wanted = _earlier.FindIndex(i => i.File == _wanted);
        _wanted = null;
        Earlier.SelectedIndex = wanted >= 0 ? wanted : Math.Max(0, _earlier.FindIndex(i => i.Fast == scan.Fast));
        _filling = false;
        Compare();
    }

    private void Earlier_Changed(object sender, SelectionChangedEventArgs e) { if (!_filling) Compare(); }

    private async void Compare()
    {
        if (Earlier.SelectedIndex < 0 || _session is not { Scan: { } scan, Sizes: { } now }) return;
        var old = _earlier[Earlier.SelectedIndex];
        int run = ++_run;
        ChangeNode? top = null;
        try { top = await Task.Run(() => Comparison.Compare(SnapshotStore.Load(old), now)); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        if (run != _run) return;

        Empty.Visibility = Visibility.Collapsed;
        Body.Visibility = Visibility.Visible;
        Warning.Visibility = top is not null && old.Fast != scan.Fast ? Visibility.Visible : Visibility.Collapsed;
        Warning.Text = T("One of these two scans was made as administrator and saw more folders. Part of the difference comes from that.");
        if (top is null)
        {
            Summary.Text = T("This earlier scan cannot be read. Choose another one.");
            Details.Text = "";
            _rows.Clear();
            List.Visibility = Head.Visibility = Visibility.Collapsed;
            return;
        }
        Summary.Text = top.Difference == 0 ? T("The same size as before")
            : top.Difference > 0 ? T("{0} more than on {1}", Format.Bytes(top.Difference), Date(old.Time)) : T("{0} less than on {1}", Format.Bytes(-top.Difference), Date(old.Time));
        Details.Text = top.Children.Count == 0
            ? T("No file or folder changed by 1 MB or more.")
            : T("{0} added, {1} removed. A moved or renamed folder counts as gone in one place and new in the other. Files under 1 MB only count in their folder.", Format.Bytes(top.Added), Format.Bytes(top.Removed));
        _rows.Show(top);
        List.Visibility = Head.Visibility = top.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void Toggle(ChangeRow row)
    {
        _rows.Toggle(row);
        List.SelectedItem = row;
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    private void Expander_Click(object sender, RoutedEventArgs e) => Toggle((ChangeRow)((FrameworkElement)sender).DataContext);

    private void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ChangeRow { CanOpen: true } row) Toggle(row);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (List.SelectedItem is not ChangeRow row) return;
        if (e.Key == Key.Right && row is { CanOpen: true, IsOpen: false } || e.Key == Key.Left && row.IsOpen) Toggle(row);
        else if (e.Key == Key.Left && _rows.ParentOf(row) is { } parent)
        {
            List.SelectedItem = parent;
            List.ScrollIntoView(parent);
            List.UpdateLayout();
            (List.ItemContainerGenerator.ContainerFromItem(parent) as ListBoxItem)?.Focus();
        }
        else if (e.Key is not (Key.Left or Key.Right)) return;
        e.Handled = true;
    }

    private void Explorer_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is ChangeRow r) Session.ShowInExplorer(r.Node.FullPath); }

    private void Forget_Click(object sender, RoutedEventArgs e)
    {
        if (_session.Scan is not { } scan) return;
        var window = Window.GetWindow(this)!;
        if (!Say.Ask(window, T("Forget all remembered scans of {0}?", scan.Root.Name) + "\n\n" + T("Only the app's own notes about sizes are removed. Your files are not touched."))) return;
        try { _session.Store.Forget(scan.Root.Name); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Say.Problem(window, x.Message); }
        _run++;
        _earlier = [];
        Tell(T("The earlier scans are forgotten. The next scan starts a new comparison."));
    }
}
