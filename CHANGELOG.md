# Changes

## 1.14.0

- A new version is announced at the top of the window, on the start page and on every other page, with "Update now" beside it.
- The app looks for a new version at every start, and every 6 hours while it stays open, instead of once a day, so the notice comes back until the app is updated. It can still be switched off on the start page.

## 1.13.1

- Undo keeps every item that was moved, also when the PC loses power or the app is ended in the middle.
- Before files of a cloud folder are removed, the list says that this also removes them online and from your other devices.
- As administrator, a drive with a damaged file table is now always scanned folder by folder instead of stopping with an error, and sizes that cannot be true are left out. Too little memory is said in plain words.
- After uninstalling an app, folders it left in protected places say that only you can remove them, in Explorer.
- An app that was set up for all users outside Program Files updates for all users.

## 1.13.0

- The app updates itself: once a day it asks GitHub for the latest version and offers it at the bottom of the window. "Update now" fetches it, checks its SHA-256 and opens the new version. It can be switched off on the start page. Version 1.12.6 cannot do this yet and has to be replaced by hand once.
- Screen readers now read every line of a list with its name, size and state, name the colours under the map, and say what the space bar did.
- "Text size" in the accessibility settings of Windows is followed, up to 225 %.
- The contrast themes of Windows are followed.
- The privacy switches in Windows settings say what they do: "Hide offers in Explorer" instead of "No offers in Explorer".
- The picture inside the Map tab is called "Colour map".
- In the lists the whole height of a line can be clicked to tick it, and faint lines lead from the name to the size.
- Empty tabs have a button that leads to the drives.
- The Monitor says which disk speed is reading and which is writing, and the "still working" bar moves.
- Slightly larger small print and slightly stronger colours for links and buttons.

## 1.12.6

- The summary after a scan says that browser caches are part of what can probably go.
- Tried on a second PC with Windows 10.

## 1.12.5

- "A website does not open" works again on new versions of Windows 11, which allow it only to an administrator: Windows then asks for permission. Before, only "The Windows tool reported a problem" appeared.

## 1.12.4

- "Show file extensions" and "Show hidden files" now show at once in folders that are already open. Before, nothing seemed to happen.

## 1.12.3

The administrator scan was tried on a real drive for the first time and compared with the normal scan, file by file:

- Many Windows and program files were marked as "only in the cloud" by the administrator scan, and so left out of the search for duplicates. Fixed.
- A window that opens while another one writes the undo list no longer takes the list for a damaged one.
- Saving the undo list waits a moment when another program, such as a virus scanner, holds it.
- Clearer wording in Urdu, Spanish, Portuguese, French and German.

## 1.12.2

- The two boxes on the start page (nearly full drives, right-click menu) now also work when a screen reader ticks them. Before, only a click or the space bar counted.

## 1.12.1

Found in a full check before the first release:

- Two open windows of the app no longer write over each other's undo list.
- Moving to another drive first checks that every original can be removed. If a program holds one of them open, nothing is moved.
- When only a part of something could be deleted, the window says so instead of "Nothing was deleted".
- The portable exe protects itself and no longer everything in the folder it lies in.
- Clean up no longer stops with an error when a part of a cache cannot be read.
- The folders of other accounts on the PC are protected like your own.
- An undo list that cannot be saved is reported.
- Clean up searches again when its list is older than ten minutes.
- After a cancelled scan the summary shows the right drive again.
- The window also fits very small screens.

## 1.12.0

- The logo and the name stand in the title bar, beside the buttons of Windows, and leave no empty strip
- On a small or upright screen the window opens no wider than the screen

## 1.11.0

- Clean up starts to look by itself when it is opened and says in plain words what it found
- One large logo and name in the header instead of a small one in the title bar as well
- Version and developer at the bottom of the window

## 1.10.0

- Arrows for back and forward, through the tabs and the folders of the map. Alt+Left, Alt+Right and the side buttons of a mouse work too
- The size bar in the folder list stands under the size and no longer looks like a chosen line
- Clean up has a link straight to the empty folders

## 1.9.0

- A scan now opens with plain answers: how much can probably go, and what fills the drive. The map is one click away
- Less memory with very many files

## 1.8.1

- The Undo tab opens at once, also with a full Recycle Bin

## 1.8.0

- After a scan, one line says how much more there is than at the last scan of another day, and what grew most
- The start page says when a drive lost more than 1 GB of free space in about a week
- Clean up lists empty folders in your own places; nothing is ticked, and each one is looked into again right before it goes
- Drag a folder into the window to scan it
- Optional entry "Scan with Husnexa Disk" in the right-click menu of folders and drives
- Name, size and share of a tile stand beside the mouse on the map

## 1.7

- Ten useful Windows settings, noted before the first change so that everything can be put back
- Four buttons for the repair tools that come with Windows
- Monitor: clock speed, graphics memory, temperatures, battery, reads and writes per program
- Caches of more apps and downloaded AI models
- No more standing still with very many files; the last check of duplicates and deleting a large folder can be cancelled
- All seven translations reviewed

## 1.6

- Move files and folders to another drive, copied and compared before the original goes
- Similar pictures
- Warning before a drive is full
- Large files: search by name
- Small setup that gets .NET from Microsoft when it is missing, portable exe for the rest

## 1.5

- "What fills it?" with the five largest reasons
- Explanations for well-known files and folders
- Caches of chat apps, editors and developer tools

## 1.4

- Privacy clean-up: browser history, cookies, recently opened files
- Cloud storage page
- Spanish, Portuguese, French, German and Chinese

## 1.3

- Deleting for good as a second choice next to the Recycle Bin

## 1.2

- Monitor and right-click menu pages
- Urdu and Arabic

## 1.1

- Uninstalling apps with a look at what they left behind
- Programs that start with Windows

## 1.0

- Map, large files, duplicates, changes since an earlier scan, clean up and undo
