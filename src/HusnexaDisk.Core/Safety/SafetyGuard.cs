using System.Runtime.InteropServices;
using System.Text;
using HusnexaDisk.Core.Scan;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Safety;

public enum Verdict
{
    Allowed,
    /// <summary>May be moved, but it belongs to an installed app and that app may miss it.</summary>
    Careful,
    Blocked,
}

/// <param name="ContentMayGo">The item itself has to stay, but things inside it can be allowed (Documents, C:\\Users).</param>
public readonly record struct SafetyAnswer(Verdict Verdict, string Reason, bool ContentMayGo = true)
{
    public bool IsBlocked => Verdict == Verdict.Blocked;
}

/// <summary>
/// The one place that decides what this app may move. Every removal goes through <see cref="Check"/>,
/// also when the item came from one of the app's own lists.
/// </summary>
public sealed class SafetyGuard
{
    private static readonly string[] BlockedAtDriveRoot =
    [
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "Recovery", "Boot", "EFI",
        "System Volume Information", "Config.Msi", "MSOCache", "PerfLogs", "Windows.old", "Documents and Settings",
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "BOOTSECT.BAK", "DumpStack.log", "DumpStack.log.tmp",
    ];

    private readonly List<(string Path, string Reason)> _blockedTrees = [];
    private readonly HashSet<string> _blockedExact = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _exceptions = [];
    private readonly string _profile, _appData, _recent;

    public SafetyGuard()
    {
        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

        BlockTree(Folder(Environment.SpecialFolder.Windows), Mark("Part of Windows"));
        BlockTree(Folder(Environment.SpecialFolder.ProgramFiles), Mark("Installed programs"));
        BlockTree(Folder(Environment.SpecialFolder.ProgramFilesX86), Mark("Installed programs"));
        BlockTree(Environment.GetEnvironmentVariable("ProgramW6432"), Mark("Installed programs"));
        BlockTree(Folder(Environment.SpecialFolder.CommonApplicationData), Mark("Shared data of installed programs"));
        // The portable exe usually lies in Downloads: only the exe is the app there, not everything beside it.
        foreach (string place in OwnPlaces(AppContext.BaseDirectory, Environment.ProcessPath)) BlockTree(place, Mark("This app itself"));

        _profile = Folder(Environment.SpecialFolder.UserProfile);
        string local = Folder(Environment.SpecialFolder.LocalApplicationData);
        _appData = Path.Combine(_profile, "AppData");
        BlockTree(Path.Combine(local, "Programs"), Mark("Installed programs"));
        BlockTree(Path.Combine(local, "Packages"), Mark("Data of Microsoft Store apps"));
        BlockTree(Path.Combine(local, @"Microsoft\Windows"), Mark("Part of Windows"));
        BlockTree(Path.Combine(local, @"Microsoft\WindowsApps"), Mark("Part of Windows"));
        BlockTree(Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows"), Mark("Part of Windows"));
        _recent = Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Recent");
        BlockTree(Path.Combine(local, "Husnexa Disk"), Mark("This app itself"));
        _exceptions.Add(Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"));
        _exceptions.Add(Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"));

        foreach (string? p in new[]
        {
            _profile, Path.GetDirectoryName(_profile), _appData, local, Path.Combine(_appData, "LocalLow"),
            Folder(Environment.SpecialFolder.ApplicationData), Path.Combine(local, "Microsoft"), Path.Combine(local, "Temp"),
            Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
            Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.MyDocuments),
            Folder(Environment.SpecialFolder.MyPictures), Folder(Environment.SpecialFolder.MyMusic),
            Folder(Environment.SpecialFolder.MyVideos), Folder(Environment.SpecialFolder.CommonDesktopDirectory),
            Folder(Environment.SpecialFolder.CommonDocuments), KnownFolders.Downloads,
            Path.Combine(_profile, "Desktop"), Path.Combine(_profile, "Documents"), Path.Combine(_profile, "Pictures"),
            Path.Combine(_profile, "Music"), Path.Combine(_profile, "Videos"),
            Environment.GetEnvironmentVariable("OneDrive"),
        })
            if (!string.IsNullOrEmpty(p)) _blockedExact.Add(Path.TrimEndingDirectorySeparator(p));
    }

    internal static IEnumerable<string> OwnPlaces(string folder, string? exe)
    {
        if (File.Exists(Path.Combine(folder, "unins000.exe")) || File.Exists(Path.Combine(folder, "HusnexaDisk.Core.dll"))) yield return folder;
        if (exe is null) yield break;
        yield return exe;
        // The parts of .NET that the portable exe unpacks and uses while it runs.
        string parts = Path.Combine(".net", Path.GetFileNameWithoutExtension(exe));
        yield return Path.Combine(Path.GetTempPath(), parts);
        // The same folder once more: Windows can give the first one with a shortened user name.
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", parts);
    }

    /// <summary>The folder of the made-up person in the sample pictures.</summary>
    internal string? SampleProfile { get; set; }

    /// <summary>
    /// The same rules for the other accounts of this PC. They matter as administrator, when Windows lets
    /// the app into all of them, and the account that runs the app may not be the one of the person at the PC.
    /// </summary>
    private SafetyAnswer? OtherAccount(string full)
    {
        string? users = Path.GetDirectoryName(_profile);
        if (users is null || !IsUnder(full, users) || full.Equals(_profile, StringComparison.OrdinalIgnoreCase) || IsUnder(full, _profile)) return null;
        string[] parts = full[(users.Length + 1)..].Split('\\');
        if (SampleProfile is not null && parts[0].Equals(SampleProfile, StringComparison.OrdinalIgnoreCase)) return null;
        bool Is(int part, params string[] names) => names.Contains(parts[part], StringComparer.OrdinalIgnoreCase);
        if (Is(0, "Default", "Default User", "All Users")) return Block(T("Part of Windows"));
        if (File.Exists(full) && parts.Length == 1) return null;
        if (parts.Length == 1) return BlockOnlyItself(T("Windows needs this folder"));
        if (Is(1, "AppData")) return Block(T("Part of Windows or of installed programs"));
        if (parts.Length > 2) return null;
        if (parts[1].StartsWith("ntuser", StringComparison.OrdinalIgnoreCase)) return Block(T("Your Windows account settings"));
        return Is(1, "Desktop", "Documents", "Downloads", "Pictures", "Music", "Videos", "OneDrive") ? BlockOnlyItself(T("Windows needs this folder")) : null;
    }

    private void BlockTree(string? path, string reason)
    {
        if (!string.IsNullOrEmpty(path)) _blockedTrees.Add((Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), reason));
    }

    /// <summary>Quick answer from the name alone, for lists. <see cref="Check"/> is the one that counts.</summary>
    public SafetyAnswer CheckName(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            return Block(T("Not on a local drive"));
        // Explorer cannot handle names that end in a dot or space; Windows would quietly pick another file.
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!full.Equals(Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase))
            return Block(T("Unusual path"));
        if (full.Length <= 3) return BlockOnlyItself(T("A whole drive"));
        if (full.AsSpan(2).Contains(':')) return Block(T("Unusual path"));

        string first = full[3..].Split('\\')[0];
        if (first.StartsWith('$') || BlockedAtDriveRoot.Contains(first, StringComparer.OrdinalIgnoreCase))
            return Block(T("Part of Windows or of installed programs"));

        if (_blockedExact.Contains(full)) return BlockOnlyItself(T("Windows needs this folder"));
        foreach (string important in _blockedExact)
            if (IsUnder(important, full)) return BlockOnlyItself(T("Contains folders that Windows needs"));

        if (OtherAccount(full) is { } other) return other;

        // The shortcuts of the recent files list, but not the folders beside them, which hold pinned places.
        bool recent = Path.GetDirectoryName(full)!.Equals(_recent, StringComparison.OrdinalIgnoreCase) && full.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

        if (!recent && !_exceptions.Exists(e => IsUnder(full, e)))
            foreach (var (tree, reason) in _blockedTrees)
            {
                if (full.Equals(tree, StringComparison.OrdinalIgnoreCase) || IsUnder(full, tree)) return Block(T(reason));
                if (IsUnder(tree, full)) return BlockOnlyItself(T("Contains: {0}", T(reason)));
            }

        if (Path.GetDirectoryName(full)!.Equals(_profile, StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(full).StartsWith("ntuser", StringComparison.OrdinalIgnoreCase))
            return Block(T("Your Windows account settings"));
        if (Path.GetFileName(full).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return Block(T("Part of Windows"));

        return IsUnder(full, _appData) && !IsUnder(full, Path.Combine(_appData, @"Local\Temp"))
            ? new SafetyAnswer(Verdict.Careful, T("Belongs to an app on this PC"))
            : new SafetyAnswer(Verdict.Allowed, "");
    }

    /// <summary>The full check, made right before anything is moved: name, attributes, and where the path really leads.</summary>
    public SafetyAnswer Check(string path)
    {
        var byName = CheckName(path);
        if (byName.IsBlocked) return byName;

        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Block(T("Not found, or Windows does not allow access")); }

        if ((attributes & FileAttributes.ReparsePoint) != 0 && new FileInfo(path).LinkTarget is not null)
            return Block(T("A link to another place"));

        // A folder on the way may be a junction into Windows; short 8.3 names are resolved here too.
        string? real = RealPath(Path.GetDirectoryName(path)!);
        if (real is null) return Block(T("Windows does not say where this path leads"));
        var byRealPlace = CheckName(Path.Combine(real, Path.GetFileName(Path.TrimEndingDirectorySeparator(path))));
        return byRealPlace.IsBlocked ? byRealPlace : byName;
    }

    private static SafetyAnswer Block(string reason) => new(Verdict.Blocked, reason, false);
    private static SafetyAnswer BlockOnlyItself(string reason) => new(Verdict.Blocked, reason);

    private static bool IsUnder(string path, string folder) =>
        path.Length > folder.Length && path[folder.Length] == '\\' && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);

    private static string? RealPath(string folder)
    {
        using var handle = FolderWalker.CreateFile(FolderWalker.LongPath(folder), 0, 7, 0, 3, 0x02000000, 0);
        if (handle.IsInvalid) return null;
        var text = new StringBuilder(1024);
        uint n = GetFinalPathNameByHandle(handle, text, (uint)text.Capacity, 0);
        if (n > text.Capacity)
        {
            text.Capacity = (int)n;
            n = GetFinalPathNameByHandle(handle, text, (uint)text.Capacity, 0);
        }
        if (n == 0) return null;
        string s = text.ToString();
        if (s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + s[8..];
        return s.StartsWith(@"\\?\", StringComparison.Ordinal) ? s[4..] : s;
    }

    [DllImport("kernel32", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, StringBuilder path, uint size, uint flags);
}
