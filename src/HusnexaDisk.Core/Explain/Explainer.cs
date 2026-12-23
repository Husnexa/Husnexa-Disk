using HusnexaDisk.Core.Safety;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Core.Explain;

/// <summary>Where the user can do something about it.</summary>
public enum Help { None, CleanUp, Apps, LargeFiles, Undo, WindowsStorage }

/// <summary>What a well-known file or folder is, in plain words, and what to do about it. The texts are keys.</summary>
public sealed class About(string title, string what, string advice, Help help = Help.None)
{
    public string Title => T(title);
    public string What => T(what);
    public string Advice => T(advice);
    public Help Help => help;
    /// <summary>Counted together with this larger thing when the drive is summed up.</summary>
    internal About? PartOf { get; init; }
    /// <summary>Counts as itself wherever it lies, not as a part of the folder around it.</summary>
    internal bool Alone { get; init; }
    public override string ToString() => title;
}

/// <summary>Knows common files and folders of Windows and of programs. A fixed list: no network, no guessing.</summary>
public static class Explainer
{
    private static readonly string ByHand = Mark("Never delete it by hand."),
        Storage = Mark("Remove it in the Windows storage settings under Temporary files."),
        CleanTab = Mark("The Clean up tab removes what is old."),
        LargeTab = Mark("Look at the largest ones on the Large files tab. Remove them or move them to another drive.");

    internal static readonly About
        Windows = new(Mark("Windows itself"), Mark("Windows and the parts it needs for updates and repairs."), Mark("Leave it. Windows cleans up its own leftovers in the storage settings."), Help.WindowsStorage),
        Parts = new(Mark("Windows itself"), Mark("The store of parts for updates and repairs of Windows."), ByHand, Help.WindowsStorage) { PartOf = Windows },
        Setups = new(Mark("Windows itself"), Mark("Setup files that programs need for repairs, updates and uninstalling."), ByHand) { PartOf = Windows },
        Updates = new(Mark("Windows Update downloads"), Mark("Updates that Windows has downloaded."), Storage, Help.WindowsStorage),
        OldWindows = new(Mark("Earlier Windows"), Mark("Your Windows from before a big update. With it you can go back."), Storage, Help.WindowsStorage),
        Paging = new(Mark("Virtual memory"), Mark("Windows uses it when the memory is full."), Mark("Leave it. Windows sets its size.")),
        Hibernation = new(Mark("Hibernation file"), Mark("Keeps the content of the memory while the PC hibernates, also for fast startup."),
            Mark("If you never hibernate, the command powercfg /h off removes it, in a terminal as administrator.")),
        Bin = new(Mark("Recycle Bin"), Mark("What you deleted and can still put back."), Mark("Empty it on the Undo tab when you are sure."), Help.Undo),
        RestorePoints = new(Mark("Restore points"), Mark("With them Windows can go back to an earlier day."), Mark("Their size is set in Windows under System Protection.")),
        Programs = new(Mark("Installed programs"), Mark("Programs and some games."), Mark("Uninstall what you no longer use. Never delete these folders by hand."), Help.Apps),
        Shared = new(Mark("Shared data of installed programs"), Mark("Data that programs keep for all users of this PC."), Mark("Most of it goes when you uninstall the program."), Help.Apps),
        Games = new(Mark("Games"), Mark("Installed games."), Mark("Uninstall a game in its launcher, or move it to another drive there.")),
        Temp = new(Mark("Temporary files"), Mark("Files that programs and installers left behind."), CleanTab, Help.CleanUp),
        AppData = new(Mark("App data"), Mark("Settings, data and caches of your apps."), Mark("The Clean up tab removes caches. The rest belongs to the apps."), Help.CleanUp),
        StoreApps = new(Mark("App data"), Mark("Data of apps from the Microsoft Store."), Mark("It goes when you uninstall the app in the Windows settings.")) { PartOf = AppData },
        Downloads = new(Mark("Downloads"), Mark("Everything you downloaded."), Mark("Installers and archives you have already used are often no longer needed."), Help.LargeFiles),
        VirtualDisks = new(Mark("Disks of virtual machines"), Mark("The disk of a virtual machine, of WSL or of Docker."), Mark("Delete it only in the program it belongs to.")) { Alone = true },
        Models = new(Mark("AI models"), Mark("Models that AI programs have downloaded."), Mark("A deleted model has to be downloaded again when a program needs it.")) { Alone = true },
        Packages = new(Mark("Developer packages"), Mark("Packages that developer tools have downloaded."), Mark("They are downloaded again when a project needs them.")),
        History = new(Mark("Project history"), Mark("All earlier versions of a project (Git)."), Mark("Do not delete it, the earlier versions would be lost.")),
        Mail = new(Mark("Outlook mail"), Mark("Mails, calendar and contacts of Outlook."), Mark("Clean up inside Outlook. Do not delete the file.")),
        Dumps = new(Mark("Crash reports"), Mark("Memory dumps and error reports of programs that stopped working."), CleanTab, Help.CleanUp),
        DiscImage = new(Mark("Disc image"), Mark("The copy of a disc, often for installing a system."), Mark("After the installation it is usually no longer needed."));

    /// <summary>For files of no known place, by kind.</summary>
    internal static readonly About[] Kinds = [.. Enum.GetValues<FileKind>().Select(k => new About(k switch
    {
        FileKind.Video => Mark("Videos"),
        FileKind.Image => Mark("Pictures"),
        FileKind.Audio => Mark("Audio"),
        FileKind.Document => Mark("Documents"),
        FileKind.Archive => Mark("Archives and disk images"),
        FileKind.Program => Mark("Programs"),
        FileKind.Data => Mark("Data files of programs"),
        _ => Mark("Other files"),
    }, "", LargeTab, Help.LargeFiles))];

    // Place: below the drive, "~" is the folder of any user, "*" is anywhere.
    private static readonly Dictionary<string, List<(string Place, About About)>> Folders = Build(
        ("windows", Windows), (@"windows\winsxs", Parts), (@"windows\installer", Setups), (@"windows\softwaredistribution", Updates), (@"windows\temp", Windows), ("windows.old", OldWindows),
        ("$recycle.bin", Bin), ("system volume information", RestorePoints), ("program files", Programs), ("program files (x86)", Programs), ("programdata", Shared),
        (@"*\steamapps", Games), ("xboxgames", Games), ("games", Games), (@"*\epic games", Games),
        (@"~\appdata", AppData), (@"~\appdata\local\temp", Temp), (@"~\appdata\local\packages", StoreApps), (@"~\appdata\local\crashdumps", Dumps), (@"~\downloads", Downloads),
        (@"~\.ollama", Models), (@"~\.lmstudio", Models), (@"~\.cache\huggingface", Models), (@"~\.cache\torch", Models), (@"~\.nuget", Packages), (@"~\.gradle", Packages), (@"~\.m2", Packages), (@"~\.cargo", Packages),
        (@"*\node_modules", Packages), (@"*\.git", History));

    private static readonly Dictionary<string, About> RootFiles = new(StringComparer.OrdinalIgnoreCase) { ["pagefile.sys"] = Paging, ["swapfile.sys"] = Paging, ["hiberfil.sys"] = Hibernation };

    private static readonly Dictionary<string, About> Endings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["vhdx"] = VirtualDisks, ["vhd"] = VirtualDisks, ["vdi"] = VirtualDisks, ["vmdk"] = VirtualDisks, ["gguf"] = Models, ["safetensors"] = Models,
        ["pst"] = Mail, ["ost"] = Mail, ["dmp"] = Dumps, ["iso"] = DiscImage,
    };

    private static Dictionary<string, List<(string, About)>> Build(params (string Place, About About)[] all) =>
        all.GroupBy(a => a.Place[(a.Place.LastIndexOf('\\') + 1)..], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

    /// <summary>What this item is, or what the known folder around it is. Null when nothing is known.</summary>
    public static About? Explain(DiskNode node)
    {
        if (!node.IsFolder && OfFile(node) is { } file) return file;
        return OfPath(node.IsFolder ? node.FullPath : Path.GetDirectoryName(node.FullPath));
    }

    internal static About? OfPath(string? path)
    {
        for (; path is { Length: > 3 }; path = Path.GetDirectoryName(path))
            if (Folders.ContainsKey(Path.GetFileName(path)) && OfFolder(path) is { } about) return about;
        return null;
    }

    /// <summary>Asked for every folder of a drive, so the path is only put together when the name is on the list.</summary>
    internal static About? OfFolder(DiskNode folder) => Folders.ContainsKey(folder.Name) ? OfFolder(folder.FullPath) : null;

    private static About? OfFolder(string path)
    {
        if (path.Length <= 3) return null;
        string below = path[3..];
        string[] parts = below.Split('\\');
        string? inProfile = parts.Length > 2 && parts[0].Equals("Users", StringComparison.OrdinalIgnoreCase) ? string.Join('\\', parts[2..]) : null;
        foreach (var (place, about) in Folders[parts[^1]])
            if (place[0] switch
                {
                    '*' => true,
                    '~' => place[2..].Equals(inProfile, StringComparison.OrdinalIgnoreCase) || about == Downloads && path.Equals(KnownFolders.Downloads, StringComparison.OrdinalIgnoreCase),
                    _ => place.Equals(below, StringComparison.OrdinalIgnoreCase),
                }) return about;
        return null;
    }

    internal static About? OfFile(DiskNode file)
    {
        if (RootFiles.TryGetValue(file.Name, out var root) && file.Parent is { Name.Length: 3, Parent: null }) return root;
        int dot = file.Name.LastIndexOf('.');
        return dot >= 0 && Endings.TryGetValue(file.Name[(dot + 1)..], out var about) ? about : null;
    }
}
