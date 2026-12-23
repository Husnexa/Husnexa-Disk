using System.Text.Json;
using Microsoft.Win32;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Windows;

/// <param name="On">The number that means "switched on" here.</param>
/// <param name="Usual">What a fresh Windows uses, also when the value is missing.</param>
public sealed record SettingValue(string Path, string Name, int On, int Usual)
{
    internal string Id => Path + "|" + Name;
}

/// <param name="FromBuild">The Windows build that knows this setting first.</param>
public sealed record WindowsSetting(string Title, string Explanation, SettingValue Value, int FromBuild = 0);

/// <param name="Usable">False when something else than a number is stored there; then it is left alone.</param>
public sealed record SettingState(WindowsSetting Setting, bool IsOn, bool Usable);

/// <summary>
/// A few switches of Windows that are hard to find. All belong to this user only, need no administrator rights and touch
/// neither security nor updates. The value from before the first change is noted first, so everything can be put back.
/// </summary>
public sealed class WindowsSettings(RegistryKey user, string notes, int build)
{
    private const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", Content = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    /// <param name="Before">Null when the value did not exist.</param>
    internal sealed record Note(int? Before, int? Written);

    public WindowsSettings() : this(Registry.CurrentUser,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Husnexa Disk", "windows-settings.json"), Environment.OSVersion.Version.Build) { }

    public static IReadOnlyList<WindowsSetting> All { get; } =
    [
        new(Mark("Show file extensions"), Mark("Names end in .jpg or .exe, so a disguised program is easier to spot."), new(Explorer, "HideFileExt", 0, 1)),
        new(Mark("Show hidden files"), Mark("Folders such as AppData become visible in Explorer."), new(Explorer, "Hidden", 1, 2)),
        new(Mark("Open Explorer at This PC"), Mark("Explorer starts with the drives instead of recent files."), new(Explorer, "LaunchTo", 1, 2)),
        new(Mark("End task in the taskbar"), Mark("Right-click a program that hangs to close it at once. What is not saved in it is lost."), new(Explorer + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, 0), 22631),
        new(Mark("Hide app suggestions in Start"), Mark("The recommended part of Start shows only your own files and apps."), new(Explorer, "Start_IrisRecommendations", 0, 1), 22621),
        new(Mark("Hide offers in Explorer"), Mark("Explorer stops showing notices such as offers for OneDrive."), new(Explorer, "ShowSyncProviderNotifications", 0, 1)),
        new(Mark("Block apps installed unasked"), Mark("Windows stops adding suggested apps from the Store by itself."), new(Content, "SilentInstalledAppsEnabled", 0, 1)),
        new(Mark("Stop tips about Windows"), Mark("Notifications with tips and suggestions stop. All others stay."), new(Content, "SubscribedContent-338389Enabled", 0, 1)),
        new(Mark("Block the advertising ID"), Mark("Apps can no longer use it to recognise you and choose advertising."), new(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)),
        new(Mark("Stop offers from diagnostic data"), Mark("Windows stops using this data to choose tips and advertising for you."), new(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)),
    ];

    public List<SettingState> Read() =>
        [.. All.Where(s => build >= s.FromBuild).Select(s => { var (number, usable) = Look(s.Value); return new SettingState(s, usable && (number ?? s.Value.Usual) == s.Value.On, usable); })];

    /// <summary>How many settings differ from what was there before this app.</summary>
    public int Changed => Notes().Count;

    public void Set(WindowsSetting setting, bool on)
    {
        var v = setting.Value;
        var (now, usable) = Look(v);
        if (!usable) throw new IOException(T("Windows keeps something unexpected here, so it was left alone."));
        if ((now ?? v.Usual) == v.On == on) return;
        var notes = Notes();
        // A change made elsewhere since then is the user's own and becomes the new starting point.
        int? before = notes.TryGetValue(v.Id, out var note) && note.Written == now ? note.Before : now;
        int? target = on ? v.On : (before ?? v.Usual) != v.On ? before : v.Usual;
        // Noted before the change: if this fails, nothing has been changed yet.
        notes[v.Id] = new(before, target);
        Save(notes);
        Write(v, target);
        if (target != before) return;
        notes.Remove(v.Id);
        Save(notes);
    }

    /// <summary>Puts back what was there before. A value that was changed elsewhere since then stays as it is.</summary>
    public void PutBack()
    {
        var notes = Notes();
        foreach (var s in All)
        {
            if (!notes.Remove(s.Value.Id, out var note)) continue;
            if (Look(s.Value) is (var now, true) && now == note.Written) Write(s.Value, note.Before);
            Save(notes);
        }
    }

    private (int? Number, bool Usable) Look(SettingValue v)
    {
        using var key = user.OpenSubKey(v.Path);
        return key?.GetValue(v.Name) switch { null => (null, true), int i => (i, true), _ => (null, false) };
    }

    private void Write(SettingValue v, int? number)
    {
        using var key = user.CreateSubKey(v.Path);
        if (number is { } n) key.SetValue(v.Name, n, RegistryValueKind.DWord);
        else key.DeleteValue(v.Name, false); // it did not exist before this app
    }

    private Dictionary<string, Note> Notes()
    {
        try { return File.Exists(notes) ? JsonSerializer.Deserialize<Dictionary<string, Note>>(File.ReadAllText(notes)) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    private void Save(Dictionary<string, Note> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(notes)!);
        File.WriteAllText(notes + ".new", JsonSerializer.Serialize(all));
        File.Move(notes + ".new", notes, true);
    }
}
