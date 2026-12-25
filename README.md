<div align="center">

<img src="src/HusnexaDisk/Assets/logo.png" alt="Husnexa Disk logo" width="112">

# Husnexa Disk

**See what fills your Windows drive, and clean it safely.**

![Windows 10 and 11, x64](https://img.shields.io/badge/Windows-10%20%7C%2011%20(x64)-3B82F6)
![.NET 8 WPF](https://img.shields.io/badge/.NET-8%20WPF-8B5CF6)
[![Latest version](https://img.shields.io/github/v/release/Husnexa/Husnexa-Disk?label=version&color=F59E0B)](https://github.com/Husnexa/Husnexa-Disk/releases/latest)
[![Build](https://github.com/Husnexa/Husnexa-Disk/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/Husnexa/Husnexa-Disk/actions/workflows/build.yml)
[![MIT license](https://img.shields.io/badge/license-MIT-34D399)](LICENSE)

<img src="docs/images/demo.gif" alt="Husnexa Disk demo: pick a drive, see the map, find duplicates, clean up and undo" width="900">

**[Download for Windows](https://github.com/Husnexa/Husnexa-Disk/releases/latest)** · [What it does](#what-it-does) · [Pictures](#pictures) · [How your files stay safe](#how-your-files-stay-safe) · [Privacy](#privacy) · [What is new](CHANGELOG.md)

</div>

## Download

Both files are on the [releases page](https://github.com/Husnexa/Husnexa-Disk/releases/latest). Free, for Windows 10 and 11 (64-bit).

| File | Size | For whom |
|---|---|---|
| `HusnexaDisk-Setup` | about 3 MB | Almost everyone. If the PC has no .NET Desktop Runtime (8 or later), the setup gets it from Microsoft once, about 60 MB, and Windows asks for permission. |
| `HusnexaDisk-Portable` | about 60 MB | PCs without internet, or for a USB stick. Nothing to install, .NET is inside. |

The app is not code-signed, so SmartScreen may warn at the first start. Every release has a `SHA256SUMS.txt` to check a download against:

```powershell
Get-FileHash .\HusnexaDisk-Setup-1.14.0.exe
```

## What it does

- **Colour map:** every file is a tile, as large as the space it takes, coloured by kind. Double-click to go into a folder, click a kind in the legend to see only that kind in colour. Name, size and share stand beside the mouse. The folder tree next to it shows the same content.
- **Why did it fill up?** Right after a scan, one line says how much more there is than at your last scan of another day, and which folder or file grew most. The start page says when a drive lost more than 1 GB of free space in about a week.
- **What can go?** After a scan of the Windows drive, the first line says how much old temporary files, crash reports and browser caches take, with a button to the list. Nothing goes before you confirm it.
- **What fills it?** The five largest reasons in plain words, such as videos, games or Windows itself, each with the place to start and what can safely be done.
- **What is this?** Choose a known file or folder on the map, such as `hiberfil.sys` or `WinSxS`, and the app says what it is and whether it can go. The explanations are built in: no internet, no AI account.
- **Large files:** the 1,000 largest files, filtered by size, kind and name. A name is looked for among all files of the scan.
- **Duplicates:** files that are equal in every byte (SHA-256), wherever they are and whatever they are called. One copy always stays.
- **Similar pictures:** smaller copies, pictures saved again or sent through chat apps, and several shots of the same moment, side by side with the best one first. It is a guess, so nothing is ticked for you.
- **Move to another drive:** large files, folders from the map and similar pictures can go to another drive instead of the Recycle Bin, and come back from the Undo tab.
- **Warning before a drive is full:** the start page says when a drive will be full at its present pace. If you switch it on, Windows also tells you when you sign in; nothing keeps running in between.
- **Changes:** what grew, what is new and what is gone since an earlier scan of the same drive or folder.
- **Clean up:** old temporary files, crash reports, caches of browsers, chat apps, developer tools, video editing and games, downloaded AI models, old downloads and empty folders. Each list can be opened and every item unticked.
- **Clean up, Privacy:** browser history, cookies and the list of recently opened files, each chosen on its own and never ticked for you. Leave the cookies unticked and you stay signed in everywhere. Passwords and bookmarks are never offered. The history of Firefox is left out because Firefox keeps it in one file with the bookmarks.
- **This PC, Apps:** installed programs with size and date. "Uninstall" starts the app's own uninstaller; when the app is gone, the folders it left behind are listed, unticked.
- **This PC, Startup:** switch off programs that start with Windows. The same switches as in Task Manager.
- **This PC, Right-click menu:** hide entries that programs added to the right-click menu, and show them again.
- **This PC, Cloud storage:** what the folders of OneDrive, Dropbox, iCloud, Google Drive and similar services take on this PC, and how much is only online. No sign-in, no download, and nothing is removed there.
- **This PC, Windows settings:** ten useful switches that are hard to find, such as file extensions, "End task" in the taskbar, blocking the advertising ID and hiding app suggestions. The app notes what was set before; "Put everything back" restores exactly that.
- **This PC, Repair:** four buttons for the repair tools that come with Windows (`ipconfig /flushdns`, `ie4uinit -show`, `sfc /scannow`, `chkdsk /scan`). Windows asks before the last two, and on newer versions of Windows 11 also before the first.
- **This PC, Monitor:** processor, memory, graphics, disk and network over the last minute, with clock speed, graphics memory, network link and battery, the temperature of the graphics card and the disks where they report one, and the programs that use the most. It measures only while the page is open. The temperature of the processor is not shown, because that would need a driver.
- **Start a scan from Explorer:** drag a folder into the window, or switch on "Scan with Husnexa Disk" for the right-click menu of folders and drives (on Windows 11 under "Show more options"). It is off until you want it, and uninstalling takes it away again. Windows does not allow dragging into the app while it runs as administrator.
- **Back and forward:** two arrows go through the tabs and folders you had open, as in Explorer (Alt+Left and Alt+Right).
- **Updates:** when a new version is out, the app says so at the top of the window, on the start page and on every other one, at every start until it is updated. "Update now" fetches it from this project's releases, checks its SHA-256 and opens the new version, both installed and portable.
- **Undo:** everything the app moved, with a button to put it back, also after a restart. Each item is noted as it goes, so the list is right even when the PC loses power in the middle.

## Pictures

The pictures show made-up files and apps.

| Large files | Duplicates |
|---|---|
| <img src="docs/images/large-light.png" alt="Large files in the light theme"> | <img src="docs/images/duplicates-dark.png" alt="Duplicate files, all but the oldest ticked"> |
| **Apps** | **Monitor** |
| <img src="docs/images/apps.png" alt="Installed apps with size, date and an uninstall button"> | <img src="docs/images/monitor.png" alt="Line charts for processor, memory, graphics, disk and network"> |
| **Windows settings** | **Startup** |
| <img src="docs/images/settings.png" alt="Switches of Windows with a button to put everything back"> | <img src="docs/images/startup.png" alt="Programs that start with Windows"> |
| **Clean up** | **Undo** |
| <img src="docs/images/clean-dark.png" alt="Clean up page with explained groups"> | <img src="docs/images/undo-dark.png" alt="Undo page with the Recycle Bin size"> |

<img src="docs/images/why-dark.png" alt="The largest reasons why the drive is full, with advice">

<img src="docs/images/review-dark.png" alt="The list before anything goes, with a warning about a file in a cloud folder">

<img src="docs/images/similar-dark.png" alt="Similar pictures in groups, all but the best ticked">

<img src="docs/images/changes-dark.png" alt="Changes since an earlier scan, largest first">

The interface speaks English, Urdu, Arabic, Spanish, Portuguese (Brazil), French, German and Chinese (Simplified), chosen at the top of the window. Urdu and Arabic run from right to left. The translations were made and reviewed with AI and have not been checked by native speakers yet; corrections are welcome.

<img src="docs/images/map-ur.png" alt="The map page in Urdu, from right to left">

## How your files stay safe

1. **The Recycle Bin is the normal way.** If you choose it and Windows would delete an item for good instead (bin switched off, not enough room in it, no bin on that drive), the item stays where it is and you are told why. "Delete for good…" is a separate button: it asks a second time, and nothing can bring those files back.
2. **You see the full list first.** Nothing happens before you confirm it.
3. **Windows and installed programs are off limits:** `Windows`, `Program Files`, `ProgramData`, system files, Microsoft Store app data, and folders such as Documents or Desktop themselves. The check runs again right before each removal and follows junctions to where they really lead.
4. **Duplicates are compared once more** right before they are removed, and the copy that stays is checked too.
5. **Empty folders are looked into once more** right before they go. If something was saved there in the meantime, the folder stays.
6. **Moving to another drive copies first.** The copy is read back and compared, and only then the original is removed. If anything goes wrong or changes in between, the original stays. App data is not moved, because the app would not find it any more.
7. **Files in a cloud folder** (OneDrive, Dropbox, iCloud, Google Drive and similar) are also removed online and from your other devices when you remove them here. The list says so before you confirm.
8. **A scan only reads.**
9. **Startup programs and menu entries are switched off, never removed**, with the switches Windows has for this.
10. **Windows settings are noted before they are changed.** Only settings of your own account are offered, none that concern security or updates.

**Uninstalling is the exception:** the app's own uninstaller removes its files, and Undo cannot bring them back. You are asked before it starts. Leftover folders in your own app data go to the Recycle Bin like everything else. Those in `Program Files` and `ProgramData` are only shown, because the app never touches these places. Leftovers in the registry stay as well.

Deleting for good frees the space at once. Otherwise it comes free when you empty the Recycle Bin. The app never does that by itself; its button opens the normal Windows question.

## Two ways to scan

| | Normal start | As administrator |
|---|---|---|
| How | Lists folders, many at a time | Reads the NTFS file table (MFT) in one go |
| Works on | Every drive and folder | Whole NTFS drives |
| Sees | What your account may open | Everything |

The app starts without administrator rights and offers the restart. If the file table cannot be read, it goes back to the normal way and says so.

The administrator scan opens the drive for reading only. On one PC (Windows 11, system drive, NVMe SSD, 1.48 million files) it took 4.5 to 5.2 seconds, against 10.7 to 12.8 seconds for the normal scan right after it; on a slower Windows 10 PC with 0.8 million files 7.1 against 11.9 seconds, and 36.8 seconds for the very first normal scan. On the first PC both were compared file by file: apart from files that changed in between, files only an administrator sees and the choice of which name of a hard-linked file carries its size, they agree to within 0.1 GB.

The normal start read a system drive with 1.44 million files in 7 to 9 seconds (four runs on one PC with an NVMe SSD, files read shortly before; the first scan after a restart takes longer).

Sizes are the space really taken on the disk: compressed and sparse files count with their real size, hard-linked files count once, and OneDrive files that are only online count as zero and are never downloaded.

## Build

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download), and [Inno Setup 6](https://jrsoftware.org/isdl.php) for the installer.

```powershell
dotnet test                       # engine tests
.\scripts\build.ps1               # publish\HusnexaDisk.exe, runs without .NET installed
.\scripts\build.ps1 -Installer    # also dist\HusnexaDisk-Setup-1.14.0.exe and the portable exe
```

With the .NET 10 SDK installed, the portable exe is built with .NET 10 inside; releases are made that way.

| Folder | Content |
|---|---|
| `src/HusnexaDisk.Core` | Scanning, safety rules, Recycle Bin, moving to another drive, duplicates, similar pictures, explanations, comparing scans, map layout, apps, startup, menu, cloud folders, Windows settings and repair, monitor. No window code, no packages. |
| `src/HusnexaDisk.Core/Languages` | The texts of the seven other languages, one file each. A test fails when one is missing. |
| `src/HusnexaDisk` | The WPF app |
| `CHANGELOG.md` | What is new in each version |
| `tests/HusnexaDisk.Tests` | Tests, including a small NTFS volume built byte by byte for the file table reader. They only touch files and registry keys they make themselves. |

## Privacy

No account and no telemetry. The only thing the app asks the internet for is its own latest version: at every start, and every 6 hours while it is open, it reads the version number of the latest release from GitHub, which like any website sees the address of your connection. Nothing about you or your files is sent, and nothing is downloaded before you click "Update now". Switch it off on the start page with "Look for new versions automatically". The name at the bottom of the window opens the developer's GitHub page in your browser, only when you click it. The undo list, the Windows settings from before you changed them, the free space of each drive once a day (60 days), the last 20 scans of each place (names and sizes of files and folders from 1 MB, for the Changes tab) and the chosen theme and language are kept in `%LOCALAPPDATA%\Husnexa Disk` on your PC. "Forget earlier scans" on the Changes tab removes the scans of the place on the screen.

## Support

Questions, problems, ideas or a better translation: email **[support@husnexa.pk](mailto:support@husnexa.pk)** or [open an issue](https://github.com/Husnexa/Husnexa-Disk/issues/new/choose).

Website: **[husnexa.pk/apps/disk](https://husnexa.pk/apps/disk/)**

## License

[MIT](LICENSE) © M. Husnan (Husnexa)
