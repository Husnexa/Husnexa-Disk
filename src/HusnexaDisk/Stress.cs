#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Changes;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;
using HusnexaDisk.Core.Space;

namespace HusnexaDisk;

/// <summary>
/// How long the window stands still with a very large, made-up scan. It touches no real file.
/// Only in debug builds: HusnexaDisk.exe --stress &lt;report file&gt;
/// </summary>
internal static class Stress
{
    public static async void Run(string report)
    {
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        string log = Path.Combine(Path.GetTempPath(), "husnexa-disk-stress-" + Guid.NewGuid().ToString("N") + ".json");
        string scans = Path.ChangeExtension(log, ".scans"), space = Path.ChangeExtension(log, ".space");
        var lines = new List<string>();
        try
        {
            var session = new Session(new UndoLog(log), new SnapshotStore(scans), new SpaceHistory(space));
            session.SampleJunk = _ => [];
            Look.UseLanguage("en");
            Look.Apply(true);
            var w = new MainWindow(session) { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            w.Show();
            var (root, copies, bottom) = Tree();
            lines.Add($"{root.FileCount:N0} files, {copies.Count:N0} equal files in one folder, folders {3000:N0} deep");

            async Task Step(string name, Action act)
            {
                await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var clock = Stopwatch.StartNew();
                string problem = "";
                try { act(); } catch (Exception e) { problem = "  FAILED: " + e.Message; }
                await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                lines.Add($"{clock.ElapsedMilliseconds,7} ms  {name}{problem}");
                File.WriteAllLines(report, lines);
            }

            await Step("show the scan", () => session.SetScan(new ScanResult(root, true, TimeSpan.Zero, 0, null)));
            await Step("the map", () => w.Map.MapView.IsChecked = true);
            await Step("open a folder with 300,000 files", () => w.Map.Select(root.Files().First(f => f.Name == "file 5.dat"), true));
            await Step("choose the deepest file", () => w.Map.Select(bottom, true));
            await Step("the map of the deepest folder", () => w.Map.Zoom(bottom.Parent!));
            await Step("the map of everything", () => w.Map.Zoom(root));
            await Step("what fills it", () => w.Map.WhyView.IsChecked = true);
            await Step("back to the map", () => w.Map.MapView.IsChecked = true);
            await Step("large files", () => w.LargeTab.IsChecked = true);
            await Step("changes", () => w.ChangesTab.IsChecked = true);
            await Step("duplicates tab", () => w.SameTab.IsChecked = true);
            string Where() => w.LargeTab.IsChecked == true ? "large" : w.MapTab.IsChecked != true ? "other" : w.Map.WhyView.IsChecked == true ? "why" : w.Map.View.Root == root ? "all" : w.Map.View.Root == bottom.Parent ? "deep" : "?";
            string way = "";
            for (int i = 0; i < 6; i++) await Step("arrow back", () => { w.Back(); way += Where() + " "; });
            for (int i = 0; i < 6; i++) await Step("arrow forward", () => { w.Forward(); way += Where() + " "; });
            lines.Add((way == "other large all why all deep all why all large other other " ? "arrows right: " : "ARROWS WRONG: ") + way);
            var groups = copies.Chunk(4).Select(c => new DuplicateGroup(c[0].Size, c)).ToList();
            await Step("show the duplicates", () => w.Same.Show(groups));
            await Step("tick all duplicates", () => w.Same.Tick_Click(w, new RoutedEventArgs()));
            var chosen = copies.Where((_, i) => i % 4 != 0).ToList();
            ReviewWindow? review = null;
            await Step("the list before removing", () =>
            {
                review = new ReviewWindow(session, "Duplicates", Session.WithoutNested(chosen.Select(c => new Candidate(c.FullPath, c.Size, c))))
                    { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
                review.Show();
            });
            review?.Close();
            long before = root.Allocated, gone = chosen.Sum(c => c.Allocated);
            await Step("take the removed files off the map", () => { DiskNode.Detach(chosen); });
            lines.Add(before - gone == root.Allocated ? "sizes right" : "SIZES WRONG");
            await Step("scan again", () => session.SetScan(new ScanResult(root, true, TimeSpan.Zero, 0, null)));
            await session.Saved;
            session.Store.Save(new Core.Changes.SnapNode(root.Name, true, 1 << 30), 0, true, DateTime.Now.AddDays(-3));
            var clock = Stopwatch.StartNew();
            var growth = await session.FindGrowth();
            lines.Add($"{clock.ElapsedMilliseconds,7} ms  what grew (in the background): {growth?.Place ?? "NOTHING FOUND"}");
            string here = Path.GetTempPath().TrimEnd('\\');
            string? Dropped(string path) => MainWindow.FolderFrom(new DataObject(DataFormats.FileDrop, new[] { path }));
            lines.Add(Dropped(here) == here && Dropped(log + ".none") is null && MainWindow.FolderFrom(new DataObject("text")) is null ? "dropped folders right" : "DROPPED FOLDERS WRONG");
            w.Close();
            await session.Saved;
        }
        catch (Exception e) { lines.Add("STOPPED: " + e); }
        finally
        {
            File.WriteAllLines(report, lines);
            File.Delete(log);
            File.Delete(space);
            if (Directory.Exists(scans)) Directory.Delete(scans, true); // made above, holds only the made-up scan
            Application.Current.Shutdown();
        }
    }

    /// <summary>
    /// The app with the real data of this PC, in a window outside the screen. It looks at everything and presses only buttons
    /// that search, never one that changes something. --real &lt;report file&gt; &lt;drive or folder&gt;
    /// </summary>
    public static async void Real(string report, string place)
    {
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        string log = Path.Combine(Path.GetTempPath(), "husnexa-disk-real-" + Guid.NewGuid().ToString("N") + ".json");
        string scans = Path.ChangeExtension(log, ".scans"), space = Path.ChangeExtension(log, ".space");
        var lines = new List<string>();
        AppDomain.CurrentDomain.FirstChanceException += (_, x) =>
        {
            if (x.Exception is not (IOException or UnauthorizedAccessException or OperationCanceledException or System.Security.SecurityException or System.ComponentModel.Win32Exception))
                lock (lines) if (lines.Count < 400) lines.Add("            caught inside: " + x.Exception.GetType().Name + " " + x.Exception.Message + " @ " + x.Exception.TargetSite);
        };
        try
        {
            var session = new Session(new UndoLog(log), new SnapshotStore(scans), new SpaceHistory(space));
            var w = new MainWindow(session) { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            long worst = 0;
            bool end = false;
            var ping = new Thread(() =>
            {
                while (!end)
                {
                    var c = Stopwatch.StartNew();
                    try { w.Dispatcher.Invoke(() => { }, DispatcherPriority.Input); } catch (OperationCanceledException) { return; }
                    if (c.ElapsedMilliseconds > worst) worst = c.ElapsedMilliseconds;
                    Thread.Sleep(10);
                }
            }) { IsBackground = true };
            w.Show();
            ping.Start();

            async Task Step(string name, Action act, Func<bool> done, Func<string>? tell = null, int seconds = 60)
            {
                await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                worst = 0;
                var clock = Stopwatch.StartNew();
                string problem = "";
                try { act(); while (!done()) { if (clock.Elapsed.TotalSeconds > seconds) { problem = "  NOT FINISHED"; break; } await Task.Delay(15); } }
                catch (Exception e) { problem = "  FAILED: " + e; }
                await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                long ms = clock.ElapsedMilliseconds;
                await Task.Delay(300); // what comes right after counts as well
                lock (lines) lines.Add($"{ms,7} ms, window still for at most {worst,5} ms  {name}  {tell?.Invoke()}{problem}");
            }
            void Press(System.Windows.Controls.Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            string Memory() => (Process.GetCurrentProcess().WorkingSet64 >> 20) + " MB";

            for (int round = 1; round <= 2; round++)
            {
                w.MapTab.IsChecked = true;
                await Step("scan " + round, () => w.Map.StartScan(place), () => !w.Map.IsBusy, () => $"{session.Scan?.Root.FileCount:N0} files, {Memory()}");
                await Step("what can go", () => { }, () => w.Map.FreeUp.IsVisible || !w.Map.WhyPanel.IsVisible, () => w.Map.FreeUpTitle.Text + ", " + Memory(), 15);
                await Step("keep the scan", () => { }, () => session.Saved.IsCompleted);
                await Step("what fills it", () => w.Map.WhyView.IsChecked = true, () => true);
                await Step("the map", () => w.Map.MapView.IsChecked = true, () => true);
                w.Map.WhyView.IsChecked = true;
            }
            await Step("open every folder on the way to the largest file", () => w.Map.Select(session.Scan!.Root.Files().MaxBy(f => f.Allocated)!, true), () => true);
            await Step("large files", () => w.LargeTab.IsChecked = true, () => w.Large.List.Items.Count > 0, () => w.Large.List.Items.Count + " lines");
            await Step("changes since the first scan", () => w.ChangesTab.IsChecked = true, () => w.Changes.Body.IsVisible, () => w.Changes.Summary.Text);
            await Step("clean up, search", () => { w.CleanTab.IsChecked = true; if (!w.Clean.Bar.IsVisible) Press(w.Clean.SearchButton); }, () => w.Clean.Bar.Visibility != Visibility.Visible, () => w.Clean.List.Items.Count + " lines, " + w.Clean.Found.Text);
            var downloads = session.Scan!.Root.FoldersFromTop().FirstOrDefault(f => f.FullPath.Equals(Core.Safety.KnownFolders.Downloads, StringComparison.OrdinalIgnoreCase));
            if (downloads is not null)
            {
                Task? search = null;
                await Step("duplicates in Downloads", () => { w.SameTab.IsChecked = true; search = w.Same.Search(downloads); }, () => search!.IsCompleted, () => w.Same.List.Items.Count + " lines", 90);
                if (search is { IsCompleted: false }) { Press(w.Same.SearchButton); await search; }
            }
            w.PcTab.IsChecked = true;
            var clock5 = new Stopwatch();
            foreach (var (name, tab, list) in new (string, System.Windows.Controls.RadioButton, Func<int>)[]
            {
                ("apps", w.Pc.AppsTab, () => w.Pc.Apps.List.Items.Count), ("startup", w.Pc.StartupTab, () => w.Pc.Startup.List.Items.Count), ("right-click menu", w.Pc.MenuTab, () => w.Pc.Menu.List.Items.Count),
                ("Windows settings", w.Pc.WindowsTab, () => w.Pc.Settings.List.Items.Count),
            })
                await Step(name, () => tab.IsChecked = true, () => list() > 0, () => list() + " lines", 20);
            await Step("cloud", () => w.Pc.CloudTab.IsChecked = true, () => !w.Pc.Cloud.Summary.Text.StartsWith("Looking"), () => w.Pc.Cloud.List.Items.Count + " lines, " + w.Pc.Cloud.Summary.Text);
            await Step("monitor, 5 seconds", () => { clock5.Start(); w.Pc.MonitorTab.IsChecked = true; }, () => w.Pc.Monitor.IsVisible && clock5.Elapsed.TotalSeconds > 5);
            await Step("undo", () => w.UndoTab.IsChecked = true, () => w.Undo.BinText.Text != "", () => w.Undo.BinText.Text);
            end = true;
            w.Close();
            lines.Add("at the end " + Memory() + ", most " + (Process.GetCurrentProcess().PeakWorkingSet64 >> 20) + " MB");
        }
        catch (Exception e) { lines.Add("STOPPED: " + e); }
        finally
        {
            File.WriteAllLines(report, lines);
            File.Delete(log);
            File.Delete(space);
            if (Directory.Exists(scans)) Directory.Delete(scans, true); // made above, holds only the scans of this test
            Application.Current.Shutdown();
        }
    }

    private static (DiskNode Root, List<DiskNode> Copies, DiskNode Bottom) Tree()
    {
        static DiskNode Entry(string name, long bytes) => new() { Name = name, Size = bytes, Allocated = bytes, Modified = DateTime.Now.ToFileTime() };
        static DiskNode Folder(string name, params DiskNode[] content) => new() { Name = name, Flags = NodeFlags.Folder, Children = content };
        var dice = new Random(5);
        var flat = Folder("Flat", [.. Enumerable.Range(0, 300_000).Select(i => Entry($"file {i}.dat", dice.Next(1, 40_000)))]);
        var copies = Enumerable.Range(0, 40_000).Select(i => Entry($"copy {i}.jpg", 2_000_000)).ToList();
        var wide = Folder("Wide", [.. Enumerable.Range(0, 3_000).Select(i => Folder("folder " + i, [.. Enumerable.Range(0, 400).Select(k => Entry($"{k}.txt", dice.Next(1, 3_000_000)))]))]);
        var bottom = Entry("deepest.mp4", 50_000_000_000);
        var deep = Folder("d", bottom);
        for (int i = 1; i < 3_000; i++) deep = Folder("d", deep);
        var root = Folder(@"C:\", Folder("Test", flat, Folder("Copies", [.. copies]), wide, Folder("Deep", deep)));
        root.Total();
        return (root, copies, bottom);
    }
}
#endif
