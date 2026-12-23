using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Safety;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public sealed class JunkHeader : INotifyPropertyChanged
{
    private readonly JunkGroup _group;
    private bool _bulk;
    public List<TickRow> Rows { get; }
    public bool IsOpen { get; set; }

    public JunkHeader(JunkGroup group, Session session)
    {
        _group = group;
        Rows = group.Items.Select(i => new TickRow(i.Path, i.Bytes, i.Modified, group.IsLocked ? new SafetyAnswer(Verdict.Blocked, T("In use by another program")) : session.Guard.CheckName(i.Path) is var a && a.IsBlocked ? a : default)).ToList();
        foreach (var r in Rows)
        {
            r.Ticked = group.TickedAtStart;
            r.PropertyChanged += (_, _) => { if (!_bulk) Tell(); };
        }
    }

    public bool IsEmptyFolders => _group.IsEmptyFolders;
    public bool IsPrivate => _group.IsPrivate;
    public bool CanTick => !_group.IsLocked;
    public string Title => _group.Title;
    public string Explanation => _group.Explanation;
    public string? Notice => _group.Notice;
    public Visibility NoticeVisibility => Notice is null ? Visibility.Collapsed : Visibility.Visible;
    public string Size => IsEmptyFolders ? "" : Format.Bytes(_group.Bytes);
    public string OpenText => IsOpen ? T("Hide list") : T("Show {0}", Format.Items(Rows.Count));

    public override string ToString() => Speech.Join(Title, Size, Explanation, Notice, Ticked == true ? T("chosen") : "");

    public bool? Ticked
    {
        get { int n = Rows.Count(r => r.Ticked); return n == 0 ? false : n == Rows.Count ? true : null; }
        set
        {
            _bulk = true;
            foreach (var r in Rows) r.Ticked = value == true;
            _bulk = false;
            Tell();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Tell() => PropertyChanged?.Invoke(this, new(nameof(Ticked)));
}

/// <summary>The line above the groups that hold traces of the user.</summary>
public sealed class PrivacyTitle
{
    public override string ToString() => T("Privacy");
}

public partial class CleanPage : UserControl
{
    private readonly Session _session;
    private List<JunkHeader> _groups = [];
    private CancellationTokenSource? _cancel;

    private bool _looked;

    public CleanPage(Session session)
    {
        _session = session;
        InitializeComponent();
        // Looking changes nothing, so the page starts by itself the first time it is opened.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !_looked) Start();
        };
    }

    private void Search_Click(object sender, RoutedEventArgs e) => Search();

    private async void Search()
    {
        if (_cancel is not null) { _cancel.Cancel(); return; }
        var cancel = _cancel = new CancellationTokenSource();
        SearchButton.Content = T("Cancel");
        Bar.Visibility = Visibility.Visible;
        Show([]);
        _looked = true;
        Found.Text = T("Looking for files you may not need…");
        Summary.Text = T("Finds temporary files, caches, crash reports, old downloads and traces of your activity. The Windows folder and installed programs are never touched.");
        try { Show(await Task.Run(() => _session.FindJunk(cancel.Token))); }
        catch (OperationCanceledException) { Found.Text = T("Files you may not need"); Summary.Text = T("Search cancelled."); }
        finally
        {
            Bar.Visibility = Visibility.Collapsed;
            SearchButton.Content = T("Look again");
            cancel.Dispose();
            _cancel = null;
        }
    }

    /// <summary>With the list the search after the scan made, or with a new search. One that runs here goes on.</summary>
    internal void Start()
    {
        if (_cancel is not null) return;
        if (_session.JunkKnown is { } known) Show(known); else Search();
    }

    internal void Show(List<JunkGroup> groups)
    {
        _groups = groups.ConvertAll(g => new JunkHeader(g, _session));
        foreach (var g in _groups) g.PropertyChanged += (_, _) => Count();
        _looked = true;
        Found.Text = groups.Count == 0 ? T("Nothing to clean up") : T("Files you may not need: {0}", Format.Bytes(groups.Sum(g => g.Bytes)));
        Summary.Text = groups.Count == 0 ? "" : T("Tick what should go. Nothing is removed before you confirm it.");
        var empty = _groups.Find(g => g.IsEmptyFolders);
        EmptyLink.Visibility = empty is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyLink.Content = empty is null ? null : $"{empty.Title} ({Format.Count(empty.Rows.Count)})";
        Lines();
        Count();
    }

    /// <summary>They take no space, so their list is far down; this goes straight to it.</summary>
    internal void Empty_Click(object sender, RoutedEventArgs e)
    {
        if (_groups.Find(g => g.IsEmptyFolders) is not { } empty) return;
        empty.IsOpen = true;
        Lines();
        List.SelectedItem = empty;
        List.ScrollIntoView(_groups[^1]); // from below, so that the list itself ends up at the top
        List.UpdateLayout();
        List.ScrollIntoView(empty);
    }

    private void Lines()
    {
        var lines = new List<object>();
        foreach (var g in _groups) { if (g.IsPrivate && !lines.OfType<PrivacyTitle>().Any()) lines.Add(new PrivacyTitle()); lines.Add(g); if (g.IsOpen) lines.AddRange(g.Rows); }
        List.ItemsSource = lines;
    }

    private void Count()
    {
        var ticked = _groups.SelectMany(g => g.Rows).Where(r => r.Ticked).ToList();
        Chosen.Text = ticked.Count == 0 ? "" : T("{0} chosen, {1}", Format.Items(ticked.Count), Format.Bytes(ticked.Sum(r => r.Bytes)));
        MoveButton.IsEnabled = ticked.Count > 0;
    }

    private void Open_Click(object sender, RoutedEventArgs e) => Open((JunkHeader)((FrameworkElement)sender).DataContext);

    private void Open(JunkHeader group)
    {
        group.IsOpen = !group.IsOpen;
        Lines();
        List.ScrollIntoView(group);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && List.SelectedItem is TickRow row) { row.Ticked = !row.Ticked; Speech.Say(List, row.CanTick ? row.Ticked ? T("chosen") : T("not chosen") : row.Note); e.Handled = true; }
    }

    private void Explorer_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is TickRow r) Session.ShowInExplorer(r.Path); }

    private void Windows_Click(object sender, RoutedEventArgs e) => Session.OpenWindowsStorage();

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _groups.SelectMany(g => g.Rows.Where(r => r.Ticked).Select(r => r.ToCandidate() with { MustBeEmpty = g.IsEmptyFolders }));
        if (_session.ReviewAndMove(Window.GetWindow(this)!, Mark("Clean up"), chosen).Count > 0) Search();
    }
}
