using Microsoft.Win32;

namespace HusnexaDisk.Core.Menu;

/// <summary>The app's own entry in the right-click menu of folders and drives, off until the user asks for it.</summary>
public sealed class ScanEntry(RegistryKey user)
{
    public const string Argument = "--scan";
    private static readonly string[] Places = [@"Software\Classes\Directory\shell\HusnexaDisk", @"Software\Classes\Drive\shell\HusnexaDisk"];

    public ScanEntry() : this(Registry.CurrentUser) { }

    // Explorer hands over C:\ with its backslash, which would swallow the closing quote; the dot keeps them apart.
    private static string Command(string program) => $"\"{program}\" {Argument} \"%1\\.\"";

    /// <summary>The folder from the command line without that dot.</summary>
    public static string Folder(string argument) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(argument));

    /// <summary>False when the entry starts another copy of the app, or was hidden on the page for the right-click menu.</summary>
    public bool IsOn(string program) => Array.TrueForAll(Places, p =>
    {
        using var key = user.OpenSubKey(p);
        using var run = key?.OpenSubKey("command");
        return key?.GetValue("LegacyDisable") is null && run?.GetValue(null) as string == Command(program);
    });

    public void Set(bool on, string program, string text)
    {
        foreach (string place in Places)
        {
            user.DeleteSubKeyTree(place, false); // only ever holds this entry
            if (!on) continue;
            using var key = user.CreateSubKey(place);
            key.SetValue(null, text);
            key.SetValue("Icon", $"\"{program}\"");
            using var run = key.CreateSubKey("command");
            run.SetValue(null, Command(program));
        }
    }
}
