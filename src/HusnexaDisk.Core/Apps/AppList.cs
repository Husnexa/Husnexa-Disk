using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HusnexaDisk.Core.Apps;

public sealed record InstalledApp(string Name, string Publisher, string Version, long Bytes, DateTime? Installed, string Location,
    string IconFile, string File, string Arguments, bool ForAllUsers, string KeyPath);

/// <summary>
/// The programs Windows lists under "Installed apps", without Microsoft Store apps. Reading only:
/// removing an app is the work of the app's own uninstaller.
/// </summary>
public sealed partial class AppList(RegistryKey user, RegistryKey machine)
{
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall", Uninstall32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public AppList() : this(Registry.CurrentUser, Registry.LocalMachine) { }

    public List<InstalledApp> Read()
    {
        var apps = new List<InstalledApp>();
        Read(machine, Uninstall, true, apps);
        Read(machine, Uninstall32, true, apps);
        Read(user, Uninstall, false, apps);
        return [.. apps.DistinctBy(a => (a.Name, a.Version, a.File.ToLowerInvariant(), a.Arguments)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public bool IsInstalled(InstalledApp app)
    {
        using var key = (app.ForAllUsers ? machine : user).OpenSubKey(app.KeyPath);
        return key?.GetValue("DisplayName") is not null;
    }

    private static void Read(RegistryKey root, string path, bool all, List<InstalledApp> apps)
    {
        using var list = root.OpenSubKey(path);
        foreach (string id in list?.GetSubKeyNames() ?? [])
        {
            using var k = list!.OpenSubKey(id);
            if (k is null) continue;
            string Text(string name) => (k.GetValue(name) as string ?? "").Trim();
            string name = Text("DisplayName"), command = Text("UninstallString");
            // The same rules as Windows: parts of other programs and updates have no line of their own.
            if (name.Length == 0 || command.Length == 0 || k.GetValue("SystemComponent") is 1 || k.GetValue("NoRemove") is 1
                || Text("ParentKeyName").Length > 0 || Text("ReleaseType") is "Update" or "Hotfix" or "Security Update") continue;
            if (name.StartsWith("Husnexa Disk", StringComparison.OrdinalIgnoreCase)) continue; // cannot remove itself while running

            var (file, arguments) = CommandLine.Split(command);
            if (Path.GetFileNameWithoutExtension(file).Equals("msiexec", StringComparison.OrdinalIgnoreCase))
            {
                // Many packages register /I, which offers to change the app instead of removing it.
                var product = Product().Match(arguments);
                if (!product.Success) product = Product().Match(id);
                if (!product.Success) continue;
                (file, arguments) = (Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/x " + product.Value);
            }
            DateTime? installed = DateTime.TryParseExact(Text("InstallDate"), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            long size = k.GetValue("EstimatedSize") is int kb ? (uint)kb * 1024L : 0;
            apps.Add(new(name, Text("Publisher"), Text("DisplayVersion"), size, installed, Text("InstallLocation").Trim('"').TrimEnd('\\'),
                Text("DisplayIcon").Split(',')[0].Trim('"'), file, arguments, all, path + "\\" + id));
        }
    }

    [GeneratedRegex(@"\{[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}\}")]
    private static partial Regex Product();
}
