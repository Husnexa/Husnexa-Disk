#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HusnexaDisk.Core;
using HusnexaDisk.Core.Apps;
using HusnexaDisk.Core.Changes;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Menu;
using HusnexaDisk.Core.Monitor;
using HusnexaDisk.Core.Windows;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;
using HusnexaDisk.Core.Space;

namespace HusnexaDisk;

/// <summary>
/// Pictures for the README, drawn with made-up files so that no real file names are published.
/// Only in debug builds: HusnexaDisk.exe --shots &lt;folder&gt;
/// </summary>
internal static class Demo
{
    private static readonly Random Dice = new(11);
    private const long MB = 1L << 20;

    public static async void TakeShots(string folder)
    {
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Directory.CreateDirectory(folder);
        string log = Path.Combine(Path.GetTempPath(), "husnexa-disk-demo-" + Guid.NewGuid().ToString("N") + ".json");
        string scans = Path.ChangeExtension(log, ".scans"), space = Path.ChangeExtension(log, ".space"), photos = Path.ChangeExtension(log, ".photos");
        try
        {
            var session = new Session(new UndoLog(log), new SnapshotStore(scans), new SpaceHistory(space)) { Updater = new(Path.ChangeExtension(log, ".updates"), UpdateBar.Now) };
            session.Log.Entries.AddRange(History());
            session.SampleJunk = _ => Junk();
            session.Guard.SampleProfile = "Sam";
            Look.UseLanguage("en");
            TextSize.Sample = 1;
            Look.Apply(true);
            var w = new MainWindow(session) { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            w.Map.SetDrives([
                new(@"C:\", "Windows (C:)", "18.4 GB free of 476 GB", 96, "", "At the pace of the last weeks it is full in about 24 days.\n6.8 GB less free than on Thursday, November 12, 2026. A scan shows where it went."),
                new(@"D:\", "Media (D:)", "402 GB free of 931 GB", 57, "")]);
            w.Undo.BinContents = () => (6_842 * MB, 214);
            w.Show();
            await Shot(w, folder, "start-dark");
            w.Updates.ShowSample(0);
            await Shot(w, folder, "update-dark");
            w.Updates.ShowSample(0.4);
            await Shot(w, folder, "update-getting");
            session.Found = null;
            w.Updates.Visibility = Visibility.Collapsed;

            w.ChangesTab.IsChecked = true;
            await Shot(w, folder, "changes-none");
            w.LargeTab.IsChecked = true;
            await Shot(w, folder, "large-none");
            w.ChangesTab.IsChecked = true;
            var root = Tree();
            session.Store.Save(Earlier(root), 2_410, true, new DateTime(2026, 11, 6, 20, 15, 0));
            session.SetScan(new ScanResult(root, true, TimeSpan.FromSeconds(0), 0, null));
            await Shot(w, folder, "changes-dark");
            w.MapTab.IsChecked = true;
            await Shot(w, folder, "result-dark");
            w.Map.MapView.IsChecked = true;
            w.Map.Summary.Text = @"C:\  " + Format.Bytes(root.Allocated) + " in " + Format.Files(root.FileCount) + ". Sample data.";
            w.UpdateLayout();
            await Task.Delay(300);
            w.Map.View.ShowLabel(root.Files().First(f => f.Name == "Windows test.vhdx"));
            await Shot(w, folder, "map-dark");
            var pick = root.Files().Where(f => f.Name.EndsWith(".mp4")).MaxBy(f => f.Allocated)!;
            w.Map.Select(pick, true);
            Look.Apply(false);
            await Shot(w, folder, "map-light");
            w.Map.WhyView.IsChecked = true;
            await Shot(w, folder, "why-light");
            Look.Apply(true);
            await Shot(w, folder, "why-dark");
            Look.Apply(false);
            w.Map.MapView.IsChecked = true;
            w.LargeTab.IsChecked = true;
            await Shot(w, folder, "large-light");
            w.ChangesTab.IsChecked = true;
            foreach (string name in new[] { "VMs", "Downloads", "Games" }) // closes the first, opens the others
                w.Changes.Toggle(w.Changes.List.Items.Cast<Pages.ChangeRow>().First(r => r.Name == name));
            await Shot(w, folder, "changes-light");
            w.LargeTab.IsChecked = true;
            Look.Apply(true);
            foreach (var r in w.Large.List.Items.Cast<TickRow>().Where(r => r.CanTick).Skip(1).Take(3)) r.Ticked = true;
            await Shot(w, folder, "large-dark");
            w.Large.Search.Text = "gx .mp4";
            await Task.Delay(400);
            await Shot(w, folder, "large-search");
            Look.Apply(true, true);
            await Shot(w, folder, "large-contrast");
            w.MapTab.IsChecked = true;
            await Shot(w, folder, "map-contrast");
            w.LargeTab.IsChecked = true;
            Look.Apply(true);
            w.Large.Search.Text = "";

            w.SameTab.IsChecked = true;
            w.Same.Show(Same(root));
            w.Same.Tick_Click(w, new RoutedEventArgs());
            await Shot(w, folder, "duplicates-dark");
            var album = Album(photos);
            await SimilarShot(w, album, photos, folder, "similar-dark");
            w.CleanTab.IsChecked = true;
            var junk = Junk();
            w.Clean.Show(junk);
            await Shot(w, folder, "clean-dark");
            Look.Apply(false);
            await Shot(w, folder, "clean-light");
            w.Clean.Empty_Click(w, new RoutedEventArgs());
            await Shot(w, folder, "clean-empty");
            w.Back();
            await Shot(w, folder, "back");
            Look.Apply(true);
            w.UndoTab.IsChecked = true;
            await Shot(w, folder, "undo-dark");
            await PcShots(w, folder, "");

            session.SampleCloud = [@"C:\Users\Sam\Videos"];
            var review = new ReviewWindow(session, "Large files",
                [.. LargeFiles.Find(root, 100 * MB).Where(f => f.Name is "Linux box.vdi" or "Wedding full cut.mp4" or "ubuntu-24.04-desktop-amd64.iso").Select(f => new Candidate(f.FullPath, f.Allocated, f))])
            { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            review.Show();
            review.Away.Visibility = Visibility.Visible;
            await Shot(review, folder, "review-dark");
            review.Close();

            foreach (var (percent, wide, high) in new[] { (1.25, 1240.0, 800.0), (1.5, 1366, 728), (2.25, 1920, 1040), (2.25, 1240, 800) })
            {
                TextSize.Sample = percent;
                string end = $"-text{percent * 100:0}-{wide:0}";
                MainWindow large = null!;
                session.ChangeWindow(() => large = new MainWindow(session) { Left = -9000, Top = 0, Width = wide, Height = high, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false });
                large.Undo.BinContents = () => (6_842 * MB, 214);
                large.Show();
                large.Map.StartPanel.Visibility = Visibility.Collapsed;
                large.Map.ResultPanel.Visibility = Visibility.Visible;
                large.Map.MapView.IsChecked = true;
                await Shot(large, folder, "map" + end);
                large.LargeTab.IsChecked = true;
                await Shot(large, folder, "large" + end);
                large.PcTab.IsChecked = true;
                large.Pc.WindowsTab.IsChecked = true;
                large.Pc.Settings.Show([.. WindowsSettings.All.Select((s, i) => new SettingState(s, i is 0 or 3, true))], 2);
                await Shot(large, folder, "settings" + end);
                large.Close();
            }
            review = new ReviewWindow(session, "Large files", [.. LargeFiles.Find(root, 100 * MB).Take(9).Select(f => new Candidate(f.FullPath, f.Allocated, f))])
            { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            review.Show();
            await Shot(review, folder, "review-text225");
            review.Close();
            TextSize.Sample = 1;

            foreach (string language in new[] { "ur", "ar", "es", "pt", "fr", "de", "zh" })
            {
                Look.UseLanguage(language);
                session.ChangeWindow(() =>
                {
                    w.Close();
                    w = new MainWindow(session) { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
                    if (!Words.IsRtl) w.Width = w.MinWidth; // the longer languages in the narrowest window
                    w.Undo.BinContents = () => (6_842 * MB, 214);
                    w.Show();
                });
                w.Map.StartPanel.Visibility = Visibility.Visible;
                w.Map.ResultPanel.Visibility = Visibility.Collapsed;
                w.Map.SetDrives([new(@"C:\", Words.Ltr("Windows (C:)"), Words.T("{0} free of {1}", "18.4 GB", "476 GB"), 96, "", Words.T("At the pace of the last weeks it is full in about {0} days.", 24) + "\n" + Words.T("{0} less free than on {1}. A scan shows where it went.", "6.8 GB", Words.Date(new DateTime(2026, 11, 12))))]);
                w.Updates.ShowSample(0);
                await Shot(w, folder, "start-" + language);
                session.Found = null;
                w.Updates.Visibility = Visibility.Collapsed;
                w.Map.StartPanel.Visibility = Visibility.Collapsed;
                w.Map.ResultPanel.Visibility = Visibility.Visible;
                w.Map.Summary.Text = "";
                w.Map.MapView.IsChecked = true;
                w.Map.Select(root.Files().First(f => f.Name == "hiberfil.sys"), true);
                w.UpdateLayout();
                await Task.Delay(300);
                w.Map.View.ShowLabel(root.Files().First(f => f.Name == "Linux box.vdi"));
                await Shot(w, folder, "map-" + language);
                w.Map.WhyView.IsChecked = true;
                await Shot(w, folder, "why-" + language);
                w.LargeTab.IsChecked = true;
                await Shot(w, folder, "large-" + language);
                w.SameTab.IsChecked = true;
                w.Same.Show(Same(root));
                await Shot(w, folder, "duplicates-" + language);
                await SimilarShot(w, album, photos, folder, "similar-" + language);
                w.ChangesTab.IsChecked = true;
                await Shot(w, folder, "changes-" + language);
                w.CleanTab.IsChecked = true;
                w.Clean.Show(Junk());
                await Shot(w, folder, "clean-" + language);
                w.UndoTab.IsChecked = true;
                await Shot(w, folder, "undo-" + language);
                await PcShots(w, folder, "-" + language);
                review = new ReviewWindow(session, "Large files", [.. LargeFiles.Find(root, 100 * MB).Take(9).Select(f => new Candidate(f.FullPath, f.Allocated, f))])
                { Left = -9000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
                review.Show();
                review.Away.Visibility = Visibility.Visible;
                await Shot(review, folder, "review-" + language);
                review.Close();
            }
        }
        finally
        {
            File.Delete(log);
            File.Delete(space);
            if (Directory.Exists(photos)) Directory.Delete(photos, true); // drawn below, only for these pictures
            if (Directory.Exists(scans)) Directory.Delete(scans, true); // made above, holds only the sample scans
            Application.Current.Shutdown();
        }
    }

    /// <summary>The lists are filled before the page is shown, so the real ones of this PC are never read.</summary>
    private static async Task PcShots(MainWindow w, string folder, string end)
    {
        InstalledApp App(string name, string maker, string version, double mb, int days) =>
            new(name, maker, version, (long)(mb * MB), new DateTime(2026, 11, 20).AddDays(-days), "", "", "", "", false, "");
        var editor = App("Clip Editor", "Sample Media", "12.4.1", 3_870, 31);
        w.Pc.Apps.Show([editor, App("Racer", "Sample Games", "2.0", 48_600, 210), App("Photo Desk", "Sample Media", "8.1.0", 1_240, 96), App("Notes", "Example Soft", "5.3", 214, 12),
            App("Graphics Driver", "Example Chips", "561.09", 1_020, 44), App("Zip Tool", "", "24.08", 0, 400), App("Chat", "Example Soft", "1.0.92", 388, 3)]);
        StartupItem Start(string name, string? file, bool all, bool on) => new(name, "\"" + (file ?? @"C:\Old\tool.exe") + "\" /background", file, all, on, "", name);
        w.Pc.Startup.Show([
            (Start("Chat", @"C:\Users\Sam\AppData\Local\Chat\chat.exe", false, true), "Example Soft"), (Start("Cloud Drive", @"C:\Program Files\Cloud\drive.exe", false, true), "Example Cloud"),
            (Start("Game Launcher", @"C:\Games\launcher.exe", false, false), "Sample Games"), (Start("Old Tool", null, false, true), ""), (Start("Sound Panel", @"C:\Program Files\Sound\panel.exe", true, true), "Example Chips"),
            (Start("Windows Security", Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\System32\sample.exe", true, true), "Microsoft Corporation")]);
        w.Pc.Menu.Show([
            new("Add to archive", MenuPlace.Files | MenuPlace.Folders, @"C:\Program Files\Zip Tool\menu.dll", true, false, "a", []), new("Open with Notes", MenuPlace.Files, @"C:\Program Files\Notes\notes.exe", true, true, null, ["b"]),
            new("Open terminal here", MenuPlace.Folders | MenuPlace.Background | MenuPlace.Drives, @"C:\Tools\terminal.exe", false, false, null, ["c"])], 30);
        w.Pc.Cloud.Show([new("OneDrive", @"C:\Users\Sam\OneDrive", 14_200 * MB, 61_300 * MB, 8_412), new("Google Drive", @"G:\", 2_100 * MB, 0, 0, 102_400 * MB, 37_900 * MB)]);
        ProcessLoad[] programs = [new("Racer", 31.2, 5_820 * MB, 41 * MB), new("Clip Editor", 9.4, 2_310 * MB, 6.2 * MB), new("Browser", 4.8, 1_990 * MB, 310_000), new("Chat", 0.6, 540 * MB), new("Notes", 0.0, 96 * MB)];
        w.Pc.Monitor.ShowSample(Enumerable.Range(0, 60).Select(i => new Load(38 + 18 * Math.Sin(i / 6.0) + Dice.Next(8), (15_200 + i * 18) * MB, 32_600 * MB,
            Dice.Next(i % 20 < 6 ? 90 : 8) * MB, Dice.Next(12) * MB, 3.2 * MB + Dice.Next(900_000), 180_000 + Dice.Next(200_000), 55 + 22 * Math.Sin(i / 9.0), programs,
            new("Example Core 7 1470", 4.2, "Example Graphics 5060", 3_100 * MB, 8_188 * MB, 61, [new("Example SSD 2TB", 43), new("Example HDD 4TB", 36)], "Wi-Fi", 866_000_000, new(84, false, 192), new TimeSpan(3, 4, 20, 0)))));
        w.Pc.Settings.Show([.. WindowsSettings.All.Select((s, i) => new SettingState(s, i is 0 or 3 or 8, true))], 2);

        w.PcTab.IsChecked = true;
        await Shot(w, folder, "apps" + end);
        w.Pc.Apps.ShowLeft(editor, [
            new(@"C:\Users\Sam\AppData\Roaming\Sample Media\Clip Editor", 412 * MB, new DateTime(2026, 11, 18), true),
            new(@"C:\Users\Sam\AppData\Local\Clip Editor", 1_960 * MB, new DateTime(2026, 11, 19), true), new(@"C:\ProgramData\Clip Editor", 88 * MB, new DateTime(2026, 9, 2), true)]);
        await Shot(w, folder, "leftovers" + end);
        w.Pc.StartupTab.IsChecked = true;
        await Shot(w, folder, "startup" + end);
        w.Pc.MenuTab.IsChecked = true;
        await Shot(w, folder, "menu" + end);
        w.Pc.CloudTab.IsChecked = true;
        await Shot(w, folder, "cloud" + end);
        w.Pc.WindowsTab.IsChecked = true;
        await Shot(w, folder, "settings" + end);
        w.Pc.Settings.List.ScrollIntoView(w.Pc.Settings.List.Items[^1]);
        await Shot(w, folder, "repair" + end);
        w.Pc.MonitorTab.IsChecked = true;
        await Shot(w, folder, "monitor" + end);
        if (end != "") return;
        Look.Apply(false);
        await Shot(w, folder, "monitor-light");
        w.Pc.StartupTab.IsChecked = true;
        await Shot(w, folder, "startup-light");
        Look.Apply(true);
    }

    /// <summary>The names a screen reader gets for the lines and buttons on the screen.</summary>
    private static IEnumerable<string> Heard(DependencyObject top)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(top); i++)
        {
            var child = VisualTreeHelper.GetChild(top, i);
            if (child is UIElement { IsVisible: false }) continue;
            if (child is System.Windows.Controls.ListBoxItem or System.Windows.Controls.Primitives.ButtonBase and not System.Windows.Controls.Primitives.RepeatButton)
                yield return child.GetType().Name + ": " + System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement((UIElement)child).GetName();
            foreach (string s in Heard(child)) yield return s;
        }
    }

    private static async Task Shot(Window w, string folder, string name)
    {
        await Task.Delay(350);
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var root = (FrameworkElement)w.Content;
        File.AppendAllLines(Path.Combine(folder, "names.txt"), Heard(root).Prepend("== " + name));
        const double scale = 1.5;
        double left = root.Margin.Left, top = root.Margin.Top;
        double grown = root.LayoutTransform.Value.M11;
        var size = new Size(root.ActualWidth * grown + left + root.Margin.Right, root.ActualHeight * grown + top + root.Margin.Bottom);
        var back = new DrawingVisual();
        using (var d = back.RenderOpen()) d.DrawRectangle(w is MainWindow ? (Brush)Application.Current.Resources.MergedDictionaries[0]["Panel"] : w.Background, null, new Rect(size));
        var picture = new RenderTargetBitmap((int)(size.Width * scale), (int)(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(back);
        picture.Render(root);
        // The window mirrors a right-to-left page; drawn without the window it has to be mirrored here.
        BitmapSource shown = w.FlowDirection == FlowDirection.RightToLeft ? new TransformedBitmap(picture, new ScaleTransform(-1, 1)) : picture;
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(shown));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    private static DiskNode File_(string name, double mb, int daysOld = 0) => new()
    {
        Name = name, Size = (long)(mb * MB), Allocated = ((long)(mb * MB) + 4095) / 4096 * 4096,
        Modified = new DateTime(2026, 11, 20).AddDays(-(daysOld == 0 ? Dice.Next(5, 700) : daysOld)).ToFileTime(),
    };

    private static DiskNode Folder(string name, params DiskNode[] children) => new() { Name = name, Flags = NodeFlags.Folder, Children = children };

    private static DiskNode[] Many(string pattern, int count, double from, double to) =>
        [.. Enumerable.Range(1, count).Select(i => File_(string.Format(pattern, i), from + (to - from) * Math.Pow(Dice.NextDouble(), 2)))];

    private static DiskNode Tree()
    {
        var root = Folder(@"C:\",
            Folder("Users", Folder("Sam",
                Folder("Videos",
                    Folder("Holiday 2025", Many("GX01{0:0000}.mp4", 26, 300, 4200)),
                    Folder("Screen recordings", Many("Recording {0}.mkv", 14, 120, 1900)),
                    File_("Wedding full cut.mp4", 9_850, 420)),
                Folder("Pictures", Folder("Camera", Many("IMG_{0:0000}.jpg", 420, 3, 14)), Folder("Raw", Many("DSC{0:00000}.arw", 160, 24, 62))),
                Folder("Downloads", File_("ubuntu-24.04-desktop-amd64.iso", 5_900, 210), File_("Office backup.zip", 3_410, 380), File_("Office backup (1).zip", 3_410, 300),
                    Folder("Fonts", Many("family-{0}.zip", 30, 1, 40))),
                Folder("Documents", Folder("Invoices", Many("Invoice {0}.pdf", 90, 0.2, 6)), Folder("Course", Many("Lesson {0}.pptx", 24, 8, 120)), File_("Archive 2023.7z", 2_260)),
                Folder("Music", Many("Track {0:00}.flac", 130, 18, 62)),
                Folder("VMs", File_("Windows test.vhdx", 38_400), File_("Linux box.vdi", 17_300)),
                Folder("AppData", Folder("Local", Folder("Editor", Many("index-{0}.db", 40, 5, 400)), Folder("Chat", Many("cache_{0}.bin", 120, 2, 90)))))),
            Folder("Games", Folder("Racer", Many("world{0}.pak", 18, 600, 5200)), Folder("Puzzle", Many("level{0}.pak", 12, 40, 700))),
            Folder("Windows", Folder("WinSxS", Many("component{0}.dll", 700, 0.5, 30)), Folder("System32", Many("system{0}.dll", 600, 0.3, 24)), Folder("Installer", Many("{0:x6}.msi", 60, 10, 300))),
            Folder("Program Files", Folder("Studio", Many("module{0}.dll", 160, 4, 160)), Folder("Office", Many("part{0}.exe", 60, 10, 260))),
            File_("pagefile.sys", 9_728), File_("hiberfil.sys", 6_500));
        root.Total();
        return root;
    }

    /// <summary>The sample drive two weeks before: some things not there yet, one still there.</summary>
    private static SnapNode Earlier(DiskNode now)
    {
        string[] added = ["Screen recordings", "Linux box.vdi", "world3.pak", "world9.pak", "Office backup (1).zip"];
        SnapNode Copy(DiskNode n)
        {
            var parts = n.Children.Where(c => c.Allocated >= Snapshot.Smallest && !added.Contains(c.Name)).Select(Copy).ToList();
            if (n.Name == "Downloads") parts.Add(new SnapNode("Phone backup 2024.zip", false, 7_120 * MB));
            long skipped = n.Children.Where(c => c.Allocated < Snapshot.Smallest).Sum(c => c.Allocated);
            var copy = new SnapNode(n.Name, n.IsFolder, n.IsFolder ? parts.Sum(p => p.Allocated) + skipped : n.Name == "Windows test.vhdx" ? n.Allocated - 6_300 * MB : n.Allocated);
            copy.Children.AddRange(parts);
            return copy;
        }
        return Copy(now);
    }

    private static List<DuplicateGroup> Same(DiskNode root)
    {
        DiskNode[] zips = [.. root.Files().Where(f => f.Name.StartsWith("Office backup")).OrderBy(f => f.Modified)];
        var list = new List<DuplicateGroup> { new(zips[0].Size, zips) };
        var holder = Folder(@"C:\Users\Sam\Pictures",
            Folder("Camera", File_("IMG_0231.jpg", 12.4, 500), File_("clip.mov", 846, 460)), Folder("Phone copy", File_("IMG_0231.jpg", 12.4, 90), File_("clip.mov", 846, 91)),
            Folder("Old laptop", File_("IMG_0231.jpg", 12.4, 60)));
        holder.Total();
        foreach (var g in holder.Files().GroupBy(f => f.Name).OrderByDescending(g => g.First().Size))
            list.Add(new(g.First().Size, [.. g.OrderBy(f => f.Modified)]));
        return list;
    }

    /// <summary>Draws a few landscapes in different sizes and qualities; the real search then has to find what belongs together.</summary>
    private static DiskNode Album(string photos)
    {
        Directory.CreateDirectory(photos);
        void Draw(string name, int scene, int width, int quality, double shift = 0)
        {
            int height = width * 3 / 4;
            var dice = new Random(scene);
            var v = new DrawingVisual();
            using (var d = v.RenderOpen())
            {
                d.PushTransform(new ScaleTransform(width / 800.0, height / 600.0));
                Color C(double h) => Color.FromRgb((byte)(90 + 160 * h), (byte)(80 + dice.Next(140)), (byte)(90 + dice.Next(160)));
                d.DrawRectangle(new LinearGradientBrush(C(0.9), C(0.4), 90), null, new Rect(0, 0, 800, 600));
                d.DrawEllipse(Brushes.LightYellow, null, new Point(120 + dice.Next(560) + shift, 90 + dice.Next(90)), 46, 46);
                for (int hill = 0; hill < 4; hill++)
                {
                    double x = dice.Next(800) + shift, top = 180 + hill * 80 + dice.Next(60), wide = 260 + dice.Next(260);
                    byte dark = (byte)(150 - hill * 34);
                    d.DrawGeometry(new SolidColorBrush(Color.FromRgb((byte)(dark * 0.5), dark, (byte)(dark * (0.5 + dice.NextDouble() / 2)))), null, Geometry.Parse(FormattableString.Invariant($"M {x - wide},620 Q {x},{top - 160} {x + wide},620 Z")));
                }
            }
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(v);
            var jpeg = new JpegBitmapEncoder { QualityLevel = quality };
            jpeg.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(photos, name));
            jpeg.Save(file);
        }
        Draw("IMG_1042.jpg", 5, 3200, 92); Draw("IMG_1042 small.jpg", 5, 1280, 60); Draw("chat-20261014.jpg", 5, 900, 35);
        Draw("IMG_2210.jpg", 8, 2800, 90); Draw("IMG_2211.jpg", 8, 2800, 90, 7);
        Draw("IMG_3001.jpg", 13, 2400, 90); Draw("IMG_3002.jpg", 21, 2400, 90); Draw("IMG_3003.jpg", 34, 2400, 90);
        DiskNode Photo(string name, double mb, int days) => File_(name, mb, days);
        var root = Folder(@"C:\Users\Sam\Pictures", Folder("Camera", Photo("IMG_1042.jpg", 6.8, 70), Photo("IMG_2210.jpg", 5.9, 44), Photo("IMG_2211.jpg", 5.7, 44), Photo("IMG_3001.jpg", 4.4, 30), Photo("IMG_3002.jpg", 4.1, 29), Photo("IMG_3003.jpg", 4.6, 28)),
            Folder("From phone", Photo("chat-20261014.jpg", 0.3, 65), Photo("IMG_1042 small.jpg", 0.9, 66)));
        root.Total();
        return root;
    }

    private static async Task SimilarShot(MainWindow w, DiskNode album, string photos, string folder, string name)
    {
        string Real(string path) => Path.Combine(photos, Path.GetFileName(path));
        w.Same.ReadPicture = p => PictureReader.Read(Real(p));
        w.Same.LoadThumbnail = p => PictureReader.Thumbnail(Real(p));
        w.Same.PictureView.IsChecked = true;
        await w.Same.Search(album);
        if (w.Same.List.Items.Count != 7) throw new InvalidOperationException($"Expected 2 groups with 5 pictures, found {w.Same.List.Items.Count} lines");
        w.Same.Tick_Click(w, new RoutedEventArgs());
        await Shot(w, folder, name);
    }

    private static JunkGroup Private(string title, string explanation, JunkItem item) => new(title, explanation, false, [item], Words.T("{0} is open. Close it, then press Look again. If this line stays, it is still running in the background: end it in Task Manager.", "Google Chrome")) { IsPrivate = true, IsLocked = true };

    private static List<JunkGroup> Junk()
    {
        const string local = @"C:\Users\Sam\AppData\Local\";
        JunkItem Item(string path, double mb, int days, bool folder = true) => new(local + path, (long)(mb * MB), new DateTime(2026, 11, 20).AddDays(-days), folder);
        return
        [
            new(Words.T("Temporary files"), Words.T("Left behind by programs and installers. Only items nobody has changed for 2 days."), true,
                [Item(@"Temp\setup-4f1c", 1840, 33), Item(@"Temp\render-cache", 920, 12), Item(@"Temp\log.tmp", 64, 5, false)]),
            new(Words.T("Crash reports"), Words.T("Memory dumps and error reports of programs that stopped working."), true, [Item(@"CrashDumps\editor.exe.4312.dmp", 311, 48, false)]),
            new(Words.T("{0} cache", "Google Chrome"), Words.T("Copies of web pages and pictures. Passwords, history and bookmarks are not touched."), false,
                [Item(@"Google\Chrome\User Data\Default\Cache", 1310, 0)], Words.T("{0} is open. Close it first, otherwise Windows keeps these files.", "Google Chrome")),
            new(Words.T("{0} cache", "Discord"), Words.T("Copies that the app loads again. Your messages, files, settings and sign-in stay."), false, [Item(@"..\Roaming\discord\Cache", 640, 0)]),
            new(Words.T("Developer caches"), Words.T("Packages of npm, pip, NuGet, Gradle and similar tools. They are downloaded again when a project needs them, which takes time and internet."), false, [Item(@"npm-cache\_cacache", 2210, 6), Item(@"pip\cache", 1480, 19)]),
            new(Words.T("AI models"), Words.T("Models that programs on this PC downloaded. A program that needs one stops working offline until it has downloaded it again. Models you made yourself are not downloaded again."), false, [Item(@"..\..\.cache\huggingface\hub\models--example--speech", 3090, 40)]),
            new(Words.T("Graphics shader cache"), Words.T("Made again by games and the graphics driver. The first start of a game can take longer afterwards."), false, [Item(@"NVIDIA\DXCache\a", 420, 20)]),
            new(Words.T("Old downloads"), Words.T("Files directly in Downloads that are older than 90 days. Folders are not listed. These may be yours to keep, so nothing is ticked."), false,
                [new(@"C:\Users\Sam\Downloads\ubuntu-24.04-desktop-amd64.iso", 5900 * MB, new DateTime(2026, 4, 24), false)]),
            new(Words.T("Empty folders"), Words.T("Folders without a single file, in Documents, Desktop, Downloads, Pictures, Music and Videos. They take no space but fill the view. A program may still expect one, so nothing is ticked."), false,
                [new(@"C:\Users\Sam\Documents\New folder (2)", 0, new DateTime(2026, 3, 2), true), new(@"C:\Users\Sam\Pictures\Old import", 0, new DateTime(2025, 8, 19), true)]) { IsEmptyFolders = true },
            Private(Words.T("{0} history", "Google Chrome"), Words.T("Visited pages, searches and the list of downloads. Downloaded files, bookmarks and passwords stay. If the browser syncs, your account may keep a copy."),
                Item(@"Google\Chrome\User Data\Default\History", 24, 0, false)),
            Private(Words.T("{0} cookies", "Google Chrome"), Words.T("Websites forget you, so you have to sign in to all of them again. Leave this unticked to stay signed in."),
                Item(@"Google\Chrome\User Data\Default\Network\Cookies", 4, 0, false)),
        ];
    }

    private static List<UndoEntry> History() =>
    [
        new() { Time = new DateTime(2026, 11, 20, 18, 42, 0), What = "Clean up", Items = [.. Enumerable.Range(1, 12).Select(i => new UndoItem { Path = $@"C:\Users\Sam\AppData\Local\Temp\setup-{i}", BinPath = Path.GetTempPath(), Bytes = 210 * MB })] },
        new() { Time = new DateTime(2026, 11, 18, 9, 5, 0), What = "Large files", Items = [new() { Path = @"C:\Users\Sam\Videos\Old export.mov", BinPath = null, Bytes = 4_300 * MB, Restored = true }] },
    ];
}
#endif
