using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Apps;
using HusnexaDisk.Core.Scan;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

public partial class StartupPage : UserControl
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
    private readonly StartupList _list = new();
    private List<SwitchRow> _rows = [];
    private bool _sample;

    public StartupPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible && !_sample) Read(); }; // each time: Task Manager may have changed it
    }

    private async void Read() => Fill(await Task.Run(() => _list.Read().ConvertAll(i => (i, StartupList.MakerOf(i.File)))));

    internal void Show(List<(StartupItem, string)> items) { _sample = true; Fill(items); }

    private void Fill(List<(StartupItem Item, string Maker)> items)
    {
        _rows = items.ConvertAll(x =>
        {
            var i = x.Item;
            bool own = i.File?.StartsWith(Windows, StringComparison.OrdinalIgnoreCase) == true && x.Maker.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);
            string note = own ? T("Part of Windows") : i.File is null ? T("The program is no longer there") : i.ForAllUsers ? T("For all users") : "";
            return new SwitchRow(i.Name, Ltr(x.Maker.Length > 0 ? x.Maker : i.File ?? i.Command), note, i.Command, i.File, i.Enabled,
                !own && (!i.ForAllUsers || DiskScanner.IsAdministrator), on => Change(i, on));
        });
        List.ItemsSource = _rows;
        AdminHint.Visibility = !DiskScanner.IsAdministrator && items.Exists(x => x.Item.ForAllUsers) ? Visibility.Visible : Visibility.Collapsed;
        Count();
    }

    private void Count() => Summary.Text = _rows.Count == 0 ? T("No program starts with Windows.")
        : T("{0} of {1} programs start with Windows. Untick what you do not need right away; the program stays installed and opens as usual. Task Manager shows the same switches.",
            Format.Count(_rows.Count(r => r.On)), Format.Count(_rows.Count));

    private bool Change(StartupItem item, bool on)
    {
        if (_sample) return true;
        try { _list.Set(item, on); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Say.Problem(Window.GetWindow(this)!, T("Windows did not allow this change:") + "\n\n" + e.Message);
            return false;
        }
        Dispatcher.BeginInvoke(Count);
        return true;
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && List.SelectedItem is SwitchRow row) { row.On = !row.On; Speech.Say(List, row.State); e.Handled = true; }
    }

    private void Explorer_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is SwitchRow { File: { } file }) Session.ShowInExplorer(file); }
    private void Admin_Click(object sender, RoutedEventArgs e) => App.RestartAsAdministrator();
}
