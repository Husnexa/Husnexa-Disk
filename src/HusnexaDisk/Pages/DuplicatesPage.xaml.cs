using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Explain;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Safety;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public sealed record GroupRow(string Title, string Wasted)
{
    public override string ToString() => Speech.Join(Title, Wasted);
}

public sealed class PictureRow(string path, DiskNode file, SafetyAnswer safety, Picture? picture, Func<string, ImageSource?> load) : TickRow(path, file.Size, file.ModifiedTime, safety, file)
{
    private ImageSource? _thumb;
    private bool _asked;

    public string Dimensions => picture is null ? "" : Ltr($"{picture.Width} × {picture.Height}");

    /// <summary>Read when the row comes into view.</summary>
    public ImageSource? Thumb
    {
        get
        {
            if (!_asked) { _asked = true; Read(); }
            return _thumb;
        }
    }

    private async void Read()
    {
        _thumb = await Task.Run(() => load(Path));
        if (_thumb is not null) Raise(nameof(Thumb));
    }
}

public partial class DuplicatesPage : UserControl
{
    private static readonly (string Text, long Bytes)[] Sizes =
        [(Mark("Over 100 KB"), 100L << 10), (Mark("Over 1 MB"), 1L << 20), (Mark("Over 10 MB"), 10L << 20), (Mark("Over 100 MB"), 100L << 20)];

    private readonly Session _session;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private List<DuplicateGroup> _groups = [];
    private Dictionary<DiskNode, TickRow> _rows = [];
    private Dictionary<DiskNode, Picture> _pictures = [];
    private SimilarProgress _pictureProgress = new();
    private List<DiskNode?> _places = [];
    private DuplicateProgress _progress = new();
    private CancellationTokenSource? _cancel;
    private bool _bulk, _checking;

    public DuplicatesPage(Session session)
    {
        _session = session;
        InitializeComponent();
        SizeBox.ItemsSource = Sizes.Select(s => T(s.Text)).ToList();
        SizeBox.SelectedIndex = 1;
        ShowTexts();
        _timer.Tick += (_, _) =>
        {
            if (Similar)
            {
                int pictures = Volatile.Read(ref _pictureProgress.All), read = Volatile.Read(ref _pictureProgress.Done);
                Bar.IsIndeterminate = pictures == 0;
                if (pictures > 0) Bar.Value = (double)read / pictures;
                Summary.Text = T("Looking at pictures: {0} of {1}", Format.Count(read), Format.Count(pictures));
                return;
            }
            long all = Interlocked.Read(ref _progress.BytesToRead), done = Interlocked.Read(ref _progress.BytesRead);
            Bar.IsIndeterminate = all == 0;
            if (all > 0) Bar.Value = (double)done / all;
            if (_checking) { Summary.Text = T("Checking the chosen files once more…"); return; }
            Summary.Text = all == 0 ? T("Comparing sizes and the start of each file…") : T("Reading possible duplicates: {0} of {1}", Format.Bytes(done), Format.Bytes(all));
        };
        session.ScanChanged += Reset;
    }

    private bool Similar => PictureView.IsChecked == true;

    /// <summary>For the sample pictures: read from somewhere else than the shown path.</summary>
    internal Func<string, Picture?> ReadPicture { get; set; } = PictureReader.Read;
    internal Func<string, ImageSource?> LoadThumbnail { get; set; } = PictureReader.Thumbnail;

    private void View_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        _cancel?.Cancel();
        Show([]);
        ShowTexts();
    }

    private void Choose_Click(object sender, RoutedEventArgs e) => _session.GoTo(Help.None);

    private void ShowTexts()
    {
        SizeBox.Visibility = Similar ? Visibility.Collapsed : Visibility.Visible;
        OpenItem.Visibility = Similar ? Visibility.Visible : Visibility.Collapsed;
        if (_cancel is null) SearchButton.Content = SearchText;
        TickButton.Content = Similar ? T("Tick all but the best") : T("Tick all but the oldest");
        Summary.Text = Similar ? T("Finds smaller copies, pictures saved again or sent through chat apps, and several shots of the same moment. It is a guess: look at each group before you remove anything.")
            : T("Files count as duplicates only when every byte is the same. App data, program folders and files that are only in the cloud are left out.");
    }

    private string SearchText => Similar ? T("Find similar pictures") : T("Find duplicates");

    private void Reset()
    {
        _cancel?.Cancel();
        if (_session.Scan is not { } scan) return;
        Empty.Visibility = Visibility.Collapsed;
        Body.Visibility = Visibility.Visible;
        _places = [scan.Root];
        var names = new List<string> { T("Everything scanned") };
        // The user's own folder is the usual place, so it comes first when the scan holds it.
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (FindFolder(scan.Root, profile) is { } mine && mine != scan.Root)
        {
            _places.Insert(0, mine);
            names.Insert(0, T("My user folder"));
        }
        PlaceBox.ItemsSource = names;
        PlaceBox.SelectedIndex = 0;
        Show([]);
        ShowTexts();
    }

    private static DiskNode? FindFolder(DiskNode root, string path)
    {
        string start = root.FullPath.TrimEnd('\\') + "\\";
        if (!path.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return null;
        DiskNode? n = root;
        foreach (string part in path[start.Length..].Split('\\'))
            n = n?.Children.FirstOrDefault(c => c.IsFolder && c.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
        return n;
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_cancel is not null) { _cancel.Cancel(); return; }
        if (_places.ElementAtOrDefault(PlaceBox.SelectedIndex) is { } place) await Search(place);
    }

    internal async Task Search(DiskNode place)
    {
        bool similar = Similar;
        long minimum = Sizes[SizeBox.SelectedIndex].Bytes;
        var cancel = _cancel = new CancellationTokenSource();
        var progress = _progress = new DuplicateProgress();
        var pictureProgress = _pictureProgress = new SimilarProgress();
        var pictures = new Dictionary<DiskNode, Picture>();
        var read = ReadPicture;
        SearchButton.Content = T("Cancel");
        Show([]);
        Bar.Visibility = Visibility.Visible;
        _timer.Start();
        try
        {
            var groups = await Task.Run(() => similar ? new SimilarFinder(_session.Guard, read).Find(place, pictureProgress, pictures, cancel.Token)
                : new DuplicateFinder(_session.Guard).Find(place, minimum, progress, cancel.Token));
            if (cancel.IsCancellationRequested) throw new OperationCanceledException();
            _timer.Stop();
            _pictures = pictures;
            Show(groups);
            if (similar)
                Summary.Text = (groups.Count == 0 ? T("No similar pictures here.") : T("{0} groups of similar pictures, the best one first. The others take {1}.", Format.Count(groups.Count), Format.Bytes(groups.Sum(g => g.Wasted))))
                    + (pictureProgress.Failed > 0 ? " " + T("{0} could not be read as pictures.", Format.Files(pictureProgress.Failed)) : "");
            else Summary.Text = groups.Count == 0 ? T("No duplicates of this size here.")
                : T("{0} sets of equal files. Keeping one of each would free {1}.", Format.Count(groups.Count), Format.Bytes(groups.Sum(g => g.Wasted)));
        }
        catch (OperationCanceledException) { if (similar == Similar) Summary.Text = T("Search cancelled."); }
        finally
        {
            _timer.Stop();
            Bar.Visibility = Visibility.Collapsed;
            SearchButton.Content = SearchText;
            cancel.Dispose();
            _cancel = null;
        }
    }

    internal void Show(List<DuplicateGroup> groups)
    {
        _groups = groups;
        _rows = [];
        var lines = new List<object>();
        foreach (var g in groups)
        {
            lines.Add(new GroupRow(Similar ? T("{0} similar pictures", Format.Count(g.Copies.Count)) : T("{0} equal files of {1}", Format.Count(g.Copies.Count), Format.Bytes(g.FileSize)), T("{0} can go", Format.Bytes(g.Wasted))));
            foreach (var f in g.Copies)
            {
                string path = f.FullPath;
                var row = Similar ? new PictureRow(path, f, _session.Guard.CheckName(path), _pictures.GetValueOrDefault(f), LoadThumbnail)
                    : new TickRow(path, f.Size, f.ModifiedTime, _session.Guard.CheckName(path), f);
                row.PropertyChanged += (_, _) => Ticked(g, row);
                _rows[f] = row;
                lines.Add(row);
            }
        }
        List.ItemsSource = lines;
        TickButton.Visibility = groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Count();
    }

    /// <summary>One copy always stays: ticking the last one takes the tick off again.</summary>
    private void Ticked(DuplicateGroup group, TickRow row)
    {
        if (_bulk) return; // counted once at the end
        if (row.Ticked && group.Copies.All(c => _rows[c].Ticked))
        {
            Dispatcher.BeginInvoke(() => row.Ticked = false);
            Summary.Text = Similar ? T("One picture of each group always stays.") : T("One copy of each file always stays.");
            return;
        }
        Count();
    }

    private void Count()
    {
        var ticked = _rows.Values.Where(r => r.Ticked).ToList();
        Chosen.Text = ticked.Count == 0 ? "" : T("{0} chosen, {1}", Format.Files(ticked.Count), Format.Bytes(ticked.Sum(r => r.Bytes)));
        MoveButton.IsEnabled = ticked.Count > 0;
    }

    internal void Tick_Click(object sender, RoutedEventArgs e)
    {
        _bulk = true;
        foreach (var g in _groups)
        {
            _rows[g.Copies[0]].Ticked = false; // copies are sorted: the oldest file or the best picture first
            foreach (var f in g.Copies.Skip(1)) _rows[f].Ticked = true;
        }
        _bulk = false;
        Count();
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && List.SelectedItem is TickRow row) { row.Ticked = !row.Ticked; Speech.Say(List, row.CanTick ? row.Ticked ? T("chosen") : T("not chosen") : row.Note); e.Handled = true; }
    }

    private void List_DoubleClick(object sender, MouseButtonEventArgs e) { if (Similar && e.OriginalSource is not System.Windows.Shapes.Shape) Open_Click(sender, e); }

    private void Open_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is PictureRow r) Session.OpenPicture(r.Path); }

    private void Explorer_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is TickRow r) Session.ShowInExplorer(r.Path); }

    private async void Move_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _rows.Where(r => r.Value.Ticked).Select(r => r.Key).ToHashSet();
        var groups = _groups;
        bool similar = Similar;
        MoveButton.IsEnabled = TickButton.IsEnabled = List.IsEnabled = FileView.IsEnabled = PictureView.IsEnabled = false;
        Summary.Text = T("Checking the chosen files once more…");
        List<DiskNode> safe;
        var cancel = _cancel = new CancellationTokenSource();
        var progress = _progress = new DuplicateProgress();
        SearchButton.Content = T("Cancel");
        Bar.IsIndeterminate = true;
        Bar.Visibility = Visibility.Visible;
        _checking = true;
        if (!similar) _timer.Start();
        try { safe = await Task.Run(() => similar ? SimilarFinder.SafeToRemove(groups, chosen.Contains) : DuplicateFinder.SafeToRemove(groups, chosen.Contains, cancel.Token, progress)); }
        catch (OperationCanceledException) { if (ReferenceEquals(groups, _groups)) Summary.Text = T("Search cancelled."); return; }
        finally
        {
            _timer.Stop();
            _checking = false;
            Bar.Visibility = Visibility.Collapsed;
            SearchButton.Content = SearchText;
            cancel.Dispose();
            _cancel = null;
            TickButton.IsEnabled = List.IsEnabled = FileView.IsEnabled = PictureView.IsEnabled = true;
            Count();
        }
        if (!ReferenceEquals(groups, _groups)) return; // a new scan came in between
        Summary.Text = safe.Count == chosen.Count ? similar ? "" : T("{0} checked, all still have an equal copy.", Format.Files(safe.Count))
            : T("{0} changed since the search or have no other copy left, and stay where they are.", Format.Files(chosen.Count - safe.Count));

        var moved = _session.ReviewAndMove(Window.GetWindow(this)!, similar ? Mark("Similar pictures") : Mark("Duplicates"), safe.Select(f => _rows[f].ToCandidate()));
        if (moved.Count == 0) return;
        Show(groups.Select(g => g with { Copies = g.Copies.Where(c => !moved.Contains(_rows[c].Path)).ToList() }).Where(g => g.Copies.Count > 1).ToList());
    }
}
