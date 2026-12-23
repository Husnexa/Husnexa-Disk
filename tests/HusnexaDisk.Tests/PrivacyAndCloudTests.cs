using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Cloud;
using HusnexaDisk.Core.Safety;

namespace HusnexaDisk.Tests;

/// <summary>Only made-up browser and cloud folders; nothing here looks at the real ones.</summary>
public class PrivacyAndCloudTests
{
    [Fact]
    public void Offers_history_and_cookies_apart_and_never_passwords_or_bookmarks()
    {
        using var t = new TempFolder();
        const string profile = @"local\Google\Chrome\User Data\Default\", fox = @"roaming\Mozilla\Firefox\Profiles\abc.default\";
        foreach (string f in new[] { "Preferences", "History", "History-journal", "Top Sites", "Login Data", "Bookmarks", "Web Data", @"Network\Cookies" }) t.File(profile + f, 100);
        foreach (string f in new[] { "cookies.sqlite", "cookies.sqlite-wal", "places.sqlite", "logins.json" }) t.File(fox + f, 100);
        t.File(@"local\Google\Chrome\User Data\NotAProfile\History", 100);

        PrivacyFinder Finder(bool open) => new(new SafetyGuard(), Path.Combine(t.Path, "local"), Path.Combine(t.Path, "roaming"), _ => open);
        var groups = Finder(false).Find();
        Assert.Equal(["Google Chrome history", "Google Chrome cookies", "Firefox cookies"], groups.Select(g => g.Title));
        Assert.Equal(["History", "History-journal", "Top Sites"], groups[0].Items.Select(i => i.Name));
        Assert.Equal(["Cookies"], groups[1].Items.Select(i => i.Name));
        Assert.Equal(["cookies.sqlite", "cookies.sqlite-wal"], groups[2].Items.Select(i => i.Name));
        Assert.All(groups, g => Assert.True(g.IsPrivate && !g.TickedAtStart && !g.IsLocked));
        Assert.All(Finder(true).Find(), g => Assert.True(g.IsLocked && g.Notice is not null));
    }

    [Fact]
    public void Only_the_shortcuts_of_the_recent_list_are_free()
    {
        string recent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Recent");
        var guard = new SafetyGuard();
        Assert.False(guard.CheckName(recent + @"\letter.docx.lnk").IsBlocked);
        Assert.True(guard.CheckName(recent).IsBlocked);
        Assert.True(guard.CheckName(recent + @"\AutomaticDestinations").IsBlocked);
        Assert.True(guard.CheckName(recent + @"\AutomaticDestinations\x.automaticDestinations-ms").IsBlocked);
        Assert.True(guard.CheckName(Path.GetDirectoryName(recent) + @"\Start Menu\x.lnk").IsBlocked);
    }

    [Fact]
    public void Finds_each_cloud_folder_once_and_adds_it_up()
    {
        using var t = new TempFolder();
        using var r = new TestRegistry();
        t.File(@"OneDrive\a.bin", 50_000);
        // Offline is the mark of a file whose content is somewhere else.
        File.SetAttributes(t.File(@"OneDrive\online.bin", 70_000), FileAttributes.Offline);
        t.File(@"Box\b.bin", 10); t.File(@"Phone\c.bin", 10); t.File(@"Drop box\d.bin", 10);
        string At(string name) => Path.Combine(t.Path, name);
        using (var k = r.User.CreateSubKey(@"Software\Microsoft\OneDrive\Accounts\Personal")) k.SetValue("UserFolder", At("OneDrive"));
        const string roots = @"Software\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager\";
        foreach (var (id, folder) in new[] { ("OneDrive!me!Personal", "OneDrive"), ("Box!me!1", "Box"), ("CrossDevice!!me!x", "Phone"), ("Gone!me!1", "gone") })
            using (var k = r.Machine.CreateSubKey(roots + id + @"\UserSyncRoots")) k.SetValue("me", At(folder));
        Directory.CreateDirectory(At(@"local\Dropbox"));
        File.WriteAllText(At(@"local\Dropbox\info.json"), System.Text.Json.JsonSerializer.Serialize(new { personal = new { path = At("Drop box"), host = 1 } }));

        var list = new CloudList(r.User, r.Machine, "me", t.Path, At("local"), At("roaming"));
        Assert.Equal(["OneDrive", "Dropbox", "Box"], list.Folders().Select(f => f.Name));
        var one = list.Read(default).Single(p => p.Name == "OneDrive");
        Assert.Equal((70_000, 1), (one.OnlineOnly, one.OnlineFiles));
        Assert.InRange(one.OnPc, 50_000, 60_000);
    }
}
