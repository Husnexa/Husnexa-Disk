using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Explain;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Pages;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk;

public partial class MainWindow : Window
{
    public Session Session { get; }
    public MapPage Map { get; }
    public LargePage Large { get; }
    public DuplicatesPage Same { get; }
    public ChangesPage Changes { get; }
    public CleanPage Clean { get; }
    public PcPage Pc { get; }
    public UndoPage Undo { get; }
    private readonly UserControl[] _pages;
    private UndoEntry? _last;
    private readonly bool _ready;

    public MainWindow() : this(new Session()) { }

    public MainWindow(Session session)
    {
        Session = session;
        InitializeComponent();
        TextSize.Follow(this, Body, 905, 500);
        // A maximized window reaches a little over the edge of the screen; without this the top of the logo would be cut off.
        StateChanged += (_, _) => Root.Margin = new Thickness(0, WindowState == WindowState.Maximized ? 8 : 0, 0, 0);
        Maker.Text = T("Developed by {0}", "M. Husnan");
        VersionText.Text = "Husnexa Disk " + typeof(MainWindow).Assembly.GetName().Version!.ToString(3);
        FlowDirection = Words.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        LanguageBox.ItemsSource = Words.Languages.Select(l => l.Name).ToList();
        LanguageBox.SelectedIndex = Array.FindIndex(Words.Languages, l => l.Code == Words.Language);
        _ready = true;
        Updates.Use(session);
        _pages = [Map = new(session), Large = new(session), Same = new(session), Changes = new(session), Clean = new(session), Pc = new(session), Undo = new(session)];
        foreach (var p in _pages) { p.Visibility = Visibility.Collapsed; PageHost.Children.Add(p); }
        MapTab.IsChecked = true;
        Map.Navigated += Remember;
        Pc.Navigated += Remember;
        session.ScanChanged += ForgetGone;
        session.Moved += (_, _) => ForgetGone();
        _trail.Visit(new Place(0, Map.Where, 0));
        SourceInitialized += (_, _) => { Look.TitleBar(this); Look.NameInHeader(this); };
        Look.Changed += NameTheme;
        Closed += (_, _) => Look.Changed -= NameTheme;
        NameTheme();
        session.Moved += ShowNotice;
        session.JunkFound += () => { Clean.Start(); CleanTab.IsChecked = true; };
        session.CompareWith += since => { Changes.Choose(since); ChangesTab.IsChecked = true; };
        session.Go += place =>
        {
            if (place == Help.Apps) Pc.AppsTab.IsChecked = true;
            (place switch { Help.CleanUp => CleanTab, Help.Apps => PcTab, Help.LargeFiles => LargeTab, Help.Undo => UndoTab, _ => MapTab }).IsChecked = true;
        };
    }

    private void NameTheme()
    {
        ThemeButton.Content = Look.IsDark ? T("Light theme") : T("Dark theme");
        ThemeButton.IsEnabled = !Look.IsContrast; // Windows chooses the colours then
    }
    private void Theme_Click(object sender, RoutedEventArgs e) => Look.Toggle();

    /// <summary>Texts are read when a window is built, so a new window with the same scan takes over.</summary>
    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || LanguageBox.SelectedIndex < 0) return;
        Look.SetLanguage(Words.Languages[LanguageBox.SelectedIndex].Code);
        Session.ChangeWindow(() =>
        {
            var next = new MainWindow(Session) { WindowStartupLocation = WindowStartupLocation.Manual, Left = Left, Top = Top, Width = Width, Height = Height };
            Application.Current.MainWindow = next;
            next.Show();
            next.WindowState = WindowState;
        });
        Close();
    }

    /// <summary>The folder that was dragged here, or the folder of a file.</summary>
    internal static string? FolderFrom(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return null;
        return Directory.Exists(paths[0]) ? paths[0] : File.Exists(paths[0]) ? Path.GetDirectoryName(paths[0]) : null;
    }

    private void Folder_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = Map.IsBusy ? DragDropEffects.None : DragDropEffects.Link & e.AllowedEffects;
        if (e.Effects == DragDropEffects.None && !Map.IsBusy) e.Effects = DragDropEffects.Copy & e.AllowedEffects;
        e.Handled = true;
    }

    private void Folder_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        if (Map.IsBusy || FolderFrom(e.Data) is not { } folder) return;
        MapTab.IsChecked = true;
        Activate();
        Map.StartScan(folder);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        int chosen = int.Parse((string)((FrameworkElement)sender).Tag);
        for (int i = 0; i < _pages.Length; i++) _pages[i].Visibility = i == chosen ? Visibility.Visible : Visibility.Collapsed;
        Remember();
    }

    // ---------- back and forward ----------

    /// <summary>What is on the screen: the tab and what is open in it.</summary>
    private sealed record Place(int Tab, MapPlace? Map, int Pc);
    private readonly Trail<Place> _trail = new();
    private bool _remembering;

    /// <summary>Waits until the click is through, because one click can change the tab and the folder.</summary>
    private void Remember()
    {
        if (_remembering) return;
        _remembering = true;
        Dispatcher.BeginInvoke(() =>
        {
            _remembering = false;
            int tab = Array.FindIndex(_pages, p => p.Visibility == Visibility.Visible);
            if (tab == 0 && Map.IsBusy) return; // a running scan is no place to go back to
            _trail.Visit(new Place(tab, tab == 0 ? Map.Where : null, tab == 5 ? Pc.Chosen : 0));
            ShowArrows();
        });
    }

    private void ForgetGone()
    {
        _trail.Keep(p => p.Map?.Folder is not { } folder || Session.Scan is { } scan && folder.IsInside(scan.Root));
        Remember();
        ShowArrows();
    }

    private void ShowArrows() => (BackButton.IsEnabled, ForwardButton.IsEnabled) = (_trail.CanGoBack, _trail.CanGoForward);

    internal void Back()
    {
        if (PcTab.IsChecked == true && Pc.Chosen == 0 && Pc.Apps.CloseLeftovers()) return;
        if (_trail.CanGoBack) Show(_trail.Back());
    }
    internal void Forward() { if (_trail.CanGoForward) Show(_trail.Forward()); }

    private void Show(Place place)
    {
        if (place.Map is { } map) Map.GoTo(map);
        if (place.Tab == 5) Pc.Choose(place.Pc);
        new[] { MapTab, LargeTab, SameTab, ChangesTab, CleanTab, PcTab, UndoTab }[place.Tab].IsChecked = true;
        ShowArrows();
    }

    internal void Tell(string text) => ShowNotice(text, null);

    private async void Look_Click(object sender, RoutedEventArgs e)
    {
        LookLink.IsEnabled = false;
        Tell(T("Looking for a new version…"));
        bool? newer = await Updates.LookAsync();
        LookLink.IsEnabled = true;
        if (newer == true) Notice.Visibility = Visibility.Collapsed;
        else Tell(newer is null ? T("GitHub could not be reached. Is this PC online?") : T("This is the latest version."));
    }

    private void Maker_Click(object sender, RoutedEventArgs e) => Session.OpenMaker();
    private void Back_Click(object sender, RoutedEventArgs e) => Back();
    private void Forward_Click(object sender, RoutedEventArgs e) => Forward();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        bool alt = Keyboard.Modifiers == ModifierKeys.Alt;
        if (e.Key == Key.BrowserBack || alt && e.SystemKey == Key.Left) { Back(); e.Handled = true; }
        else if (e.Key == Key.BrowserForward || alt && e.SystemKey == Key.Right) { Forward(); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>The two side buttons of a mouse.</summary>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1) { Back(); e.Handled = true; }
        else if (e.ChangedButton == MouseButton.XButton2) { Forward(); e.Handled = true; }
        base.OnPreviewMouseDown(e);
    }

    private void ShowNotice(string text, UndoEntry? entry)
    {
        _last = entry;
        NoticeText.Text = entry is null or { ToOtherDrive: true } ? text : text + " " + T("The space comes free when the Recycle Bin is emptied.");
        NoticeUndo.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
        Notice.Visibility = Visibility.Visible;
    }

    private void NoticeUndo_Click(object sender, RoutedEventArgs e) { if (_last is { } entry) Session.Undo(entry, this); }
    private void NoticeClose_Click(object sender, RoutedEventArgs e) => Notice.Visibility = Visibility.Collapsed;
}
