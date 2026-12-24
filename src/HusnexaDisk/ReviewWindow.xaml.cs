using System.ComponentModel;
using System.IO;
using System.Windows;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Cloud;
using HusnexaDisk.Core.Safety;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk;

public sealed record ReviewRow(string Path, string Size, string Note)
{
    public override string ToString() => Speech.Join(Path, Size, Note);
}

/// <summary>The full list before anything is moved, then the progress, then what did not work and why.</summary>
public partial class ReviewWindow : Window
{
    private const string CleanUp = "Clean up";
    private readonly Session _session;
    private readonly List<Candidate> _items;
    private readonly string _what;
    private CancellationTokenSource? _running;

    /// <summary>What was moved so far; also there when something went wrong in the middle.</summary>
    internal UndoNotes? Notes { get; private set; }

    /// <summary>null until the user has confirmed.</summary>
    public List<MoveOutcome>? Outcomes { get; private set; }

    /// <summary>The user chose to delete instead of moving to the Recycle Bin.</summary>
    public bool ForGood { get; private set; }

    /// <summary>The folder on another drive, when the user chose that.</summary>
    public string? Target { get; private set; }

    public ReviewWindow(Session session, string what, List<Candidate> items)
    {
        _session = session;
        _items = items;
        _what = what;
        InitializeComponent();
        FlowDirection = Words.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        SourceInitialized += (_, _) => Look.TitleBar(this);
        TextSize.Follow(this, Root, 690, 370);

        var answers = items.ConvertAll(i => session.Guard.CheckName(i.Path));
        int careful = answers.Count(a => a.Verdict == Verdict.Careful);
        Heading.Text = T("Remove {0} ({1})?", Format.Items(items.Count), Format.Bytes(items.Sum(i => i.Bytes)));
        Explain.Text = T("From the Recycle Bin you can put them back on the Undo tab until it is emptied. What is deleted for good cannot come back.");
        var cloud = session.CloudPlaces();
        bool[] synced = [.. items.Select(i => CloudList.Touches(i.Path, cloud))];
        var warnings = new List<string>();
        if (synced.Count(s => s) is > 0 and var inCloud)
            warnings.Add(inCloud == 1 ? T("One item is in a cloud folder. Removing it here also removes it online and from your other devices.")
                : T("{0} are in cloud folders. Removing them here also removes them online and from your other devices.", Format.Items(inCloud)));
        if (careful > 0 && what != CleanUp)
            warnings.Add(careful == 1 ? T("One item belongs to an app on this PC. The app may lose settings or have to load data again.")
                : T("{0} belong to apps on this PC. The apps may lose settings or have to load data again.", Format.Items(careful)));
        WarningText.Text = string.Join("\n", warnings);
        if (warnings.Count > 0) Warning.Visibility = Visibility.Visible;
        // The user's own files can live elsewhere; leftovers and second copies are not worth the room.
        if (what is ("Large files" or "Chosen on the map" or "Similar pictures") && HasOtherDrive(items)) Away.Visibility = Visibility.Visible;
        List.ItemsSource = items.Zip(answers, synced).Select(x => new ReviewRow(Ltr(x.First.Path), Format.Bytes(x.First.Bytes),
            x.Second.IsBlocked ? T("Protected, stays") : x.Second.Verdict == Verdict.Careful && what != CleanUp ? T("App data") : x.Third ? T("Cloud folder") : "")).ToList();
    }

    private static bool HasOtherDrive(List<Candidate> items) => DriveInfo.GetDrives().Any(d => d.DriveType is (DriveType.Fixed or DriveType.Removable) && d.IsReady
        && !items.Exists(i => d.Name.Equals(Path.GetPathRoot(i.Path), StringComparison.OrdinalIgnoreCase)));

    private void Go_Click(object sender, RoutedEventArgs e) => Run(false);

    private void Away_Click(object sender, RoutedEventArgs e)
    {
        if (Outcomes is not null || _running is not null) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = T("Folder on another drive") };
        if (dialog.ShowDialog(this) != true) return;
        string target = dialog.FolderName;
        if (new DriveMover(_session.Guard).Problem(target, _items.ConvertAll(i => new MoveRequest(i.Path, i.Bytes))) is { } problem) { Say.Info(this, problem); return; }
        if (!Say.Ask(this, T("Move {0} ({1}) to this folder?", Format.Items(_items.Count), Format.Bytes(_items.Sum(i => i.Bytes))) + "\n" + Ltr(target) + "\n\n"
            + T("Each file is copied and compared before the original is removed. The Undo tab can bring them back as long as that drive is connected."))) return;
        Target = target;
        Run(false);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Outcomes is not null || _running is not null) return;
        if (Say.Ask(this, T("Delete {0} ({1}) for good?", Format.Items(_items.Count), Format.Bytes(_items.Sum(i => i.Bytes))) + "\n\n"
            + T("They do not go to the Recycle Bin. Neither this app nor Windows can bring them back."), true)) Run(true);
    }

    private async void Run(bool forGood)
    {
        if (Outcomes is not null || _running is not null) return;
        ForGood = forGood;
        _running = new CancellationTokenSource();
        Go.IsEnabled = Delete.IsEnabled = Away.IsEnabled = false;
        Leave.Content = T("Stop");
        Bar.Maximum = Target is null ? _items.Count : 1;
        Bar.Visibility = Visibility.Visible;
        var progress = new Progress<int>(n => Bar.Value = n);
        var requests = _items.ConvertAll(i => new MoveRequest(i.Path, i.Bytes, i.MustBeEmpty));
        if (!forGood) Notes = _session.Log.Begin(_what);
        try
        {
            Outcomes = await (Target is not null ? new DriveMover(_session.Guard).MoveAsync(requests, Target, new Progress<double>(p => Bar.Value = p), _running.Token, Notes!.Add)
                : forGood ? new PermanentDelete(_session.Guard).DeleteAsync(requests, progress, _running.Token)
                : _session.Bin.MoveAsync(requests, progress, _running.Token, Notes!.Add));
        }
        finally { _running.Dispose(); _running = null; }

        var stayed = Outcomes.FindAll(o => !o.Moved);
        if (stayed.Count == 0) { Close(); return; }
        int moved = Outcomes.Count - stayed.Count;
        bool partly = stayed.Exists(o => o.Partial);
        Heading.Text = partly ? forGood ? T("Not everything was deleted") : T("Not everything was moved")
            : moved == 0 ? forGood ? T("Nothing was deleted") : T("Nothing was moved")
            : T(forGood ? Mark("{0} deleted, {1} stayed") : Mark("{0} moved, {1} stayed"), Format.Items(moved), Format.Items(stayed.Count));
        Explain.Text = partly ? T("These items are still there, some of them only in part. Scan again to see the right sizes:") : T("These items are still where they were:");
        Warning.Visibility = Visibility.Collapsed;
        List.ItemsSource = stayed.ConvertAll(o => new ReviewRow(Ltr(o.Path), Format.Bytes(o.Bytes), o.Problem!));
        Bar.Visibility = Visibility.Hidden;
        Go.Visibility = Delete.Visibility = Away.Visibility = Visibility.Collapsed;
        Leave.Content = T("Close");
        Leave.IsEnabled = true;
    }

    private void Leave_Click(object sender, RoutedEventArgs e)
    {
        if (_running is null) { Close(); return; }
        _running.Cancel();
        Leave.IsEnabled = false;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing in the middle would lose the undo list, so the current item is finished first.
        if (_running is not null) { e.Cancel = true; _running.Cancel(); Leave.IsEnabled = false; }
        base.OnClosing(e);
    }
}
