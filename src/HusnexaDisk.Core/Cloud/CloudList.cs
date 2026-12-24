using System.Security.Principal;
using System.Text.Json;
using HusnexaDisk.Core.Scan;
using Microsoft.Win32;

namespace HusnexaDisk.Core.Cloud;

/// <summary>A cloud folder or drive on this PC. <paramref name="Total"/> and <paramref name="Free"/> only where the service reports them.</summary>
public sealed record CloudPlace(string Name, string Path, long OnPc, long OnlineOnly, int OnlineFiles, long? Total = null, long? Free = null);

/// <summary>
/// Finds the folders of cloud services and adds up what they take on this PC and what is only online.
/// No sign-in and no network: names and sizes of online files are on the disk, their content is not opened.
/// </summary>
public sealed class CloudList(RegistryKey user, RegistryKey machine, string userId, string profile, string local, string roaming)
{
    private const string Roots = @"Software\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager";

    public CloudList() : this(Registry.CurrentUser, Registry.LocalMachine, WindowsIdentity.GetCurrent().User?.Value ?? "",
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) { }

    public List<CloudPlace> Read(CancellationToken cancel)
    {
        var places = new List<CloudPlace>();
        foreach (var (name, path) in Folders())
        {
            try
            {
                var root = FolderWalker.Scan(path, new ScanProgress(), cancel);
                var online = root.Files().Where(f => f.Has(NodeFlags.CloudOnly)).ToList();
                places.Add(new(name, path, root.Allocated, online.Sum(f => f.Size), online.Count));
            }
            catch (IOException) { /* the service is not set up any more */ }
        }
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                // Google Drive shows the whole account as a drive; walking it would ask the cloud for every folder.
                if (!d.IsReady || !d.VolumeLabel.StartsWith("Google Drive", StringComparison.OrdinalIgnoreCase)) continue;
                string cache = Path.Combine(local, @"Google\DriveFS");
                long kept = Directory.Exists(cache) ? FolderWalker.Scan(cache, new ScanProgress(), cancel).Allocated : 0;
                places.Add(new("Google Drive", d.Name, kept, 0, 0, d.TotalSize, d.TotalFreeSpace));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* drive went away */ }
        }
        return places;
    }

    /// <summary>Everything a cloud service keeps in step with the cloud: its folders, and the drive of Google Drive.</summary>
    public List<string> Places()
    {
        var places = Folders().ConvertAll(f => f.Path);
        foreach (var d in DriveInfo.GetDrives())
        {
            try { if (d.DriveType is not DriveType.Network && d.IsReady && d.VolumeLabel.StartsWith("Google Drive", StringComparison.OrdinalIgnoreCase)) places.Add(d.Name); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* drive went away */ }
        }
        return places;
    }

    /// <summary>Is it in one of these places, or does it hold one of them?</summary>
    public static bool Touches(string path, IEnumerable<string> places)
    {
        string own = path.TrimEnd('\\') + "\\";
        return places.Any(p => p.TrimEnd('\\') + "\\" is var place
            && (own.StartsWith(place, StringComparison.OrdinalIgnoreCase) || place.StartsWith(own, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Every cloud folder once, also when Windows and the service itself both name it.</summary>
    internal List<(string Name, string Path)> Folders()
    {
        var found = new List<(string Name, string Path)>();
        void Add(string name, string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return;
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (Directory.Exists(path) && !found.Exists(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) found.Add((name, path));
        }

        using (var accounts = user.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts"))
            foreach (string id in accounts?.GetSubKeyNames() ?? [])
            {
                using var account = accounts!.OpenSubKey(id);
                Add("OneDrive", account?.GetValue("UserFolder") as string);
            }
        foreach (string folder in new[] { local, roaming }) foreach (string path in DropboxFolders(Path.Combine(folder, @"Dropbox\info.json"))) Add("Dropbox", path);
        Add("iCloud Drive", Path.Combine(profile, "iCloudDrive"));

        // Services that use the Windows way of online files; the key reads "Name!user!account".
        using (var roots = machine.OpenSubKey(Roots))
            foreach (string id in roots?.GetSubKeyNames() ?? [])
            {
                string name = id.Split('!')[0];
                if (name.Length == 0 || name == "CrossDevice") continue; // a phone, not a cloud
                using var paths = roots!.OpenSubKey(id + @"\UserSyncRoots");
                Add(name, paths?.GetValue(userId) as string);
            }
        return found;
    }

    private static List<string> DropboxFolders(string file)
    {
        var paths = new List<string>();
        try
        {
            if (!File.Exists(file)) return paths;
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var account in json.RootElement.EnumerateObject())
                if (account.Value.ValueKind == JsonValueKind.Object && account.Value.TryGetProperty("path", out var path) && path.GetString() is { } p) paths.Add(p);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { /* no Dropbox then */ }
        return paths;
    }
}
