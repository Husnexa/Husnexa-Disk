using System.Text.RegularExpressions;

namespace HusnexaDisk.Core.Apps;

/// <summary>Splits the command lines found in the registry, which are often written without quotes.</summary>
public static partial class CommandLine
{
    public static (string File, string Arguments) Split(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command).Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end < 0 ? (command[1..], "") : (command[1..end], command[(end + 1)..].Trim());
        }
        // C:\Program Files\App\remove.exe /x: the first ending that is a real file wins.
        var ends = Ending().Matches(command);
        foreach (Match m in ends)
            if (File.Exists(command[..(m.Index + 4)])) return Cut(m.Index + 4);
        if (ends.Count > 0) return Cut(ends[0].Index + 4);
        int space = command.IndexOf(' ');
        return space < 0 ? (command, "") : Cut(space);

        (string, string) Cut(int at) => (command[..at], command[at..].Trim());
    }

    /// <summary>The full path of the program, or null when it is not where the command says.</summary>
    public static string? FindFile(string file)
    {
        try
        {
            if (Path.IsPathFullyQualified(file)) return File.Exists(file) ? file : null;
            if (file.Contains('\\')) return null;
            if (!Path.HasExtension(file)) file += ".exe";
            foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                if (Path.IsPathFullyQualified(folder) && File.Exists(Path.Combine(folder, file))) return Path.Combine(folder, file);
        }
        catch (ArgumentException) { }
        return null;
    }

    [GeneratedRegex(@"\.(exe|com|bat|cmd|msi)(?=\s|$|,)", RegexOptions.IgnoreCase)]
    private static partial Regex Ending();
}
