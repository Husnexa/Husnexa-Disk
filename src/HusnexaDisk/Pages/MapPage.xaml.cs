using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Changes;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Explain;
using HusnexaDisk.Core.Menu;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;
using HusnexaDisk.Core.Space;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public sealed record DriveRow(string Path, string Title, string Free, double Percent, string Spoken, string Note = "")
{
    public Visibility NoteVisibility => Note.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>One line of "What fills it?".</summary>
public sealed class WhyRow(Reason reason, long all)
{
    public Reason Reason => reason;
    public string Title => reason.About.Title;
    public string Size => Ltr(Format.Bytes(reason.Bytes));
    public double Share => all == 0 ? 0 : (double)reason.Bytes / all;
    public string Text => (reason.About.What + " " + reason.About.Advice).Trim();
    public string Mostly => T("Largest place: {0}, {1}", Ltr(reason.Largest.FullPath), Format.Bytes(reason.LargestBytes));
    public string HelpText => reason.About.Help switch
    {
        Help.CleanUp => T("Clean up"), Help.Apps => T("Installed apps"), Help.LargeFiles => T("Large files"), Help.Undo => T("Undo"), Help.WindowsStorage => T("Windows storage settings"), _ => "",
    };
    public Visibility HelpVisibility => reason.About.Help == Help.None ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>What the page shows: the start, the explanation or the map, and which folder of it.</summary>
public sealed record MapPlace(bool Start, bool Why, DiskNode? Folder);

public partial class MapPage : UserControl
{
    private readonly Session _session;
    private readonly RowList _rows = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private ScanProgress _progress = new();
    private CancellationTokenSource? _cancel;
    private DiskNode? _selected;
    private string _path = "";
    private int _kindRun;
    private bool _syncing;

    public MapPage(Session session)
    {
        _session = session;
        InitializeComponent();
        Tree.ItemsSource = _rows;
        ColumnHead.Follow(Tree, TreeHead);
        AdminHint.Visibility = DiskScanner.IsAdministrator ? Visibility.Collapsed : Visibility.Visible;
        _timer.Tick += (_, _) => ShowProgress();
        View.Hovered += n => Describe(n ?? _selected);
        View.Chosen += n => Select(n, true);
        View.Opened += Zoom;
        session.ScanChanged += ShowScan;
        session.Moved += (_, _) => { _session.JunkSearch?.Cancel(); FreeUp.Visibility = Visibility.Collapsed; if (_session.Scan is not null) Refresh(); };
        ListDrives();
        // Written again in the language of now.
        if (MenuBox.IsChecked == true) SetMenu(true);
    }

    public bool IsBusy => _cancel is not null;
    public event Action? Navigated;
    public MapPlace Where => StartPanel.Visibility == Visibility.Visible ? new(true, false, null) : new(false, WhyView.IsChecked == true, View.Root);

    /// <summary>Back to a place of before. A running scan stays on the screen.</summary>
    public void GoTo(MapPlace place)
    {
        if (IsBusy) return;
        if (place.Start) { ListDrives(); ShowOnly(StartPanel); return; }
        if (place.Folder is not { } folder) return;
        ShowOnly(ResultPanel);
        (place.Why ? WhyView : MapView).IsChecked = true;
        if (folder != View.Root) Zoom(folder);
    }

    private Growth? _growth;

    // ---------- start ----------

    private void ListDrives()
    {
        var rows = new List<DriveRow>();
        var today = DateOnly.FromDateTime(DateTime.Now);
        _session.Space.Record(SpaceHistory.Now(), today);
        UpdateBox.IsChecked = _session.Updater.Settings.Automatic;
        AlertBox.IsChecked = new SpaceAlert().IsOn;
        MenuBox.IsChecked = new ScanEntry().IsOn(Environment.ProcessPath!);
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable) || d.TotalSize == 0) continue;
                string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? T("Local disk") : d.VolumeLabel;
                string title = Ltr($"{label} ({d.Name[..2]})"), free = T("{0} free of {1}", Format.Bytes(d.AvailableFreeSpace), Format.Bytes(d.TotalSize));
                rows.Add(new(d.Name, title, free, 100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize, T("Scan {0}, {1}", title, free), SpaceNote(new(d.Name, d.AvailableFreeSpace, d.TotalSize), today)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* card reader without a card */ }
        }
        Drives.ItemsSource = rows;
    }

    private string SpaceNote(DriveSpace d, DateOnly today)
    {
        string text = _session.Space.DaysLeft(d, today) is { } days ? T("At the pace of the last weeks it is full in about {0} days.", days) : SpaceHistory.IsNearlyFull(d) ? T("Nearly full") : "";
        return _session.Space.Lost(d, today) is not { } lost ? text
            : (text + "\n" + T("{0} less free than on {1}. A scan shows where it went.", Format.Bytes(lost.Bytes), Date(lost.Since.ToDateTime(default)))).Trim();
    }

    // Not on a click: a screen reader switches the box without one. Nothing to do when the box only shows what is set.
    private void Menu_Changed(object sender, RoutedEventArgs e)
    {
        if (new ScanEntry().IsOn(Environment.ProcessPath!) == (MenuBox.IsChecked == true)) return;
        SetMenu(MenuBox.IsChecked == true);
        MenuBox.IsChecked = new ScanEntry().IsOn(Environment.ProcessPath!);
    }

    private void SetMenu(bool on)
    {
        try { new ScanEntry().Set(on, Environment.ProcessPath!, T("Scan with Husnexa Disk")); }
        catch (Exception x) when (x is UnauthorizedAccessException or IOException or System.Security.SecurityException) { if (IsLoaded) Say.Problem(Window.GetWindow(this)!, x.Message); }
    }

    private void Update_Changed(object sender, RoutedEventArgs e)
    {
        bool on = UpdateBox.IsChecked == true;
        if (_session.Updater.Settings.Automatic != on) _session.Updater.Settings = _session.Updater.Settings with { Automatic = on };
    }

    private void Alert_Changed(object sender, RoutedEventArgs e)
    {
        if (new SpaceAlert().IsOn == (AlertBox.IsChecked == true)) return;
        try { new SpaceAlert().Set(AlertBox.IsChecked == true, Environment.ProcessPath!); }
        catch (Exception x) when (x is UnauthorizedAccessException or IOException or System.Security.SecurityException) { Say.Problem(Window.GetWindow(this)!, x.Message); }
        AlertBox.IsChecked = new SpaceAlert().IsOn;
    }

    internal void SetDrives(IEnumerable<DriveRow> rows) => Drives.ItemsSource = rows;

    private void Drive_Click(object sender, RoutedEventArgs e) => StartScan((string)((Button)sender).Tag);

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = T("Folder to scan") };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) StartScan(dialog.FolderName);
    }

    private void Admin_Click(object sender, RoutedEventArgs e)
    {
        App.RestartAsAdministrator(_session.Scan is null ? null : _path);
    }

    // ---------- scan ----------

    public async void StartScan(string path)
    {
        if (_cancel is not null) return;
        _path = path;
        _progress = new ScanProgress();
        _cancel = new CancellationTokenSource();
        BusyTitle.Text = T("Reading {0}", path);
        StartProblem.Visibility = Visibility.Collapsed;
        ShowOnly(BusyPanel);
        ShowProgress();
        _timer.Start();
        try
        {
            var (progress, token) = (_progress, _cancel.Token);
            _session.SetScan(await Task.Run(() =>
            {
                var scan = DiskScanner.Scan(path, progress, token);
                GC.Collect(2, GCCollectionMode.Aggressive, true, true); // the scan leaves as much behind as it keeps
                return scan;
            }));
        }
        catch (OperationCanceledException) { _path = _session.Scan?.Root.Name ?? _path; ShowOnly(_session.Scan is null ? StartPanel : ResultPanel); }
        catch (Exception e)
        {
            StartProblem.Text = e is OutOfMemoryException or AggregateException { InnerException: OutOfMemoryException }
                ? T("This PC has too little free memory for so many files. Close other programs or scan a single folder.") : e.Message;
            StartProblem.Visibility = Visibility.Visible;
            ShowOnly(StartPanel);
        }
        finally { _timer.Stop(); _cancel.Dispose(); _cancel = null; }
    }

    private void ShowProgress()
    {
        BusyBar.IsIndeterminate = double.IsNaN(_progress.Fraction);
        if (!BusyBar.IsIndeterminate) BusyBar.Value = _progress.Fraction;
        BusyCount.Text = T("{0}, {1}", Format.Files(_progress.Files), Format.Bytes(_progress.Bytes));
        BusyWhere.Text = _progress.Where;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cancel?.Cancel();
    private void Again_Click(object sender, RoutedEventArgs e) => StartScan(_path);
    private void Other_Click(object sender, RoutedEventArgs e) { ListDrives(); ShowOnly(StartPanel); }

    private void ShowOnly(UIElement panel)
    {
        foreach (UIElement p in new UIElement[] { StartPanel, BusyPanel, ResultPanel })
            p.Visibility = p == panel ? Visibility.Visible : Visibility.Collapsed;
        Navigated?.Invoke();
    }

    // ---------- result ----------

    private void ShowScan()
    {
        if (_session.Scan is not { } scan) return;
        _path = scan.Root.Name;
        _selected = null;
        View.Only = null;
        _rows.Show(scan.Root);
        ShowOnly(ResultPanel);
        FastButton.Visibility = !DiskScanner.IsAdministrator && _path.Length == 3 ? Visibility.Visible : Visibility.Collapsed;
        Zoom(scan.Root);
        Summarize();
        ShowWhy();
        ShowGrowth();
        ShowFreeUp();
    }

    /// <summary>The second question after a scan: how much of it can go? Only what the Clean up page ticks by itself counts.</summary>
    private async void ShowFreeUp()
    {
        FreeUp.Visibility = Visibility.Collapsed;
        _session.JunkSearch?.Cancel();
        if (!_path.Equals(System.IO.Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase)) return;
        var cancel = _session.JunkSearch = new CancellationTokenSource();
        List<JunkGroup> found;
        try { found = await Task.Run(() => { var junk = _session.FindJunk(cancel.Token); GC.Collect(2, GCCollectionMode.Aggressive, true, true); return junk; }); }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested) return;
        _session.JunkKnown = found;
        long bytes = found.Where(g => g is { TickedAtStart: true, IsLocked: false }).Sum(g => g.Bytes);
        if (bytes < 100L << 20) return;
        FreeUpTitle.Text = T("About {0} can probably go", Format.Bytes(bytes));
        FreeUp.Visibility = Visibility.Visible;
    }

    private void FreeUp_Click(object sender, RoutedEventArgs e) => _session.ShowJunk();

    /// <summary>The first question after a scan: what came on top since the last one?</summary>
    private async void ShowGrowth()
    {
        Grown.Visibility = Visibility.Collapsed;
        var scan = _session.Scan;
        var found = await _session.FindGrowth();
        if (found is null || scan != _session.Scan) return;
        _growth = found;
        string date = Date(found.Since.Time);
        GrownText.Text = (found.Difference > 0 ? T("{0} more than on {1}", Format.Bytes(found.Difference), date) : T("{0} less than on {1}", Format.Bytes(-found.Difference), date)) + T(". ")
            + (found.Place is { } place ? T("Grew most: {0}, {1} more.", Ltr(place), Format.Bytes(found.PlaceDifference)) : "");
        GrownText.Text = GrownText.Text.TrimEnd();
        GrownText.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, found.Difference > 0 ? "Warn" : "Text2");
        Grown.Visibility = Visibility.Visible;
    }

    private void Grown_Click(object sender, RoutedEventArgs e) { if (_growth is { } g) _session.ShowChanges(g.Since); }

    private void Summarize()
    {
        if (_session.Scan is not { } scan) return;
        string text = T("{0}  {1} in {2}, read in {3} s.", _path, Format.Bytes(scan.Root.Allocated), Format.Files(scan.Root.FileCount), scan.Elapsed.TotalSeconds.ToString("0.0"));
        if (_path.Length == 3)
        {
            try
            {
                var drive = new DriveInfo(_path);
                long hidden = drive.TotalSize - drive.TotalFreeSpace - scan.Root.Allocated;
                text += " " + T("{0} free.", Format.Bytes(drive.TotalFreeSpace));
                if (hidden > drive.TotalSize / 100) text += " " + T("{0} is used by Windows itself or not visible to this scan.", Format.Bytes(hidden));
            }
            catch (IOException) { /* drive was unplugged after the scan */ }
        }
        if (scan.FastScanProblem is { } problem) text += " " + T("The fast scan did not work ({0}), so folders were read one by one.", problem);
        Summary.Text = text;
    }

    private void Refresh()
    {
        if (_session.Scan is not { } scan) return;
        if (_selected is not null && !_selected.IsInside(scan.Root)) _selected = null;
        _syncing = true;
        _rows.Refresh();
        _syncing = false;
        Zoom(View.Root is { } r && r.IsInside(scan.Root) ? r : scan.Root);
        Summarize();
        ShowWhy();
    }

    internal void Zoom(DiskNode folder)
    {
        View.Root = folder;
        View.Selected = _selected;
        Crumbs.Children.Clear();
        var way = new Stack<DiskNode>();
        for (var n = folder; n is not null; n = n.Parent) way.Push(n);
        foreach (var n in way)
        {
            if (Crumbs.Children.Count > 0) Crumbs.Children.Add(new TextBlock { Text = "›", VerticalAlignment = VerticalAlignment.Center, Margin = new(1, 0, 1, 2) });
            var b = new Button { Content = new TextBlock { Text = Ltr(n.Name) }, Style = (Style)FindResource(n == folder ? "Plain" : "LinkButton") };
            b.Click += (_, _) => Zoom(n);
            Crumbs.Children.Add(b);
        }
        Describe(_selected);
        ShowLegend(folder);
        Navigated?.Invoke();
    }

    // ---------- what fills it ----------

    private void Side_Checked(object sender, RoutedEventArgs e)
    {
        if (MapPanel is null) return; // while the page is being built
        bool why = WhyView.IsChecked == true;
        WhyPanel.Visibility = why ? Visibility.Visible : Visibility.Collapsed;
        MapPanel.Visibility = why ? Visibility.Collapsed : Visibility.Visible;
        if (why) ShowWhy();
        Navigated?.Invoke();
    }

    /// <summary>Room for the longest explanation, the same for every choice so that the map does not jump.</summary>
    private void MapPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool low = MapIsLow;
        About.Height = low ? 20 : e.NewSize.Width switch { < 480 => 70, < 800 => 36, _ => 20 };
        foreach (var size in Legend.Children.OfType<Button>().Select(b => ((StackPanel)b.Content).Children[2])) size.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>With little height, as with large text on a small screen, the map gets the room and the words under it become short.</summary>
    private bool MapIsLow => MapPanel.ActualHeight < 340;

    private async void ShowWhy()
    {
        if (_session.Scan is not { } scan || WhyView.IsChecked != true) return;
        var found = await Task.Run(() => Reasons.Find(scan.Root));
        if (_session.Scan == scan) Why.ItemsSource = found.ConvertAll(r => new WhyRow(r, scan.Root.Allocated));
    }

    private void Help_Click(object sender, RoutedEventArgs e) => _session.GoTo(((WhyRow)((FrameworkElement)sender).DataContext).Reason.About.Help);

    private void Largest_Click(object sender, RoutedEventArgs e)
    {
        var node = ((WhyRow)((FrameworkElement)sender).DataContext).Reason.Largest;
        MapView.IsChecked = true;
        Zoom(node.IsFolder ? node : node.Parent ?? node);
        Select(node, true);
    }

    private async void ShowLegend(DiskNode folder, FileKind? pressed = null)
    {
        int run = ++_kindRun;
        var sums = await Task.Run(() =>
        {
            var s = new long[Enum.GetValues<FileKind>().Length];
            foreach (var f in folder.Files()) s[(int)FileKinds.Of(f.Name)] += f.Allocated;
            return s;
        });
        if (run != _kindRun) return;
        Legend.Children.Clear();
        foreach (var kind in Enum.GetValues<FileKind>().OrderByDescending(k => sums[(int)k]))
        {
            if (sums[(int)kind] == 0) continue;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new Rectangle { Width = 12, Height = 12, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Look.KindColor(kind)), Margin = new(0, 0, 6, 0) });
            line.Children.Add(new TextBlock { Text = FileKinds.Label(kind) });
            line.Children.Add(new TextBlock { Text = Ltr(Format.Bytes(sums[(int)kind])), Margin = new(4, 0, 0, 0), Visibility = MapIsLow ? Visibility.Collapsed : Visibility.Visible });
            bool chosen = View.Only == kind;
            var b = new Button
            {
                Style = (Style)FindResource("Plain"), Content = line, FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal, ToolTip = Ltr(Format.Bytes(sums[(int)kind])) + "\n" + T("Show only this kind in colour"),
                BorderBrush = chosen ? (Brush)FindResource("Accent") : Brushes.Transparent, Margin = new(0, 0, 4, 0),
            };
            AutomationProperties.SetName(b, Speech.Join(FileKinds.Label(kind) + " " + Format.Bytes(sums[(int)kind]), chosen ? T("chosen") : ""));
            b.Click += (_, _) => { View.Only = View.Only == kind ? null : kind; ShowLegend(folder, kind); };
            Legend.Children.Add(b);
            if (pressed == kind) b.Focus(); // the buttons are new; the keyboard stays where it was
        }
    }

    internal void Select(DiskNode? node, bool showInTree)
    {
        _selected = node;
        View.Selected = node;
        if (showInTree && node is not null)
        {
            _syncing = true;
            var row = _rows.Reveal(node);
            Tree.SelectedItem = row;
            if (row is not null) Tree.ScrollIntoView(row);
            _syncing = false;
        }
        Describe(node);
    }

    private void Describe(DiskNode? n)
    {
        Actions.Visibility = _selected is null || _selected.Parent is null ? Visibility.Collapsed : Visibility.Visible;
        if (_selected is not null)
        {
            var answer = _session.Guard.CheckName(_selected.FullPath);
            MoveButton.IsEnabled = !answer.IsBlocked;
            MoveButton.ToolTip = answer.Reason.Length > 0 ? answer.Reason : null;
        }
        var about = n is null || n.Parent is null ? null : Explainer.Explain(n);
        About.Text = about is null ? "" : about.What + " " + about.Advice;
        About.ToolTip = about is null ? null : About.Text;
        if (n is null) { Info.Text = T("Click a tile to choose it, double-click to go into its folder."); Info.ToolTip = null; return; }
        string note = n.Has(NodeFlags.HardLink) ? T(", counted under another name")
            : n.Has(NodeFlags.CloudOnly) ? T(", content is only in the cloud")
            : n.Has(NodeFlags.Unreadable) ? T(", Windows did not allow it to be read") : "";
        Info.Text = Ltr(Format.Bytes(n.Allocated)) + note + "   " + Ltr(n.FullPath);
        Info.ToolTip = n.FullPath;
    }

    // ---------- tree ----------

    private void Tree_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && Tree.SelectedItem is TreeRow row) { MapView.IsChecked = true; Select(row.Node, false); }
    }

    private void Expander_Click(object sender, RoutedEventArgs e) => Toggle((TreeRow)((FrameworkElement)sender).DataContext);

    private void Toggle(TreeRow row)
    {
        _syncing = true;
        _rows.Toggle(row);
        Tree.SelectedItem = row;
        _syncing = false;
        Select(row.Node, false);
    }

    private void Tree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Tree.SelectedItem is TreeRow { Node.IsFolder: true } row && e.OriginalSource is not Shape) Zoom(row.Node);
    }

    private void Tree_KeyDown(object sender, KeyEventArgs e)
    {
        if (Tree.SelectedItem is not TreeRow row) return;
        switch (e.Key)
        {
            case Key.Right when row.CanOpen && !row.IsOpen:
            case Key.Left when row.IsOpen:
                Toggle(row);
                FocusRow(row);
                break;
            case Key.Left when _rows.ParentOf(row) is { } parent:
                Tree.SelectedItem = parent;
                FocusRow(parent);
                break;
            case Key.Enter when row.Node.IsFolder: Zoom(row.Node); break;
            case Key.Delete: Move_Click(sender, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private void FocusRow(TreeRow row)
    {
        Tree.ScrollIntoView(row);
        Tree.UpdateLayout();
        (Tree.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    // ---------- actions ----------

    private void Tree_ContextMenuOpening(object sender, ContextMenuEventArgs e) => FillMenu(Tree.ContextMenu, e);
    private void View_ContextMenuOpening(object sender, ContextMenuEventArgs e) => FillMenu(View.ContextMenu, e);

    private void FillMenu(ContextMenu menu, ContextMenuEventArgs e)
    {
        menu.Items.Clear();
        menu.FlowDirection = Window.GetWindow(this)!.FlowDirection;
        if (_selected is not { } node) { e.Handled = true; return; }
        void Add(string text, Action run, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        if (node.IsFolder) Add(T("Show this folder on the whole map"), () => Zoom(node));
        Add(T("Show in Explorer"), () => Session.ShowInExplorer(node.FullPath));
        Add(T("Copy path"), () => Clipboard.SetText(node.FullPath));
        var answer = _session.Guard.CheckName(node.FullPath);
        Add(answer.IsBlocked ? T("Protected: {0}", answer.Reason) : T("Remove…"), MoveSelected, !answer.IsBlocked);
    }

    private void Explorer_Click(object sender, RoutedEventArgs e) { if (_selected is { } n) Session.ShowInExplorer(n.FullPath); }
    private void Move_Click(object sender, RoutedEventArgs e) => MoveSelected();

    private void MoveSelected()
    {
        if (_selected is not { Parent: not null } n || _session.Guard.CheckName(n.FullPath).IsBlocked) return;
        _session.ReviewAndMove(Window.GetWindow(this)!, Mark("Chosen on the map"), [new Candidate(n.FullPath, n.Allocated, n)]);
    }
}
