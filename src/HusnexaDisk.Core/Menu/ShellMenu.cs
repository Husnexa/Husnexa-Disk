using HusnexaDisk.Core.Apps;
using Microsoft.Win32;

namespace HusnexaDisk.Core.Menu;

[Flags]
public enum MenuPlace { None = 0, Files = 1, Folders = 2, Background = 4, Drives = 8 }

/// <param name="Keys">Registry keys of a command entry. Empty for an extension, which is known by its <paramref name="Class"/>.</param>
/// <param name="NeedsAdministrator">The entry was added for all users in a way only an administrator can change.</param>
public sealed record MenuEntry(string Name, MenuPlace Places, string? File, bool Enabled, bool NeedsAdministrator, string? Class, IReadOnlyList<string> Keys)
{
    public string Id => Class ?? string.Join('|', Keys);
}

/// <summary>
/// Entries that programs added to the right-click menu of Explorer. They are only switched off with the two
/// switches Windows has for this ("LegacyDisable" and the list of blocked extensions), never removed.
/// </summary>
public sealed class ShellMenu(RegistryKey user, RegistryKey machine)
{
    private const string Classes = @"Software\Classes\", Blocked = @"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
    private static readonly (string Key, MenuPlace Place)[] Kinds =
    [
        ("*", MenuPlace.Files), ("AllFilesystemObjects", MenuPlace.Files | MenuPlace.Folders), ("Directory", MenuPlace.Folders),
        ("Folder", MenuPlace.Folders), (@"Directory\Background", MenuPlace.Background), ("Drive", MenuPlace.Drives),
    ];
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

    public ShellMenu() : this(Registry.CurrentUser, Registry.LocalMachine) { }

    /// <summary>Entries of other programs; those of Windows itself are only counted.</summary>
    public (List<MenuEntry> Entries, int OfWindows) Read()
    {
        var all = new Dictionary<string, MenuEntry>(StringComparer.OrdinalIgnoreCase);
        var windows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (bool forAll in new[] { false, true })
            foreach (var (kind, place) in Kinds)
            {
                Commands(forAll, kind, place, all, windows);
                Extensions(forAll, kind, place, all, windows);
            }
        return ([.. all.Values.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)], windows.Count);
    }

    /// <summary>Throws <see cref="UnauthorizedAccessException"/> when only an administrator may change the entry.</summary>
    public void Set(MenuEntry entry, bool enabled)
    {
        if (entry.Class is { } id)
        {
            if (!enabled)
            {
                using var list = user.CreateSubKey(Blocked);
                list.SetValue(id, entry.Name);
                return;
            }
            foreach (var root in new[] { user, machine })
            {
                using (var look = root.OpenSubKey(Blocked)) if (look?.GetValue(id) is null) continue;
                using var list = Writable(root, Blocked);
                list.DeleteValue(id, false);
            }
            return;
        }
        foreach (string path in entry.Keys)
        {
            using var key = Writable(path[0] == 'U' ? user : machine, path[2..]);
            if (enabled) key.DeleteValue("LegacyDisable", false);
            else key.SetValue("LegacyDisable", "");
        }
    }

    private static RegistryKey Writable(RegistryKey root, string path)
    {
        try { return root.OpenSubKey(path, true) ?? throw new IOException("This entry is no longer there."); }
        catch (System.Security.SecurityException e) { throw new UnauthorizedAccessException(e.Message, e); }
    }

    private void Commands(bool forAll, string kind, MenuPlace place, Dictionary<string, MenuEntry> all, HashSet<string> windows)
    {
        string path = Classes + kind + @"\shell";
        using var shell = (forAll ? machine : user).OpenSubKey(path);
        foreach (string verb in shell?.GetSubKeyNames() ?? [])
        {
            using var key = shell!.OpenSubKey(verb);
            using var run = key?.OpenSubKey("command");
            if (key is null || key.GetValue("ProgrammaticAccessOnly") is not null) continue;
            string command = run?.GetValue(null) as string ?? "";
            string? file = command.Length == 0 ? null : CommandLine.FindFile(CommandLine.Split(command).File) ?? CommandLine.Split(command).File;
            if (forAll && (file is null || IsOfWindows(file))) { windows.Add(verb); continue; }

            string title = (key.GetValue("MUIVerb") as string ?? key.GetValue(null) as string ?? "").Replace("&", "");
            if (title.Length == 0 || title.StartsWith('@')) title = verb;
            string id = (forAll ? "M|" : "U|") + verb + "|" + file;
            Merge(all, id, new(title, place, file, key.GetValue("LegacyDisable") is null, forAll, null, [(forAll ? "M:" : "U:") + path + "\\" + verb]));
        }
    }

    private void Extensions(bool forAll, string kind, MenuPlace place, Dictionary<string, MenuEntry> all, HashSet<string> windows)
    {
        using var handlers = (forAll ? machine : user).OpenSubKey(Classes + kind + @"\shellex\ContextMenuHandlers");
        foreach (string name in handlers?.GetSubKeyNames() ?? [])
        {
            using var key = handlers!.OpenSubKey(name);
            string? id = new[] { key?.GetValue(null) as string, name }.FirstOrDefault(s => Guid.TryParse(s, out _));
            if (id is null) continue;
            id = Guid.Parse(id).ToString("B").ToUpperInvariant();

            string title = "", file = "";
            foreach (var root in new[] { user, machine })
            {
                using var c = root.OpenSubKey(Classes + @"CLSID\" + id);
                using var server = c?.OpenSubKey("InprocServer32");
                if (file.Length == 0) file = Environment.ExpandEnvironmentVariables(server?.GetValue(null) as string ?? "").Trim('"');
                if (title.Length == 0) title = c?.GetValue(null) as string ?? "";
            }
            if (file.Length > 0 && !Path.IsPathFullyQualified(file)) file = Path.Combine(Environment.SystemDirectory, file);
            if (file.Length == 0 || IsOfWindows(file)) { windows.Add(id); continue; }
            if (!Guid.TryParse(name, out _)) title = name;

            bool byUser = IsBlocked(user, id), byMachine = IsBlocked(machine, id);
            Merge(all, id, new(title.Length > 0 ? title : Path.GetFileName(file), place, file, !byUser && !byMachine, byMachine, id, []));
        }
    }

    private static bool IsBlocked(RegistryKey root, string id) { using var list = root.OpenSubKey(Blocked); return list?.GetValue(id) is not null; }

    private static void Merge(Dictionary<string, MenuEntry> all, string id, MenuEntry e) =>
        all[id] = !all.TryGetValue(id, out var old) ? e : old with { Places = old.Places | e.Places, Enabled = old.Enabled || e.Enabled, Keys = [.. old.Keys, .. e.Keys] };

    private static bool IsOfWindows(string file) =>
        file.StartsWith(Windows, StringComparison.OrdinalIgnoreCase) || file.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase);
}
