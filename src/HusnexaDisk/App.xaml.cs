using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Menu;
using HusnexaDisk.Core.Space;

namespace HusnexaDisk;

public partial class App : Application
{
    /// <param name="scan">Drive or folder to scan again after the restart.</param>
    public static void RestartAsAdministrator(string? scan = null)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        if (scan is not null) { start.ArgumentList.Add(ScanEntry.Argument); start.ArgumentList.Add(scan); }
        try { Process.Start(start)?.Dispose(); Current.Shutdown(); }
        catch (Win32Exception) { /* the user said No to the Windows question */ }
    }

    private MainWindow Open()
    {
        var window = new MainWindow();
        Look.FitToScreen(window);
        MainWindow = window;
        window.Show();
        return window;
    }

    /// <summary>The check at sign-in: says something only when a drive needs it, and opens the app when that is clicked.</summary>
    private void CheckSpace()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var history = new SpaceHistory();
        var drives = SpaceHistory.Now();
        var today = DateOnly.FromDateTime(DateTime.Now);
        history.Record(drives, today);
        if (SpaceAlert.Message(drives, d => history.DaysLeft(d, today)) is not { } text) { Shutdown(); return; }
        _notice = new SpaceNotice("Husnexa Disk", text, clicked =>
        {
            if (!clicked) { Shutdown(); return; }
            ShutdownMode = ShutdownMode.OnLastWindowClose;
            Open();
        });
    }
    private SpaceNotice? _notice; // stays alive as long as the notification does

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) =>
        {
            x.Handled = true;
            MessageBox.Show(Words.T("Something in Husnexa Disk did not work:") + "\n\n" + x.Exception.Message, "Husnexa Disk", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        Look.Start();

#if DEBUG
        if (e.Args is ["--look", var words, var shade]) { Look.UseLanguage(words); Look.Apply(shade == "dark"); Open(); return; } // saves nothing
        if (e.Args is ["--shots", var folder]) { Demo.TakeShots(folder); return; }
        if (e.Args is ["--stress", var report]) { Stress.Run(report); return; }
        if (e.Args is ["--real", var file, var place]) { Stress.Real(file, place); return; }
#endif
        if (e.Args is [SpaceAlert.Argument]) { CheckSpace(); return; }
#if DEBUG
        if (UpdateTrial.Folder is not null) { UpdateTrial.Run(); return; }
#endif
        var window = Open();
        _ = window.Updates.StartAsync();
        // Used by the right-click menu, and by the restart as administrator to go on with the same drive.
        if (e.Args is [ScanEntry.Argument, var path] && Directory.Exists(path)) window.Map.StartScan(ScanEntry.Folder(path));
    }
}
