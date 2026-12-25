using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using HusnexaDisk.Core.Update;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk;

/// <summary>Says that a newer version is there, fetches it on a click and lets it take over.</summary>
public partial class UpdateBar : UserControl
{
    private Session? _session;
    private CancellationTokenSource? _fetching;
    private static readonly string Exe = Environment.ProcessPath!;
    internal static Version Now { get; } = typeof(UpdateBar).Assembly.GetName().Version!;

    public UpdateBar() => InitializeComponent();

    /// <summary>A window in another language takes over what the one before had found.</summary>
    internal void Use(Session session)
    {
        _session = session;
        if (session.Found is not null) Offer();
    }

    /// <summary>Once after the start: cleans up after the last update and looks for the next one, so that a new version is seen at every start until it is there.</summary>
    internal async Task StartAsync()
    {
        var updater = _session!.Updater;
        string now = Now.ToString(3), before = updater.Settings.LastRun;
        if (before != now) updater.Settings = updater.Settings with { LastRun = now };
        if (Version.TryParse(before, out var old) && old < Now && old.ToString(3) != now) ((MainWindow)Window.GetWindow(this)!).Tell(T("Updated to version {0}.", now));
        await Task.Delay(500); // the window and the drives come first
        if (updater.Settings.Automatic) await LookAsync();
        await Updater.RemoveOldAsync(Exe);
        if (_fetching is null) updater.Forget();
        _ = KeepLookingAsync();
    }

    internal static TimeSpan Pause { get; set; } = TimeSpan.FromHours(6);
    private static Version? _later;

    /// <summary>Some leave the app open for days. A change of the language opens another window, so it asks for the one that is there.</summary>
    private static async Task KeepLookingAsync()
    {
        while (true)
        {
            await Task.Delay(Pause);
            if (Application.Current?.MainWindow is MainWindow { Updates: { _session: { Found: null } s } bar } && s.Updater.Settings.Automatic) await bar.LookAsync(false);
        }
    }

    /// <summary>null when GitHub could not be reached, otherwise whether something newer is there. Without afterLater, a version put off with "Later" stays away until the next start.</summary>
    internal async Task<bool?> LookAsync(bool afterLater = true)
    {
        try { _session!.Found = await _session.Updater.LookAsync(Updater.IsInstalled(Exe)); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { return null; }
        if (!afterLater && _session.Found?.Version == _later) _session.Found = null;
        if (_session.Found is null) return false;
        if (_fetching is null) Offer();
        return true;
    }

    private void Offer()
    {
        Title.Text = T("New version {0} is here. You have {1}.", _session!.Found!.Text, Now.ToString(3));
        Show(false);
        Visibility = Visibility.Visible;
    }

    private void Show(bool fetching)
    {
        NewsButton.Visibility = LaterButton.Visibility = GoButton.Visibility = fetching ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = Bar.Visibility = fetching ? Visibility.Visible : Visibility.Collapsed;
        StopButton.IsEnabled = true;
        Bar.Value = 0;
    }

    /// <summary>For the sample pictures.</summary>
    internal void ShowSample(double part)
    {
        _session!.Found = new(new Version(Now.Major, Now.Minor + 1, 0), "", "", 1);
        Offer();
        if (part <= 0) return;
        Show(true);
        Title.Text = T("Getting version {0}…", _session.Found.Text);
        Bar.Value = part;
    }

    private void Later_Click(object sender, RoutedEventArgs e) { _later = _session!.Found?.Version; _session.Found = null; Visibility = Visibility.Collapsed; }
    private void Stop_Click(object sender, RoutedEventArgs e) => _fetching?.Cancel();
    private async void Go_Click(object sender, RoutedEventArgs e) => await UpdateAsync();

    private void News_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(_session!.Found!.Page) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { /* no browser */ }
    }

    internal async Task UpdateAsync()
    {
        if (_fetching is not null || _session?.Found is not { } found) return;
        var window = Window.GetWindow(this)!;
        using var stop = _fetching = new CancellationTokenSource();
        Show(true);
        Title.Text = T("Getting version {0}…", found.Text);
        try
        {
            using var file = await _session.Updater.FetchAsync(found, new Progress<double>(p => Bar.Value = p), stop.Token);
            // An open question or a running removal keeps the window locked; the app must not close below it.
            while (!IsWindowEnabled(new WindowInteropHelper(window).Handle)) await Task.Delay(300, stop.Token);
            StopButton.IsEnabled = false;
            if (Updater.IsInstalled(Exe)) RunSetup(file.Name);
            else
            {
                await Task.Run(() => Updater.Replace(Exe, file));
                Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true })?.Dispose();
            }
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { Offer(); }
        catch (Exception x) when (x is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception or OperationCanceledException)
        {
            Offer();
            Say.Problem(window, T("The update did not work. This version stays as it is.") + "\n\n" + x.Message);
        }
        finally { _fetching = null; }
    }

    /// <summary>The setup goes to the same folder, for the same users, without questions, and opens the app again.</summary>
    private static void RunSetup(string setup)
    {
        string folder = Path.GetDirectoryName(Exe)!;
        bool everybody = Updater.IsForEverybody(folder, Microsoft.Win32.Registry.LocalMachine);
        string quiet = "/SILENT";
#if DEBUG
        if (UpdateTrial.Folder is not null) quiet = "/VERYSILENT";
#endif
        Process.Start(new ProcessStartInfo(setup, $"{quiet} /SUPPRESSMSGBOXES /NORESTART {(everybody ? "/ALLUSERS" : "/CURRENTUSER")} \"/DIR={folder}\" /OPENAPP=1") { UseShellExecute = true })?.Dispose();
    }

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint window);
}
