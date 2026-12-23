using System.Diagnostics;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Windows;

/// <summary>One of Windows' own repair tools, started with fixed words.</summary>
/// <param name="NeedsAdministrator">Windows asks for permission, and the tool shows its progress in a window of its own.</param>
/// <param name="AskWhenRefused">Older versions of Windows allow it to everybody, newer ones only to an administrator.</param>
public sealed record Repair(string Title, string Explanation, string Tool, string Arguments, bool NeedsAdministrator, bool AskWhenRefused = false)
{
    private static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
    private static readonly string Drive = Path.GetPathRoot(System32)!.TrimEnd('\\');

    public static IReadOnlyList<Repair> All { get; } =
    [
        new(Mark("A website does not open"), Mark("Clears the list of website addresses that Windows remembers. It fills itself again."), "ipconfig.exe", "/flushdns", false, true),
        new(Mark("Icons look wrong"), Mark("Lets Windows load the icons again."), "ie4uinit.exe", "-show", false),
        new(Mark("Windows behaves oddly"), Mark("Windows compares its own files with the originals and repairs damaged ones. Takes 5 to 30 minutes."), "sfc.exe", "/scannow", true),
        new(Mark("The Windows drive reports errors"), Mark("Looks for errors in the file system while you go on working. What it cannot repair at once it only reports."), "chkdsk.exe", Drive + " /scan", true),
    ];

    /// <summary>The full path, so that no other program with the same name can be started.</summary>
    public string File => Path.Combine(System32, Tool);

    internal ProcessStartInfo Command => NeedsAdministrator
        // The window stays open after the tool has ended, because the result stands in it.
        ? new(Path.Combine(System32, "cmd.exe"), $"/k \"\"{File}\" {Arguments}\"") { UseShellExecute = true, Verb = "runas" }
        : new(File, Arguments) { UseShellExecute = false, CreateNoWindow = true };

    internal ProcessStartInfo Asking => new(File, Arguments) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };

    /// <summary>True when the tool worked, or, for tools with their own window, when it was started.</summary>
    public async Task<bool> Run()
    {
        if (!NeedsAdministrator) return await Works(Command) || AskWhenRefused && await Works(Asking);
        using var p = Process.Start(Command);
        return p is not null;
    }

    private static async Task<bool> Works(ProcessStartInfo command)
    {
        using var p = Process.Start(command);
        if (p is null) return false;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await p.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { return false; }
        return p.ExitCode == 0;
    }
}
