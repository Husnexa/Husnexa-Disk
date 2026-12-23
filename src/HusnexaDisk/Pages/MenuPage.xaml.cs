using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Menu;
using HusnexaDisk.Core.Scan;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public partial class MenuPage : UserControl
{
    private readonly ShellMenu _menu = new();
    private bool _sample;

    public MenuPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible && !_sample) Read(); };
    }

    private async void Read() { var (entries, windows) = await Task.Run(_menu.Read); Fill(entries, windows); }
    internal void Show(List<MenuEntry> entries, int ofWindows) { _sample = true; Fill(entries, ofWindows); }

    private void Fill(List<MenuEntry> entries, int ofWindows)
    {
        List.ItemsSource = entries.ConvertAll(e => new SwitchRow(e.Name, Places(e.Places), e.NeedsAdministrator ? T("For all users") : "", e.File ?? "", e.File,
            e.Enabled, !e.NeedsAdministrator || DiskScanner.IsAdministrator, on => Change(e, on)));
        AdminHint.Visibility = !DiskScanner.IsAdministrator && entries.Exists(e => e.NeedsAdministrator) ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = (entries.Count == 0 ? T("No program added anything to the right-click menu.")
            : T("Entries that programs added to the right-click menu. Unticked ones are hidden, not removed. Some changes show only after you sign out and in again."))
            + (ofWindows > 0 ? " " + T("{0} entries of Windows itself are not listed.", Format.Count(ofWindows)) : "");
    }

    private static string Places(MenuPlace p) => string.Join(T(", "), new[]
    {
        (MenuPlace.Files, T("Files")), (MenuPlace.Folders, T("Folders")), (MenuPlace.Background, T("Empty space in a folder")), (MenuPlace.Drives, T("Drives")),
    }.Where(x => p.HasFlag(x.Item1)).Select(x => x.Item2));

    private bool Change(MenuEntry entry, bool on)
    {
        if (_sample) return true;
        try { _menu.Set(entry, on); return true; }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Say.Problem(Window.GetWindow(this)!, T("Windows did not allow this change:") + "\n\n" + e.Message);
            return false;
        }
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && List.SelectedItem is SwitchRow row) { row.On = !row.On; Speech.Say(List, row.State); e.Handled = true; }
    }

    private void Explorer_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is SwitchRow { File: { } file }) Session.ShowInExplorer(file); }
    private void Admin_Click(object sender, RoutedEventArgs e) => App.RestartAsAdministrator();
}
