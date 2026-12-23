using System.Diagnostics;
using HusnexaDisk.Core.Safety;
using HusnexaDisk.Core.Scan;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Clean;

public sealed record JunkItem(string Path, long Bytes, DateTime Modified, bool IsFolder)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

public sealed record JunkGroup(string Title, string Explanation, bool TickedAtStart, IReadOnlyList<JunkItem> Items, string? Notice = null)
{
    /// <summary>Traces of the user, not leftovers of programs.</summary>
    public bool IsPrivate { get; init; }
    /// <summary>In use now, so nothing in it can be ticked.</summary>
    public bool IsLocked { get; init; }
    /// <summary>Folders that may only go as long as nothing is in them.</summary>
    public bool IsEmptyFolders { get; init; }
    public long Bytes => Items.Sum(i => i.Bytes);
}

/// <summary>Finds leftovers that programs make again by themselves. It only looks; it never removes.</summary>
public sealed class JunkFinder(SafetyGuard guard)
{
    /// <summary>A temporary file younger than this may still be in use.</summary>
    public static readonly TimeSpan TempAge = TimeSpan.FromDays(2);
    public static readonly TimeSpan DownloadAge = TimeSpan.FromDays(90);

    /// <summary>Apps that are a browser inside keep the same cache folders as one.</summary>
    private static readonly string[] Caches = ["Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "cache2", "startupCache", "CachedData", "CachedExtensionVSIXs"];

    private static readonly (string Name, string Process, string Folder)[] Apps =
    [
        ("Discord", "Discord", "discord"), ("Slack", "slack", "Slack"), ("Microsoft Teams", "Teams", @"Microsoft\Teams"), ("Notion", "Notion", "Notion"),
        ("Visual Studio Code", "Code", "Code"), ("Cursor", "Cursor", "Cursor"), ("Windsurf", "Windsurf", "Windsurf"),
        ("Claude", "claude", "Claude"), ("ChatGPT", "ChatGPT", "ChatGPT"), ("Signal", "Signal", "Signal"), ("Figma", "Figma", "Figma"), ("Obsidian", "obsidian", "obsidian"),
        ("Postman", "Postman", "Postman"), ("GitHub Desktop", "GitHubDesktop", "GitHub Desktop"),
    ];

    public List<JunkGroup> Find(CancellationToken cancel)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var groups = new List<JunkGroup>
        {
            new(T("Temporary files"), T("Left behind by programs and installers. Only items nobody has changed for 2 days."), true,
                Inside(Path.Combine(local, "Temp"), TempAge, cancel)),
            new(T("Crash reports"), T("Memory dumps and error reports of programs that stopped working."), true,
            [
                .. Inside(Path.Combine(local, "CrashDumps"), TimeSpan.Zero, cancel),
                .. Inside(Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"), TimeSpan.Zero, cancel),
                .. Inside(Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"), TimeSpan.Zero, cancel),
            ]),
        };

        AddBrowser(groups, "Google Chrome", "chrome", Path.Combine(local, @"Google\Chrome\User Data"), cancel);
        AddBrowser(groups, "Microsoft Edge", "msedge", Path.Combine(local, @"Microsoft\Edge\User Data"), cancel);
        AddBrowser(groups, "Brave", "brave", Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"), cancel);
        AddBrowser(groups, "Vivaldi", "vivaldi", Path.Combine(local, @"Vivaldi\User Data"), cancel);
        AddBrowser(groups, "Opera", "opera", Path.Combine(local, "Opera Software"), cancel); // one profile
        AddBrowser(groups, "Opera", "opera", Path.Combine(local, @"Opera Software\Opera Stable"), cancel); // several profiles
        AddBrowser(groups, "Firefox", "firefox", Path.Combine(local, @"Mozilla\Firefox\Profiles"), cancel);

        AddApps(groups, roaming, IsRunning, cancel);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        AddDeveloper(groups, local, profile, cancel);
        AddModels(groups, profile, cancel);
        groups.Add(new(T("Video editing previews"), T("Preview files of Adobe Premiere Pro, After Effects and Media Encoder. They are made again when you open a project, which then takes longer. Close these programs first."), false,
        [
            .. Inside(Path.Combine(roaming, @"Adobe\Common\Media Cache Files"), TempAge, cancel),
            .. Inside(Path.Combine(roaming, @"Adobe\Common\Peak Files"), TempAge, cancel),
        ]));

        groups.Add(new(T("Graphics shader cache"), T("Made again by games and the graphics driver. The first start of a game can take longer afterwards."), false,
        [
            .. Inside(Path.Combine(local, @"NVIDIA\DXCache"), TempAge, cancel),
            .. Inside(Path.Combine(local, @"NVIDIA\GLCache"), TempAge, cancel),
            .. Inside(Path.Combine(local, @"AMD\DxCache"), TempAge, cancel),
            .. Inside(Path.Combine(local, "D3DSCache"), TempAge, cancel),
            .. Inside(Path.Combine(roaming, @"..\LocalLow\Intel\ShaderCache"), TempAge, cancel),
        ]));

        groups.Add(new(T("Old downloads"), T("Files directly in Downloads that are older than 90 days. Folders are not listed. These may be yours to keep, so nothing is ticked."), false,
            OldFiles(KnownFolders.Downloads, DownloadAge, cancel)));
        groups.Add(new(T("Empty folders"), T("Folders without a single file, in Documents, Desktop, Downloads, Pictures, Music and Videos. They take no space but fill the view. A program may still expect one, so nothing is ticked."), false,
            EmptyFolders.Find(guard, cancel)) { IsEmptyFolders = true });

        cancel.ThrowIfCancellationRequested();
        groups.RemoveAll(g => g.Items.Count == 0);
        groups.AddRange(new PrivacyFinder(guard).Find());
        return groups;
    }

    private void AddBrowser(List<JunkGroup> groups, string name, string process, string profiles, CancellationToken cancel)
    {
        if (!Directory.Exists(profiles)) return;
        var items = SafeFolders(profiles).SelectMany(p => CachesIn(p, cancel)).ToList();
        if (items.Count == 0) return;
        bool running = IsRunning(process);
        groups.Add(new(T("{0} cache", name), T("Copies of web pages and pictures. Passwords, history and bookmarks are not touched."), !running, items,
            running ? T("{0} is open. Close it first, otherwise Windows keeps these files.", name) : null));
    }

    internal void AddApps(List<JunkGroup> groups, string roaming, Func<string, bool> isRunning, CancellationToken cancel)
    {
        foreach (var (name, process, folder) in Apps)
        {
            var items = CachesIn(Path.Combine(roaming, folder), cancel);
            if (items.Count > 0)
                groups.Add(new(T("{0} cache", name), T("Copies that the app loads again. Your messages, files, settings and sign-in stay."), false, items,
                    isRunning(process) ? T("{0} is open. Close it first, otherwise Windows keeps these files.", name) : null));
        }
    }

    internal void AddDeveloper(List<JunkGroup> groups, string local, string profile, CancellationToken cancel)
    {
        string[] folders =
        [
            Path.Combine(local, @"npm-cache\_cacache"), Path.Combine(local, @"pip\cache"), Path.Combine(local, @"Yarn\Cache"), Path.Combine(local, @"uv\cache"), Path.Combine(local, "go-build"),
            Path.Combine(local, @"NuGet\v3-cache"), Path.Combine(profile, @".nuget\packages"), Path.Combine(profile, @".gradle\caches"),
            Path.Combine(local, "pnpm-cache"), Path.Combine(local, @"electron\Cache"), Path.Combine(local, @"electron-builder\Cache"), Path.Combine(local, @"Composer\files"), Path.Combine(profile, @".cargo\registry\cache"),
        ];
        groups.Add(new(T("Developer caches"), T("Packages of npm, pip, NuGet, Gradle and similar tools. They are downloaded again when a project needs them, which takes time and internet."), false,
            [.. folders.Select(f => AsItem(f, cancel)).OfType<JunkItem>()]));
    }

    /// <summary>One line per model, because each is large and some may still be needed.</summary>
    internal void AddModels(List<JunkGroup> groups, string profile, CancellationToken cancel)
    {
        // Beside the models, this folder holds the sign-in of the user, so only names that are models are offered.
        var items = Inside(Path.Combine(profile, @".cache\huggingface\hub"), TimeSpan.Zero, cancel)
            .FindAll(i => i.Name.StartsWith("models--", StringComparison.Ordinal) || i.Name.StartsWith("datasets--", StringComparison.Ordinal));
        items.AddRange(Inside(Path.Combine(profile, @".cache\torch\hub\checkpoints"), TimeSpan.Zero, cancel));
        items.AddRange(Inside(Path.Combine(profile, @".cache\whisper"), TimeSpan.Zero, cancel));
        if (AsItem(Path.Combine(profile, @".ollama\models"), cancel) is { } ollama) items.Add(ollama);
        items.RemoveAll(i => i.Bytes == 0);
        groups.Add(new(T("AI models"), T("Models that programs on this PC downloaded. A program that needs one stops working offline until it has downloaded it again. Models you made yourself are not downloaded again."), false, items));
    }

    private List<JunkItem> CachesIn(string folder, CancellationToken cancel) =>
        [.. SafeFolders(folder).Where(f => Caches.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)).Select(f => AsItem(f, cancel)).OfType<JunkItem>()];

    /// <summary>A whole cache folder as one item, or null when there is nothing in it to offer.</summary>
    private JunkItem? AsItem(string folder, CancellationToken cancel) =>
        Directory.Exists(folder) && new DirectoryInfo(folder).LinkTarget is null && Allowed(folder) && Look(folder, cancel) is { Size: > 0 } found
            ? new JunkItem(folder, found.Size, Newest(found), true) : null;

    /// <summary>The direct content of a folder; a subfolder counts as old only when everything in it is old.</summary>
    internal List<JunkItem> Inside(string folder, TimeSpan minimumAge, CancellationToken cancel)
    {
        var items = new List<JunkItem>();
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder)) return items;
        long limit = (DateTime.Now - minimumAge).ToFileTime();
        foreach (var entry in Look(folder, cancel)?.Children ?? [])
        {
            string path = Path.Combine(folder, entry.Name);
            if (entry.Has(NodeFlags.Link) || !Allowed(path)) continue;
            long newest = NewestTime(entry);
            if (newest <= limit) items.Add(new JunkItem(path, entry.Size, DiskNode.TimeOf(newest), entry.IsFolder));
        }
        items.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
        return items;
    }

    internal List<JunkItem> OldFiles(string folder, TimeSpan minimumAge, CancellationToken cancel) =>
        Inside(folder, minimumAge, cancel).FindAll(i => !i.IsFolder);

    private bool Allowed(string path) => !guard.CheckName(path).IsBlocked;

    private static DiskNode? Look(string folder, CancellationToken cancel)
    {
        try { return FolderWalker.Scan(folder, new ScanProgress(), cancel); }
        catch (IOException) { return null; } // gone or not ours: nothing to offer
    }

    internal static DateTime Newest(DiskNode node) => NewestTime(node) is var n && n != long.MaxValue ? DiskNode.TimeOf(n) : node.ModifiedTime;

    /// <summary>The latest change anywhere inside. A folder with a part that cannot be read counts as in use.</summary>
    internal static long NewestTime(DiskNode node)
    {
        long newest = Math.Max(node.Created, node.Modified);
        foreach (var folder in node.FoldersFromTop())
        {
            if (folder.Has(NodeFlags.Unreadable)) return long.MaxValue;
            foreach (var c in folder.Children) newest = Math.Max(newest, Math.Max(c.Created, c.Modified));
        }
        return newest;
    }

    private static string[] SafeFolders(string folder)
    {
        try { return Directory.GetDirectories(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool IsRunning(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }
}
