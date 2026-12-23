using System.Diagnostics;
using Microsoft.Win32;

namespace HusnexaDisk.Core.Apps;

/// <param name="Approved">The place where Windows notes whether this entry may start.</param>
public sealed record StartupItem(string Name, string Command, string? File, bool ForAllUsers, bool Enabled, string Approved, string ValueName);

/// <summary>
/// Programs that start with Windows. Switching one off writes the same note as Task Manager; the entry
/// itself is never removed, so it can always be switched on again, here or in Task Manager.
/// </summary>
public sealed class StartupList(RegistryKey user, RegistryKey machine, string userFolder, string commonFolder)
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public StartupList() : this(Registry.CurrentUser, Registry.LocalMachine,
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)) { }

    public List<StartupItem> Read()
    {
        var items = new List<StartupItem>();
        FromKey(user, Run, false, "Run", items);
        FromKey(machine, Run, true, "Run", items);
        FromKey(machine, Run32, true, "Run32", items);
        FromFolder(userFolder, false, items);
        FromFolder(commonFolder, true, items);
        items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return items;
    }

    /// <summary>Throws <see cref="UnauthorizedAccessException"/> for entries of all users without administrator rights.</summary>
    public void Set(StartupItem item, bool enabled)
    {
        using var key = (item.ForAllUsers ? machine : user).CreateSubKey(ApprovedRoot + item.Approved);
        var note = new byte[12];
        note[0] = (byte)(enabled ? 2 : 3);
        if (!enabled) BitConverter.TryWriteBytes(note.AsSpan(4), DateTime.UtcNow.ToFileTimeUtc());
        key.SetValue(item.ValueName, note, RegistryValueKind.Binary);
    }

    private void FromKey(RegistryKey root, string path, bool all, string approved, List<StartupItem> items)
    {
        using var key = root.OpenSubKey(path);
        foreach (string name in key?.GetValueNames() ?? [])
        {
            if (name.Length == 0 || key!.GetValue(name) is not string { Length: > 0 } command) continue;
            items.Add(Make(name, command, CommandLine.FindFile(CommandLine.Split(command).File), all, approved, name));
        }
    }

    private void FromFolder(string folder, bool all, List<StartupItem> items)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string file in Directory.GetFiles(folder))
            if (!Path.GetFileName(file).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                items.Add(Make(Path.GetFileNameWithoutExtension(file), file, file, all, "StartupFolder", Path.GetFileName(file)));
    }

    private StartupItem Make(string name, string command, string? file, bool all, string approved, string valueName)
    {
        using var key = (all ? machine : user).OpenSubKey(ApprovedRoot + approved);
        // Odd first byte = switched off. No note at all = never touched, so it starts.
        bool enabled = key?.GetValue(valueName) is not byte[] { Length: > 0 } note || (note[0] & 1) == 0;
        return new(name, command, file, all, enabled, approved, valueName);
    }

    public static string MakerOf(string? file)
    {
        try { return file is null ? "" : (FileVersionInfo.GetVersionInfo(file).CompanyName ?? "").Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
}
