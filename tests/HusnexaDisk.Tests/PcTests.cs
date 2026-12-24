using HusnexaDisk.Core.Apps;
using HusnexaDisk.Core.Menu;
using HusnexaDisk.Core.Monitor;
using Microsoft.Win32;

namespace HusnexaDisk.Tests;

/// <summary>A made-up registry below one key of its own. The real settings of this PC are never written.</summary>
internal sealed class TestRegistry : IDisposable
{
    private readonly string _path = @"Software\HusnexaDiskTest-" + Guid.NewGuid().ToString("N");
    public RegistryKey User { get; }
    public RegistryKey Machine { get; }

    public TestRegistry()
    {
        User = Registry.CurrentUser.CreateSubKey(_path + @"\user");
        Machine = Registry.CurrentUser.CreateSubKey(_path + @"\machine");
    }

    public static void Put(RegistryKey root, string path, params (string Name, object Value)[] values)
    {
        using var k = root.CreateSubKey(path);
        foreach (var (n, v) in values) k.SetValue(n, v);
    }

    public void Dispose() { User.Dispose(); Machine.Dispose(); Registry.CurrentUser.DeleteSubKeyTree(_path, false); }
}

public class PcTests
{
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\", Id = "{11111111-2222-3333-4444-555555555555}";
    private static InstalledApp App(string name, string publisher = "", string location = "", string icon = "", string file = @"X:\none.exe") =>
        new(name, publisher, "1", 0, null, location, icon, file, "", false, "k");

    [Theory]
    [InlineData("\"C:\\Program Files\\A B\\u.exe\" /S", @"C:\Program Files\A B\u.exe", "/S")]
    [InlineData(@"C:\Program Files\A B\u.exe /S x", @"C:\Program Files\A B\u.exe", "/S x")]
    [InlineData(@"C:\u.exe", @"C:\u.exe", "")]
    [InlineData("MsiExec.exe /I{1}", "MsiExec.exe", "/I{1}")]
    [InlineData("tool -a", "tool", "-a")]
    public void Splits_command_lines(string command, string file, string arguments) =>
        Assert.Equal((file, arguments), CommandLine.Split(command));

    [Fact]
    public void Lists_apps_like_Windows_does()
    {
        using var r = new TestRegistry();
        TestRegistry.Put(r.Machine, Uninstall + Id, ("DisplayName", "Pack"), ("UninstallString", "MsiExec.exe /I" + Id), ("EstimatedSize", 2048), ("InstallDate", "20260501"));
        TestRegistry.Put(r.User, Uninstall + "Ed", ("DisplayName", "Editor"), ("UninstallString", @"""C:\Ed\un.exe"" /x"), ("InstallLocation", @"C:\Ed\"));
        TestRegistry.Put(r.User, Uninstall + "a", ("DisplayName", "Hidden"), ("UninstallString", "x.exe"), ("SystemComponent", 1));
        TestRegistry.Put(r.User, Uninstall + "b", ("DisplayName", "No way to remove"));
        TestRegistry.Put(r.User, Uninstall + "c", ("DisplayName", "Update"), ("UninstallString", "x.exe"), ("ParentKeyName", "Ed"));

        var list = new AppList(r.User, r.Machine);
        var apps = list.Read();
        Assert.Equal(["Editor", "Pack"], apps.Select(a => a.Name));
        Assert.Equal((@"C:\Ed\un.exe", "/x", @"C:\Ed", false), (apps[0].File, apps[0].Arguments, apps[0].Location, apps[0].ForAllUsers));
        Assert.Equal("/x " + Id, apps[1].Arguments); // removes, not "change"
        Assert.EndsWith("msiexec.exe", apps[1].File);
        Assert.Equal((2048 * 1024L, new DateTime(2026, 5, 1)), (apps[1].Bytes, apps[1].Installed));
        Assert.True(list.IsInstalled(apps[0]));
        r.User.DeleteSubKeyTree(Uninstall + "Ed");
        Assert.False(list.IsInstalled(apps[0]));
    }

    [Fact]
    public void Finds_leftovers_by_full_name_only()
    {
        using var t = new TempFolder();
        foreach (string f in new[] { @"Paint Pro", @"Paint Pro Plugins", @"Acme\Paint Pro", @"Acme\Other", @"PaintPro", "Update", "paint" }) t.File(f + @"\x.bin", 5000);
        var found = LeftoverFinder.Find(App("Paint Pro 4.2.1 (x64)", "Acme Inc."), [], [t.Path], default);
        Assert.Equal([@"Acme\Paint Pro", "Paint Pro", "PaintPro"], found.Select(i => Path.GetRelativePath(t.Path, i.Path)));
        Assert.True(found.TrueForAll(i => i.Bytes >= 5000));
    }

    [Fact]
    public void Leaves_folders_that_other_apps_still_use()
    {
        using var t = new TempFolder();
        t.File(@"Paint\x.bin", 10);
        t.File(@"Studio\x.bin", 10);
        Assert.Empty(LeftoverFinder.Find(App("Paint"), [App("Paint", "Someone else")], [t.Path], default));
        Assert.Empty(LeftoverFinder.Find(App("Paint"), [App("Brush", location: t.Path + @"\Paint\Brush")], [t.Path], default));
        Assert.Single(LeftoverFinder.Find(App("Studio"), [App("Brush")], [t.Path], default));
        Assert.Empty(LeftoverFinder.Find(App("Setup", location: t.Path), [], [t.Path], default));
        // An install folder with a name of its own is not enough: it may hold other things.
        Assert.Empty(LeftoverFinder.Find(App("Brush", location: t.Path + @"\Studio"), [], [], default));
    }

    [Fact]
    public void Knows_the_folder_of_a_browser_by_its_maker()
    {
        using var t = new TempFolder();
        t.File(@"Google\Chrome\x", 10);
        t.File(@"Google\Drive\x", 10);
        var found = LeftoverFinder.Find(App("Google Chrome", "Google LLC"), [], [t.Path], default);
        Assert.EndsWith(@"Google\Chrome", Assert.Single(found).Path);
    }

    [Fact]
    public void Switches_startup_entries_off_and_on_without_removing_them()
    {
        using var r = new TestRegistry();
        using var t = new TempFolder();
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", note = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        TestRegistry.Put(r.User, run, ("Chat", @"""C:\nowhere\chat.exe"" -min"), ("Old", "cmd.exe"));
        TestRegistry.Put(r.User, note + "Run", ("Old", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }));
        TestRegistry.Put(r.Machine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", ("Driver", "cmd.exe"));
        TestRegistry.Put(r.Machine, note + "Run32", ("Driver", new byte[] { 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
        t.File("Note.lnk", 10);
        t.File("desktop.ini", 10);

        var list = new StartupList(r.User, r.Machine, t.Path, t.Path + @"\none");
        var items = list.Read();
        Assert.Equal([("Chat", true), ("Driver", true), ("Note", true), ("Old", false)], items.Select(i => (i.Name, i.Enabled)));
        Assert.Null(items[0].File); // the program is gone
        Assert.NotNull(items[1].File);

        foreach (var i in items) list.Set(i, !i.Enabled);
        Assert.Equal([false, false, false, true], list.Read().Select(i => i.Enabled));
        using var key = r.User.OpenSubKey(run)!;
        Assert.Equal(2, key.ValueCount);
        Assert.True(File.Exists(t.Path + @"\Note.lnk"));
    }

    [Fact]
    public void Switches_menu_entries_off_and_on_without_removing_them()
    {
        using var r = new TestRegistry();
        const string c = @"Software\Classes\", zip = "{AAAAAAAA-2222-3333-4444-555555555555}", own = "{BBBBBBBB-2222-3333-4444-555555555555}";
        TestRegistry.Put(r.Machine, c + @"CLSID\" + zip + @"\InprocServer32", ("", @"C:\Zip\zip.dll"));
        TestRegistry.Put(r.Machine, c + @"CLSID\" + own + @"\InprocServer32", ("", @"%SystemRoot%\system32\shell32.dll"));
        foreach (string kind in new[] { "*", "Directory" }) TestRegistry.Put(r.Machine, c + kind + @"\shellex\ContextMenuHandlers\Zip", ("", zip));
        TestRegistry.Put(r.Machine, c + @"*\shellex\ContextMenuHandlers\" + own);
        TestRegistry.Put(r.User, c + @"Directory\shell\ed", ("", "Open with &Ed"));
        TestRegistry.Put(r.User, c + @"Directory\shell\ed\command", ("", @"""C:\Ed\ed.exe"" ""%1"""));
        TestRegistry.Put(r.Machine, c + @"Drive\shell\cmd\command", ("", "cmd.exe"));

        var menu = new ShellMenu(r.User, r.Machine);
        var (entries, windows) = menu.Read();
        Assert.Equal([("Open with Ed", MenuPlace.Folders), ("Zip", MenuPlace.Files | MenuPlace.Folders)], entries.Select(e => (e.Name, e.Places)));
        Assert.Equal(2, windows);
        Assert.True(entries.TrueForAll(e => e.Enabled && !e.NeedsAdministrator));

        foreach (var e in entries) menu.Set(e, false);
        entries = menu.Read().Entries;
        Assert.Equal(2, entries.Count);
        Assert.True(entries.TrueForAll(e => !e.Enabled));
        foreach (var e in entries) menu.Set(e, true);
        Assert.True(menu.Read().Entries.TrueForAll(e => e.Enabled));
    }

    [Fact]
    public void Reads_the_load_of_this_pc()
    {
        using var s = new Sampler();
        Thread.Sleep(600);
        var load = s.Sample();
        Assert.InRange(load.Cpu, 0, 100);
        Assert.InRange(load.MemoryUsed, 1, load.MemoryTotal);
        Assert.InRange(load.Gpu ?? 0, 0, 100);
        Assert.Contains(load.Processes, p => p.Memory > 0 && p.Name.Length > 0);
        // One reading can be far too high while programs start and end on a busy PC, so a wrong sum has to stay wrong.
        double Sum() => load.Processes.Sum(p => p.Cpu);
        for (int i = 0; i < 5 && Sum() > 130; i++) { Thread.Sleep(600); load = s.Sample(); }
        Assert.InRange(Sum(), 0, 130);
        var d = load.Details;
        Assert.NotEmpty(d.Processor);
        Assert.InRange(d.Gigahertz ?? 1, 0.1, 9);
        Assert.InRange(d.GraphicsMemoryUsed, 0, Math.Max(d.GraphicsMemory, d.GraphicsMemoryUsed));
        Assert.True(d.On > TimeSpan.Zero);
    }
}
