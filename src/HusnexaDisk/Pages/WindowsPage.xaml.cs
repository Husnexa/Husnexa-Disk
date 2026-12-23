using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Windows;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

/// <summary>The line above the repair tools.</summary>
public sealed class RepairTitle
{
    public override string ToString() => T("Repair");
}

public sealed record RepairRow(Repair Repair)
{
    public string Name => T(Repair.Title);
    public string About => T(Repair.Explanation);
    public string Button => Repair.NeedsAdministrator ? T("Start as administrator…") : T("Start");
    public override string ToString() => Speech.Join(Name, About);
}

public partial class WindowsPage : UserControl
{
    private readonly WindowsSettings _settings = new();
    private bool _sample;

    public WindowsPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible && !_sample) Fill(_settings.Read(), _settings.Changed); }; // each time: Windows may have changed it
    }

    internal void Show(List<SettingState> settings, int changed) { _sample = true; Fill(settings, changed); }

    private void Fill(List<SettingState> settings, int changed)
    {
        List.ItemsSource = settings.Select(s => (object)new SwitchRow(T(s.Setting.Title), T(s.Setting.Explanation), "", "", null, s.IsOn, s.Usable, on => Change(s.Setting, on)))
            .Append(new RepairTitle()).Concat(Repair.All.Select(r => new RepairRow(r))).ToList();
        Count(changed);
    }

    private void Count(int changed)
    {
        Summary.Text = T("Useful switches of Windows that are hard to find. They count only for you, and the app remembers what was set before. Some show only after you sign out and in again.")
            + (changed > 0 ? " " + T("Changed with this app: {0}.", Format.Count(changed)) : "");
        BackButton.Visibility = changed > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool Change(WindowsSetting setting, bool on) => _sample || Try(() => _settings.Set(setting, on));

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_sample) return;
        Try(_settings.PutBack);
        Fill(_settings.Read(), _settings.Changed);
    }

    private bool Try(Action change)
    {
        try { change(); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Say.Problem(Window.GetWindow(this)!, T("Windows did not allow this change:") + "\n\n" + e.Message);
            return false;
        }
        Count(_settings.Changed);
        // Explorer and the taskbar read their settings again when they are told to. Open folder windows only listen to "ShellState".
        SendNotifyMessage(0xFFFF, 0x1A, 0, "TraySettings");
        SendNotifyMessage(0xFFFF, 0x1A, 0, "ShellState");
        SHChangeNotify(0x8000000, 0, 0, 0);
        return true;
    }

    private async void Repair_Click(object sender, RoutedEventArgs e)
    {
        if (_sample) return;
        var button = (Button)sender;
        var repair = ((RepairRow)button.DataContext).Repair;
        var window = Window.GetWindow(this)!;
        button.IsEnabled = false;
        try
        {
            bool good = await repair.Run();
            if (!good) Say.Problem(window, T("The Windows tool reported a problem."));
            else if (!repair.NeedsAdministrator) Say.Info(window, T("Done."));
        }
        catch (Win32Exception x) { if (x.NativeErrorCode != 1223) Say.Problem(window, x.Message); } // 1223: the user said no
        finally { button.IsEnabled = true; }
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && List.SelectedItem is SwitchRow row && e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase) { row.On = !row.On; Speech.Say(List, row.State); e.Handled = true; }
    }

    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "SendNotifyMessageW")] private static extern int SendNotifyMessage(nint window, uint message, nint wide, string text);
    [DllImport("shell32")] private static extern void SHChangeNotify(int what, uint flags, nint first, nint second);
}
