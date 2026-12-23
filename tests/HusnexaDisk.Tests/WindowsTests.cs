using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Monitor;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Windows;
using Microsoft.Win32;

namespace HusnexaDisk.Tests;

public class WindowsTests
{
    private static object? Value(TestRegistry r, WindowsSetting s) { using var k = r.User.OpenSubKey(s.Value.Path); return k?.GetValue(s.Value.Name); }
    private static bool IsOn(WindowsSettings s, WindowsSetting x) => s.Read().Single(y => y.Setting == x).IsOn;

    [Fact]
    public void Every_setting_goes_on_and_back_to_exactly_what_was_there()
    {
        using var r = new TestRegistry();
        using var t = new TempFolder();
        var s = new WindowsSettings(r.User, t.Path + @"\sub\notes.json", 99999);
        var all = WindowsSettings.All;
        TestRegistry.Put(r.User, all[0].Value.Path, (all[0].Value.Name, all[0].Value.Usual)); // there before; the others are missing
        Assert.True(s.Read().TrueForAll(x => !x.IsOn && x.Usable));

        foreach (var x in all) s.Set(x, true);
        Assert.Equal(all.Count, s.Changed);
        Assert.True(s.Read().TrueForAll(x => x.IsOn));

        s.Set(all[1], false); // by hand
        Assert.Null(Value(r, all[1]));
        Assert.Equal(all.Count - 1, s.Changed);

        new WindowsSettings(r.User, t.Path + @"\sub\notes.json", 99999).PutBack(); // after a restart of the app
        Assert.Equal(all[0].Value.Usual, Value(r, all[0]));
        Assert.All(all.Skip(1), x => Assert.Null(Value(r, x)));
        Assert.Equal(0, s.Changed);
    }

    [Fact]
    public void A_setting_that_was_on_before_can_go_off_and_comes_back_on()
    {
        using var r = new TestRegistry();
        using var t = new TempFolder();
        var x = WindowsSettings.All[0];
        TestRegistry.Put(r.User, x.Value.Path, (x.Value.Name, x.Value.On));
        var s = new WindowsSettings(r.User, t.Path + @"\notes.json", 99999);
        Assert.True(IsOn(s, x));
        s.Set(x, false);
        Assert.False(IsOn(s, x));
        s.PutBack();
        Assert.True(IsOn(s, x));
    }

    [Fact]
    public void Changes_made_elsewhere_are_kept()
    {
        using var r = new TestRegistry();
        using var t = new TempFolder();
        var x = WindowsSettings.All[1];
        var s = new WindowsSettings(r.User, t.Path + @"\notes.json", 99999);
        s.Set(x, true);
        TestRegistry.Put(r.User, x.Value.Path, (x.Value.Name, 7)); // in Windows itself
        s.PutBack();
        Assert.Equal(7, Value(r, x));

        // Something that is not a number is neither read nor written.
        TestRegistry.Put(r.User, x.Value.Path, ("other", 1));
        using (var k = r.User.CreateSubKey(x.Value.Path)) k.SetValue(x.Value.Name, "text", RegistryValueKind.String);
        Assert.False(s.Read().Single(y => y.Setting == x).Usable);
        Assert.Throws<IOException>(() => s.Set(x, true));
        Assert.Equal("text", Value(r, x));
    }

    [Fact]
    public void Older_Windows_shows_only_what_it_knows()
    {
        using var r = new TestRegistry();
        var s = new WindowsSettings(r.User, @"X:\none.json", 19045);
        Assert.Equal(WindowsSettings.All.Count(x => x.FromBuild == 0), s.Read().Count);
    }

    /// <summary>The tools are only looked up, never started here.</summary>
    [Fact]
    public void Repair_tools_are_those_of_Windows()
    {
        Assert.All(Repair.All, r =>
        {
            Assert.True(File.Exists(r.File), r.File);
            Assert.StartsWith(Environment.SystemDirectory, r.Command.FileName, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(r.NeedsAdministrator ? "runas" : "", r.Command.Verb);
        });
        // Windows 11 build 26300 refuses to clear the remembered addresses without an administrator.
        var addresses = Repair.All.Single(r => r.Tool == "ipconfig.exe");
        Assert.True(addresses.AskWhenRefused);
        Assert.Equal(("runas", addresses.File), (addresses.Asking.Verb, addresses.Asking.FileName));
        Assert.DoesNotContain(Repair.All, r => r.Arguments.Contains("/f", StringComparison.OrdinalIgnoreCase) && r.Tool == "chkdsk.exe");
    }

    [Fact]
    public void Offers_models_but_not_the_sign_in_beside_them()
    {
        using var t = new TempFolder();
        t.File(@".cache\huggingface\token", 40);
        t.File(@".cache\huggingface\hub\models--a--b\blobs\x", 5_000);
        t.File(@".cache\huggingface\hub\version.txt", 1);
        t.File(@".cache\whisper\small.pt", 4_000);
        t.File(@".ollama\id_ed25519", 400);
        t.File(@".ollama\models\blobs\y", 3_000);
        var groups = new List<JunkGroup>();
        new JunkFinder(new SafetyGuard()).AddModels(groups, t.Path, default);
        var g = Assert.Single(groups);
        Assert.False(g.TickedAtStart);
        Assert.Equal(["models", "models--a--b", "small.pt"], g.Items.Select(i => i.Name).Order());
    }

    [Theory]
    [InlineData("Intel(R) Core(TM) i7-1 CPU @ 2.10GHz", "Intel Core i7-1")]
    [InlineData("  AMD Ryzen 7   ", "AMD Ryzen 7")]
    [InlineData(null, "")]
    public void Tidies_names(string? name, string tidy) => Assert.Equal(tidy, Hardware.Tidy(name));

    [Theory, InlineData(0, null), InlineData(44, 44), InlineData(-5, null), InlineData(300, null)]
    public void Drops_impossible_temperatures(int raw, int? shown) => Assert.Equal(shown, Hardware.Plausible(raw));
}
