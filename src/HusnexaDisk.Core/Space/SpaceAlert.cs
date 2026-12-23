using Microsoft.Win32;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Space;

/// <summary>The one check at sign-in, off until the user asks for it. It ends at once when there is nothing to say.</summary>
public sealed class SpaceAlert(RegistryKey user)
{
    public const string Argument = "--check-space";
    private const string Name = "Husnexa Disk", Run = @"Software\Microsoft\Windows\CurrentVersion\Run",
        Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public SpaceAlert() : this(Registry.CurrentUser) { }

    /// <summary>Also false when it was switched off in Task Manager or on the Startup page.</summary>
    public bool IsOn
    {
        get
        {
            using var run = user.OpenSubKey(Run);
            using var approved = user.OpenSubKey(Approved);
            return run?.GetValue(Name) is string && !(approved?.GetValue(Name) is byte[] { Length: > 0 } b && (b[0] & 1) != 0);
        }
    }

    public void Set(bool on, string program)
    {
        using var run = user.CreateSubKey(Run);
        if (on) run.SetValue(Name, $"\"{program}\" {Argument}");
        else run.DeleteValue(Name, false);
        using var approved = user.OpenSubKey(Approved, true);
        approved?.DeleteValue(Name, false);
    }

    /// <summary>What to say about the fullest drive, or null.</summary>
    public static string? Message(IEnumerable<DriveSpace> drives, Func<DriveSpace, int?> daysLeft)
    {
        foreach (var d in drives.OrderBy(d => (double)d.Free / d.Total))
        {
            string name = d.Name.TrimEnd('\\'), free = Format.Bytes(d.Free);
            if (SpaceHistory.IsNearlyFull(d)) return T("Drive {0} is nearly full: {1} free.", name, free);
            if (daysLeft(d) is { } days and <= 14) return T("Drive {0} has {1} free. At the pace of the last weeks it is full in about {2} days.", name, free, days);
        }
        return null;
    }
}
