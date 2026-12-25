#if DEBUG
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using HusnexaDisk.Core.Update;

namespace HusnexaDisk;

/// <summary>
/// Plays a whole update without GitHub: the folder in HUSNEXA_TRIAL holds the answer of GitHub and the files of a
/// release. The window stays off the screen, and "log.txt" tells which versions ran.
/// </summary>
internal sealed class UpdateTrial : HttpMessageHandler
{
    public static string? Folder { get; } = Environment.GetEnvironmentVariable("HUSNEXA_TRIAL");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop)
    {
        string file = Path.Combine(Folder!, r.RequestUri!.ToString() == Updater.Latest ? "latest.json" : Path.GetFileName(r.RequestUri.LocalPath));
        return Task.FromResult(File.Exists(file) ? new HttpResponseMessage { Content = new StreamContent(File.OpenRead(file)) } : new(HttpStatusCode.NotFound));
    }

    public static async void Run()
    {
        void Log(string text) => File.AppendAllText(Path.Combine(Folder!, "log.txt"), text + "\n");
        var session = new Session { Updater = new Updater(Path.Combine(Folder!, "state"), UpdateBar.Now, new UpdateTrial()) };
        var w = new MainWindow(session) { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        Application.Current.MainWindow = w;
        w.Show();
        Log($"started {UpdateBar.Now.ToString(3)}, installed {Updater.IsInstalled(Environment.ProcessPath!)}, last {session.Updater.Settings.LastRun}");
        string Size() => $"window {w.ActualWidth:0} x {w.ActualHeight:0}, page grown {w.Body.LayoutTransform.Value.M11:0.00}";
        Log(Size());
        UpdateBar.Pause = TimeSpan.FromSeconds(1);
        await w.Updates.StartAsync();
        string later = Path.Combine(Folder!, "later.json");
        if (File.Exists(later)) // a release that comes out while the app is open
        {
            Log($"before the release: {w.Updates.IsVisible}");
            File.Move(later, Path.Combine(Folder!, "latest.json"));
            await Task.Delay(3000);
            Log($"after the release: {w.Updates.IsVisible}");
            w.Updates.LaterButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(3000);
            Log($"after Later: {w.Updates.IsVisible}");
        }
        Log($"start page shows the notice: {w.Updates.IsVisible && w.Map.StartPanel.IsVisible}, {w.Updates.Title.Text}");
        // As if the user came back from the settings of Windows, without taking the keyboard from another program.
        typeof(Window).GetMethod("OnActivated", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(w, [EventArgs.Empty]);
        Log(Size());
        bool? newer = await w.Updates.LookAsync();
        Log($"newer: {newer}, notice: {(w.Notice.IsVisible ? w.NoticeText.Text : "none")}");
        if (newer == true) await w.Updates.UpdateAsync(); else Application.Current.Shutdown();
    }
}
#endif
