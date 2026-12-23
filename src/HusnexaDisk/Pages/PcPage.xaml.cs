using System.Windows;
using System.Windows.Controls;

namespace HusnexaDisk.Pages;

/// <summary>What concerns the whole PC and not one drive: apps, startup, right-click menu, cloud folders, settings of Windows, monitor.</summary>
public partial class PcPage : UserControl
{
    public AppsPage Apps { get; }
    public StartupPage Startup { get; }
    public MenuPage Menu { get; }
    public CloudPage Cloud { get; }
    public MonitorPage Monitor { get; }
    public WindowsPage Settings { get; }
    private readonly UserControl[] _pages;

    public PcPage(Session session)
    {
        InitializeComponent();
        _pages = [Apps = new(session), Startup = new(), Menu = new(), Cloud = new(), Monitor = new(), Settings = new()];
        foreach (var p in _pages) { p.Visibility = Visibility.Collapsed; Host.Children.Add(p); }
        AppsTab.IsChecked = true;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        int chosen = Chosen = int.Parse((string)((FrameworkElement)sender).Tag);
        for (int i = 0; i < _pages.Length; i++) _pages[i].Visibility = i == chosen ? Visibility.Visible : Visibility.Collapsed;
        Navigated?.Invoke();
    }

    public event Action? Navigated;
    public int Chosen { get; private set; }
    public void Choose(int page) => new[] { AppsTab, StartupTab, MenuTab, CloudTab, MonitorTab, WindowsTab }[page].IsChecked = true;
}
