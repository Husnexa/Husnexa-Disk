using System.Text.RegularExpressions;
using HusnexaDisk.Core.Clean;
using HusnexaDisk.Core.Scan;

namespace HusnexaDisk.Core.Apps;

/// <summary>
/// Looks for folders an uninstalled app left behind. A folder counts only when its whole name is the name
/// of the app, and never when an app that is still installed has a claim to it. It only looks.
/// </summary>
public static partial class LeftoverFinder
{
    private static readonly HashSet<string> TooGeneral =
    [
        "app", "apps", "bin", "application", "applications", "install", "installer", "setup", "uninstall", "uninst", "uninstaller", "program", "programs",
        "launcher", "client", "server", "update", "updater", "desktop", "common", "commonfiles", "data", "files", "tools", "windows", "microsoft", "temp",
        "packages", "users", "user", "public", "system", "system32", "games", "downloads", "documents", "current", "x64", "x86", "win64", "win32", "icon", "main", "resources",
    ];

    public static string[] Places { get; } =
    [.. new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    }.Where(p => p.Length > 0)];

    public static List<JunkItem> Find(InstalledApp gone, IReadOnlyList<InstalledApp> stillThere, IEnumerable<string> places, CancellationToken cancel)
    {
        var names = NamesOf(gone);
        string maker = Maker(gone.Publisher);
        var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string place in places)
            foreach (string folder in Folders(place))
            {
                string plain = Plain(Path.GetFileName(folder));
                if (names.Contains(plain)) found.Add(folder);
                else if (maker.Length > 0 && plain == maker)
                    foreach (string inner in Folders(folder))
                        if (names.Contains(Plain(Path.GetFileName(inner)))) found.Add(inner);
            }

        // The install folder may be anywhere. Its own name proves nothing there, so the app's name has to match.
        if (Path.IsPathFullyQualified(gone.Location) && gone.Location.Count(c => c == '\\') >= 2 && Directory.Exists(gone.Location)
            && Plain(Path.GetFileName(gone.Location)) is var last && !TooGeneral.Contains(last) && last == Plain(gone.Name)) found.Add(gone.Location);

        var claimed = stillThere.SelectMany(NamesOf).ToHashSet();
        var items = new List<JunkItem>();
        foreach (string folder in found)
        {
            cancel.ThrowIfCancellationRequested();
            if (claimed.Contains(Plain(Path.GetFileName(folder)))) continue;
            if (stillThere.Any(a => (a.Location + "\\").StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)
                || a.File.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                var tree = FolderWalker.Scan(folder, new ScanProgress(), cancel);
                items.Add(new JunkItem(folder, tree.Allocated, tree.ModifiedTime, true));
            }
            catch (IOException) { items.Add(new JunkItem(folder, 0, DateTime.MinValue, true)); }
        }
        return items;
    }

    internal static HashSet<string> NamesOf(InstalledApp app)
    {
        var names = new HashSet<string> { Plain(app.Name) };
        // "Google Chrome" by Google keeps its data in Google\Chrome.
        string maker = Maker(app.Publisher), name = Plain(app.Name);
        if (maker.Length > 0 && name.StartsWith(maker, StringComparison.Ordinal)) names.Add(name[maker.Length..]);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (app.Location.Length > 3) names.Add(Plain(Path.GetFileName(app.Location)));
        if (app.IconFile.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !app.IconFile.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
            names.Add(Plain(Path.GetFileNameWithoutExtension(app.IconFile)));
        names.RemoveWhere(n => n.Length < 3 || TooGeneral.Contains(n) || n == maker);
        return names;
    }

    private static string Maker(string publisher)
    {
        string plain = Plain(Company().Replace(publisher, " "));
        return plain.Length < 3 || TooGeneral.Contains(plain) ? "" : plain;
    }

    internal static string Plain(string name) =>
        string.Concat(Extras().Replace(name, " ").Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static string[] Folders(string folder)
    {
        try { return Directory.Exists(folder) ? Array.FindAll(Directory.GetDirectories(folder), f => (File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    [GeneratedRegex(@"\([^)]*\)|\bversion\b|\bv?\d+(\.\d+)+\b|\b(x64|x86|64-?bit|32-?bit)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Extras();

    [GeneratedRegex(@"\b(inc|llc|ltd|limited|corp|corporation|gmbh|co|company|s\.?r\.?o|technologies|software)\b\.?|,", RegexOptions.IgnoreCase)]
    private static partial Regex Company();
}
