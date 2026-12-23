using System.Diagnostics;
using HusnexaDisk.Core.Safety;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Clean;

/// <summary>
/// Traces of what the user did, each kind on its own and never ticked: history can go while cookies, and
/// with them every sign-in, stay. Files that also hold something else (passwords, bookmarks, cards) are
/// never offered; that is why the history of Firefox is missing here.
/// </summary>
public sealed class PrivacyFinder(SafetyGuard guard, string local, string roaming, Func<string, bool> isRunning)
{
    private static readonly string[] History = ["History", "Visited Links", "Top Sites", "Shortcuts", "Network Action Predictor"];

    public PrivacyFinder(SafetyGuard guard) : this(guard, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), IsRunning) { }

    public List<JunkGroup> Find()
    {
        var groups = new List<JunkGroup>();
        AddChromium(groups, "Google Chrome", "chrome", @"Google\Chrome\User Data");
        AddChromium(groups, "Microsoft Edge", "msedge", @"Microsoft\Edge\User Data");
        AddChromium(groups, "Brave", "brave", @"BraveSoftware\Brave-Browser\User Data");
        AddCookies(groups, "Firefox", "firefox", Folders(Path.Combine(roaming, @"Mozilla\Firefox\Profiles")).SelectMany(p => WithParts(p, "cookies.sqlite")));

        string recent = Path.Combine(roaming, @"Microsoft\Windows\Recent");
        Add(groups, T("Recently opened files"), T("The list that Windows shows as recent files. The files themselves stay."),
            Directory.Exists(recent) ? Directory.EnumerateFiles(recent, "*.lnk") : [], null);
        return groups;
    }

    private void AddChromium(List<JunkGroup> groups, string name, string process, string folder)
    {
        var profiles = Folders(Path.Combine(local, folder)).Where(p => File.Exists(Path.Combine(p, "Preferences"))).ToList();
        Add(groups, T("{0} history", name), T("Visited pages, searches and the list of downloads. Downloaded files, bookmarks and passwords stay. If the browser syncs, your account may keep a copy."),
            profiles.SelectMany(p => History.SelectMany(h => WithParts(p, h))), Notice(name, process));
        AddCookies(groups, name, process, profiles.SelectMany(p => WithParts(p, "Cookies").Concat(WithParts(Path.Combine(p, "Network"), "Cookies"))));
    }

    private void AddCookies(List<JunkGroup> groups, string name, string process, IEnumerable<string> files) =>
        Add(groups, T("{0} cookies", name), T("Websites forget you, so you have to sign in to all of them again. Leave this unticked to stay signed in.")
            + (process == "firefox" ? " " + T("The history of Firefox is not offered, because it is in one file with the bookmarks.") : ""), files, Notice(name, process));

    private void Add(List<JunkGroup> groups, string title, string explanation, IEnumerable<string> files, string? notice)
    {
        var items = files.Where(f => !guard.CheckName(f).IsBlocked).Select(f => new FileInfo(f)).Where(f => f.Exists)
            .Select(f => new JunkItem(f.FullName, f.Length, f.LastWriteTime, false)).ToList();
        if (items.Count > 0) groups.Add(new(title, explanation, false, items, notice) { IsPrivate = true, IsLocked = notice is not null });
    }

    /// <summary>A database and the files it keeps beside itself; half of them alone would be a damaged database.</summary>
    private static IEnumerable<string> WithParts(string folder, string name) =>
        new[] { "", "-journal", "-wal", "-shm" }.Select(end => Path.Combine(folder, name + end)).Where(File.Exists);

    private string? Notice(string name, string process) => isRunning(process) ? T("{0} is open. Close it, then press Look again. If this line stays, it is still running in the background: end it in Task Manager.", name) : null;

    private static string[] Folders(string folder)
    {
        try { return Directory.Exists(folder) ? Directory.GetDirectories(folder) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool IsRunning(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }
}
