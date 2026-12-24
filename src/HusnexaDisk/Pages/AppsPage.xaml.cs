using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Apps;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Safety;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public sealed class AppRow(InstalledApp app)
{
    public InstalledApp App { get; } = app;
    public string Name => Ltr(App.Name);
    public string About => Ltr(string.Join("   ", new[] { App.Publisher, App.Version }.Where(s => s.Length > 0)));
    public override string ToString() => Speech.Join(Name, Size, Date, About);
    public string Date => App.Installed?.ToString("d") ?? "";
    public string Size => App.Bytes > 0 ? Format.Bytes(App.Bytes) : "";
}

/// <summary>Starts an app's own uninstaller and, once the app is gone, lists the folders it left behind.</summary>
public partial class AppsPage : UserControl
{
    private readonly Session _session;
    private readonly AppList _list = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private List<InstalledApp> _apps = [];
    private List<TickRow> _left = [];
    private InstalledApp? _going;
    private bool _read;

    public AppsPage(Session session)
    {
        _session = session;
        InitializeComponent();
        SortBox.ItemsSource = new[] { T("Largest first"), T("By name"), T("Newest first") };
        SortBox.SelectedIndex = 0;
        IsVisibleChanged += (_, _) => { if (IsVisible && !_read) Read(); };
        _timer.Tick += (_, _) => Look();
        Unloaded += (_, _) => _timer.Stop();
    }

    private async void Read()
    {
        _read = true;
        Show(await Task.Run(_list.Read));
    }

    internal void Show(List<InstalledApp> apps)
    {
        _read = true;
        _apps = apps;
        Fill();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => Fill();

    private void Fill()
    {
        if (SortBox is null || List is null) return;
        string words = Search.Text.Trim();
        var shown = _apps.Where(a => a.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase) || a.Publisher.Contains(words, StringComparison.CurrentCultureIgnoreCase));
        shown = SortBox.SelectedIndex switch { 0 => shown.OrderByDescending(a => a.Bytes), 2 => shown.OrderByDescending(a => a.Installed), _ => shown };
        var rows = shown.Select(a => new AppRow(a)).ToList();
        List.ItemsSource = rows;
        Summary.Text = !_read ? "" : rows.Count == 0 && _apps.Count > 0 ? T("No app has this name.")
            : T("{0} apps. Sizes are what the apps report; some report none. Microsoft Store apps are not listed.", Format.Count(rows.Count));
    }

    private void ShowOnly(UIElement panel)
    {
        foreach (UIElement p in new UIElement[] { ListPanel, WaitPanel, LeftPanel }) p.Visibility = p == panel ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Drivers and shared parts: other things on the PC may stop working without them.</summary>
    internal static bool IsShared(InstalledApp app) =>
        new[] { "driver", "redistributable", "runtime", ".net", "asp.net", "framework", "chipset", "firmware" }.Any(w => app.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var app = ((AppRow)((FrameworkElement)sender).DataContext).App;
        var window = Window.GetWindow(this)!;
        string question = T("Uninstall {0}?", app.Name) + "\n\n"
            + T("The app's own uninstaller does the work. This cannot be undone here: to get the app back, you have to install it again.");
        if (IsShared(app)) question += "\n\n" + T("Careful: this looks like a driver or a part that other programs need. They may stop working without it.");
        if (Say.Ask(window, question, true)) Start(app, window);
    }

    internal void Start(InstalledApp app, Window window)
    {
        try { Process.Start(new ProcessStartInfo(app.File, app.Arguments) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception x)
        {
            if (x.NativeErrorCode != 1223) Say.Problem(window, T("The uninstaller could not be started:") + "\n\n" + x.Message); // 1223: the user said No to Windows
            return;
        }
        _going = app;
        WaitTitle.Text = T("Uninstalling {0}", app.Name);
        WaitText.Text = T("Follow the steps in the uninstaller's own window. When the app is gone, this page looks for folders it left behind.");
        ShowOnly(WaitPanel);
        _timer.Start();
    }

    private async void Look()
    {
        if (_going is not { } app || _list.IsInstalled(app)) return;
        _timer.Stop();
        _going = null;
        WaitText.Text = T("Looking for folders it left behind…");
        var (apps, left) = await Task.Run(() =>
        {
            var now = _list.Read();
            return (now, LeftoverFinder.Find(app, now, LeftoverFinder.Places, CancellationToken.None));
        });
        Show(apps);
        ShowLeft(app, left);
    }

    /// <summary>The app never touches the folders of installed programs, also not when one of them was forgotten there.</summary>
    private SafetyAnswer Answer(string path) => _session.Guard.CheckName(path) is { IsBlocked: false } free ? free
        : new(Verdict.Blocked, T("Protected place: only you can remove it, in Explorer"));

    internal void ShowLeft(InstalledApp app, List<JunkItem> items)
    {
        _left = items.ConvertAll(i => new TickRow(i.Path, i.Bytes, i.Modified, Answer(i.Path)));
        foreach (var r in _left) r.PropertyChanged += (_, _) => Count();
        LeftList.ItemsSource = _left;
        LeftTitle.Text = items.Count == 0 ? T("{0} is gone and left no folders behind", app.Name) : T("{0} is gone but left folders behind", app.Name);
        LeftText.Text = items.Count == 0 ? "" : T("They can hold your settings, projects or saved games of this app, so nothing is ticked. Folders shared with other apps are not listed.");
        ShowOnly(LeftPanel);
        Count();
    }

    private void Count() => MoveButton.IsEnabled = _left.Exists(r => r.Ticked);

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        var moved = _session.ReviewAndMove(Window.GetWindow(this)!, Mark("App leftovers"), _left.Where(r => r.Ticked).Select(r => r.ToCandidate()));
        _left.RemoveAll(r => moved.Contains(r.Path));
        LeftList.ItemsSource = _left.ToList();
        Count();
    }

    /// <summary>The arrow of the window: from the leftovers back to the list first.</summary>
    internal bool CloseLeftovers()
    {
        if (LeftPanel.Visibility != Visibility.Visible) return false;
        Back_Click(this, new RoutedEventArgs());
        return true;
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        _going = null;
        ShowOnly(ListPanel);
        Read();
    }

    private void Explorer_Click(object sender, RoutedEventArgs e) { if (LeftList.SelectedItem is TickRow r) Session.ShowInExplorer(r.Path); }
}
