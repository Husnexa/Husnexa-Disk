using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Update;

/// <summary>A version on GitHub that is newer than this one, and the file of it that fits this PC.</summary>
public sealed record NewVersion(Version Version, string File, string Sha256, long Size)
{
    public string Text => Version.ToString(3);
    public string Page => $"{Updater.Home}/releases/tag/v{Text}";
    public string Address => $"{Updater.Home}/releases/download/v{Text}/{File}";
}

/// <summary>What is remembered between two starts.</summary>
public sealed record UpdateSettings(bool Automatic = true, DateTime LastLook = default, string LastRun = "");

/// <summary>
/// Asks GitHub for the latest version, fetches its file and checks it. Only files of this project's own releases
/// are taken, and only when their SHA-256 is the one GitHub lists for them.
/// </summary>
public sealed partial class Updater(string folder, Version now, HttpMessageHandler? network = null)
{
    public const string Home = "https://github.com/Husnexa/Husnexa-Disk";
    public const string Latest = "https://api.github.com/repos/Husnexa/Husnexa-Disk/releases/latest";
    private const long Largest = 300L << 20;
    private string SettingFile => Path.Combine(folder, "update.json");
    private string Downloads => Path.Combine(folder, "update");

    [GeneratedRegex(@"^v(\d{1,5}\.\d{1,5}\.\d{1,5})$")] private static partial Regex Tag();
    [GeneratedRegex("^sha256:([0-9a-f]{64})$")] private static partial Regex Digest();

    public UpdateSettings Settings
    {
        get
        {
            try { return JsonSerializer.Deserialize<UpdateSettings>(File.ReadAllText(SettingFile)) ?? new(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
        }
        set
        {
            try { Directory.CreateDirectory(folder); File.WriteAllText(SettingFile, JsonSerializer.Serialize(value)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* works, only not remembered */ }
        }
    }

    public bool IsDue(DateTime time) => Settings is { Automatic: true } s && (time - s.LastLook).Duration() > TimeSpan.FromHours(20);

    /// <summary>The setup leaves its uninstaller beside the app; without it, this is the portable exe.</summary>
    public static bool IsInstalled(string exe) => File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "unins000.exe"));

    /// <summary>Set up for all users of the PC? The setup notes that for the machine, wherever the folder is.</summary>
    public static bool IsForEverybody(string folder, RegistryKey machine)
    {
        if (folder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\", StringComparison.OrdinalIgnoreCase)) return true;
        using var key = machine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7D2C1E5B-3A64-4F0E-9B57-6C1D8F20A9E3}_is1");
        return key?.GetValue("InstallLocation") is string place && Path.TrimEndingDirectorySeparator(place).Equals(Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>null when nothing newer is there. Throws when GitHub cannot be reached.</summary>
    public async Task<NewVersion?> LookAsync(bool installed, CancellationToken stop = default)
    {
        using var web = Web(TimeSpan.FromSeconds(20));
        web.MaxResponseContentBufferSize = 4 << 20;
        string answer = await web.GetStringAsync(Latest, stop).ConfigureAwait(false);
        Settings = Settings with { LastLook = DateTime.UtcNow };
        return Read(answer, now, installed);
    }

    public static NewVersion? Read(string answer, Version now, bool installed)
    {
        try
        {
            using var json = JsonDocument.Parse(answer);
            var top = json.RootElement;
            if (top.GetProperty("draft").GetBoolean() || top.GetProperty("prerelease").GetBoolean()) return null;
            var tag = Tag().Match(top.GetProperty("tag_name").GetString() ?? "");
            if (!tag.Success || Version.Parse(tag.Groups[1].Value) is var version && version <= new Version(now.Major, now.Minor, Math.Max(0, now.Build))) return null;
            string file = $"HusnexaDisk-{(installed ? "Setup" : "Portable")}-{version.ToString(3)}.exe";
            foreach (var a in top.GetProperty("assets").EnumerateArray())
            {
                if (a.GetProperty("name").GetString() != file) continue;
                var digest = Digest().Match(a.GetProperty("digest").GetString() ?? "");
                long size = a.GetProperty("size").GetInt64();
                return digest.Success && size is > 0 and < Largest ? new(version, file, digest.Groups[1].Value, size) : null;
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { /* not the answer of a release */ }
        return null;
    }

    /// <summary>
    /// The checked file, still open: while it is open nobody can change or replace it, so what starts is what was checked.
    /// </summary>
    public async Task<FileStream> FetchAsync(NewVersion wanted, IProgress<double>? progress = null, CancellationToken stop = default)
    {
        Forget();
        Directory.CreateDirectory(Downloads);
        string path = Path.Combine(Downloads, wanted.File);
        try
        {
            using (var web = Web(TimeSpan.FromMinutes(30)))
            using (var answer = await web.GetAsync(wanted.Address, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false))
            {
                answer.EnsureSuccessStatusCode();
                using var from = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
                using var to = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                var part = new byte[1 << 16];
                long done = 0;
                for (int n; (n = await from.ReadAsync(part, stop).ConfigureAwait(false)) > 0;)
                {
                    if ((done += n) > wanted.Size) break;
                    await to.WriteAsync(part.AsMemory(0, n), stop).ConfigureAwait(false);
                    progress?.Report((double)done / wanted.Size);
                }
            }
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length == wanted.Size && Convert.ToHexString(await SHA256.HashDataAsync(file, stop).ConfigureAwait(false)).Equals(wanted.Sha256, StringComparison.OrdinalIgnoreCase)) return file;
            file.Dispose();
            throw new InvalidDataException(T("The downloaded file is not the one that was published, so it was removed."));
        }
        catch { Forget(); throw; }
    }

    /// <summary>Removes the file of an earlier update. The folder holds nothing else.</summary>
    public void Forget()
    {
        try
        {
            if (!Directory.Exists(Downloads)) return;
            foreach (string f in Directory.GetFiles(Downloads, "HusnexaDisk-*.exe")) File.Delete(f);
            Directory.Delete(Downloads);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* in use; next time */ }
    }

    // ---------- the portable exe replaces itself ----------

    private static string Old(string exe) => exe + ".old";

    /// <summary>Windows lets a running exe be renamed, not overwritten. When a step fails, the old exe is back in its place.</summary>
    public static void Replace(string exe, FileStream file)
    {
        string fresh = exe + ".new";
        try
        {
            file.Position = 0;
            using (var to = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None)) file.CopyTo(to);
            File.Move(exe, Old(exe), true);
            try { File.Move(fresh, exe); }
            catch { File.Move(Old(exe), exe); throw; }
        }
        catch { try { File.Delete(fresh); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } throw; }
    }

    /// <summary>The version before is still closing for a moment, so this tries a few times.</summary>
    public static async Task RemoveOldAsync(string exe)
    {
        for (int i = 0; i < 10 && File.Exists(Old(exe)); i++)
        {
            try { File.Delete(Old(exe)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(1000).ConfigureAwait(false); }
        }
    }

    private HttpClient Web(TimeSpan patience)
    {
        var web = network is null ? new HttpClient() : new HttpClient(network, false);
        web.Timeout = patience;
        web.DefaultRequestHeaders.UserAgent.ParseAdd("HusnexaDisk"); // GitHub answers only programs that give a name
        return web;
    }
}
