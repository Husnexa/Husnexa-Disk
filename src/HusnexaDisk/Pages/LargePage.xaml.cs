using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Explain;
using HusnexaDisk.Core.Clean;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public partial class LargePage : UserControl
{
    private static readonly (string Text, long Bytes)[] Sizes =
        [(Mark("All sizes"), 0), (Mark("Over 10 MB"), 10L << 20), (Mark("Over 100 MB"), 100L << 20), (Mark("Over 500 MB"), 500L << 20), (Mark("Over 1 GB"), 1L << 30), (Mark("Over 5 GB"), 5L << 30)];

    private readonly Session _session;
    private List<TickRow> _rows = [];
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private int _run, _sizeBefore = 2;
    private bool _searching;

    public LargePage(Session session)
    {
        _session = session;
        InitializeComponent();
        SizeBox.ItemsSource = Sizes.Select(s => T(s.Text)).ToList();
        KindBox.ItemsSource = new[] { T("All kinds") }.Concat(Enum.GetValues<FileKind>().Select(FileKinds.Label)).ToList();
        SizeBox.SelectedIndex = _sizeBefore;
        KindBox.SelectedIndex = 0;
        _typing.Tick += (_, _) => { _typing.Stop(); Fill(); };
        session.ScanChanged += Fill;
        session.Moved += (_, _) => Fill();
    }

    private void Choose_Click(object sender, RoutedEventArgs e) => _session.GoTo(Help.None);

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => Fill();

    /// <summary>A name is looked for among files of every size; without one, the size chosen before comes back.</summary>
    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        bool searching = !string.IsNullOrWhiteSpace(Search.Text);
        if (searching && !_searching) { _sizeBefore = SizeBox.SelectedIndex; SizeBox.SelectedIndex = 0; }
        else if (!searching && _searching && SizeBox.SelectedIndex == 0) SizeBox.SelectedIndex = _sizeBefore;
        _searching = searching;
        _typing.Stop();
        _typing.Start();
    }

    private async void Fill()
    {
        if (_session.Scan is not { } scan || SizeBox.SelectedIndex < 0 || KindBox.SelectedIndex < 0) return;
        Empty.Visibility = Visibility.Collapsed;
        Body.Visibility = Visibility.Visible;
        int run = ++_run;
        long minimum = Sizes[SizeBox.SelectedIndex].Bytes;
        FileKind? kind = KindBox.SelectedIndex == 0 ? null : (FileKind)(KindBox.SelectedIndex - 1);
        string name = Search.Text;
        var rows = await Task.Run(() => LargeFiles.Find(scan.Root, minimum, kind, name: name)
            .ConvertAll(f => { string p = f.FullPath; return new TickRow(p, f.Allocated, f.ModifiedTime, _session.Guard.CheckName(p), f); }));
        if (run != _run) return;
        _rows = rows;
        foreach (var r in rows) r.PropertyChanged += (_, _) => Count();
        List.ItemsSource = rows;
        Summary.Text = rows.Count == 0 ? T("No file on this scan matches.")
            : T("{0}, {1}", rows.Count == 1000 ? T("The 1,000 largest") : Format.Files(rows.Count), Format.Bytes(rows.Sum(r => r.Bytes)));
        Count();
    }

    private void Count()
    {
        var ticked = _rows.FindAll(r => r.Ticked);
        Chosen.Text = ticked.Count == 0 ? "" : T("{0} chosen, {1}", Format.Files(ticked.Count), Format.Bytes(ticked.Sum(r => r.Bytes)));
        MoveButton.IsEnabled = ticked.Count > 0;
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && List.SelectedItem is TickRow row) { row.Ticked = !row.Ticked; Speech.Say(List, row.CanTick ? row.Ticked ? T("chosen") : T("not chosen") : row.Note); e.Handled = true; }
    }

    private void Explorer_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is TickRow r) Session.ShowInExplorer(r.Path); }

    private void Move_Click(object sender, RoutedEventArgs e) =>
        _session.ReviewAndMove(Window.GetWindow(this)!, Mark("Large files"), _rows.Where(r => r.Ticked).Select(r => r.ToCandidate()));
}
