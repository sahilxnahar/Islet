# Files

Three tools on one page: rename many files at once, find the ones you have twice, and
see which program has one open.

Each works when a button is pressed and is finished when it says so. No timer, no
watcher, no index, no network, no administrator. Nothing on the page deletes a file for
good, replaces one, or ends a program.

---

## Rename many files

Drop files or a folder, or pick them. Up to 10,000 at a time. Folders keep their own
names; the files in them are listed. Every old name is shown beside its new one before
anything happens.

The rules always run in this order: a new name, find and replace, capitals, the date,
the number, the extension.

| rule | notes |
|---|---|
| **Find and replace** | plain, or a .NET regular expression with `$1` in the replacement. One that never finishes is stopped after a quarter of a second |
| **Capitals** | lower, upper, each word, first letter |
| **Date** | date changed, date created, or the photo's own. A photo without a date of its own is refused, not guessed, unless you choose the one that falls back to the date changed |
| **Number** | before or after, any start and step. 2 comes before 10 |
| **Extension** | keep, lower, upper, or another. This changes the name, not what is in the file |

The photo's own date is read from JPEG, PNG, WebP, HEIC and TIFF by a small reader here,
and used as the camera wrote it, with no time zone applied.

### What is refused

The button stays off until every name is good. Refused, each with its reason beside it:

- characters Windows does not allow, names like `CON` and `LPT1.txt`, a full stop or a
  space at the end, nothing at all, and names that are too long
- two files that would get the same name
- a name that something not in the list already has

### Undo, and what happens when it goes wrong

| what | how |
|---|---|
| **Never replaces** | each step is one `MoveFileEx` with no flags. If the name is taken it fails |
| **All or none** | if one step fails, those before it are taken back |
| **Two files changing places** | one steps aside under `*.islet-renaming` and then takes its name |
| **Only the capitals change** | one step. Windows allows it |
| **Islet killed, or the power gone, half way** | the plan is on disk before the first step and each step is noted after it. The page offers **Put the old names back**, and no other rename can start first |
| **The last note was lost** | the file's own number on the disk says which file it is |
| **The old name has been taken since** | that file keeps its new name, the page says so, and it can be tried again |

The record is `rename-undo.jsonl` in `Log.Directory`. It holds the last rename only. If it
cannot be written, nothing is renamed.

---

## Find duplicates

Same size, then the same first and last 16 KB, then the same from end to end (SHA-256).
Only the last makes a set. It runs on a thread of its own, shows how far it is, and Cancel
stops it in the middle of a file.

**Never opened:** links and junctions, files that are only in the cloud, Windows' own
hidden system files, and anything in Windows, Program Files, ProgramData, AppData, `.git`,
`.hg`, `.svn`, `node_modules` and the like. Identical files there are not a mistake. What
was passed over is counted on the page, so "no duplicates" is never said about files
nobody looked at.

**Two names for one file** (hard links) are one file. Removing a name frees nothing, so a
file with a second name cannot be ticked.

Nothing is ticked to begin with, and the last unticked copy of a set will not take a tick.

### Between the button and the Recycle Bin

`DuplicateRemoval` does not trust the page. A file goes only if:

1. this scan found it, in a folder that was picked, and not in a place listed above
2. it is the same file, with the same size, dates and place as when it was compared. If
   the disk says anything about it has moved, all of it is read again
3. another copy in the set has just passed the same check, and is held open so that nothing
   can change or remove it until this is over
4. the drive is a fixed one with a Recycle Bin that is on and has room. A full bin throws
   out its oldest things to make room, so that is refused as well

Then the shell is asked through `IFileOperation`, which says before each file whether it is
about to recycle it or delete it. Told "delete", the answer is no. Afterwards the disk is
looked at again, and the page reports what is there and not what the shell said.

`FOF_NO_CONNECTED_ELEMENTS` is set: without it, the shell may take a `page_files` folder
along with `page.htm`.

---

## What is using a file

Asks Windows' Restart Manager, the part installers use. For a folder it asks about up to
20,000 files inside it.

| the page says | when |
|---|---|
| a program's name | Windows named it |
| **something has it open and Windows will not say what** | nobody was named, and yet the file cannot be opened alone. An administrator's program or a driver can do this |
| **Windows did not answer** | with the error number, and that this does not mean nobody has it |
| no program has it open | both ways of asking agree |

Restart Manager knows about files, not folders. A program that only has a *folder* open,
such as a terminal sitting in it, is noticed but cannot be named.

**Ask it to close** sends what the X on its window sends, after saying what that means. The
program may ask about unsaved work, or say no. There is no button for File Explorer,
services, parts of Windows, Islet itself, or a program with no window, and the page says
why. One that is waiting for an answer in a box of its own is not asked. Nothing here
can end a process.

---

## Checks

```powershell
pwsh -File src\Islet.Modules.Files\run-checks.ps1
```

241 checks in about half a minute, on real files made for the run in folders of their own
under TEMP. They cover the cases above that could lose something: swaps and three-way
swaps, failure at each step, the process stopping at each step with the last note lost, a
name taken in the meantime, 18,000 or so damaged photos, a file changed after the scan with
its date set back, hard links, junctions, and every copy ticked.

`-Live` adds 11 that leave the folder. Two small text files go to the real Recycle Bin and
stay there, and a temporary folder is registered with Windows as a cloud folder for a
moment, to see that a file which is only in the cloud is not downloaded.

The harness opens the page off the side of the screen, works it through UI Automation as a
screen reader would, checks that every control has a name of its own, and saves pictures:

```powershell
dotnet build src\Islet.Modules.Files\harness -c Release
Islet.Modules.Files.Harness.exe --page <folder for the pictures> [--light]
```

### Not tested

- the page inside Islet itself, dragging files onto it, the pickers, and NVDA or Narrator
- a real drive with no bin, a bin set to delete at once, and a full one. The rules for them
  are checked; no such drive was at hand
- symbolic links to files, which an ordinary account may not make. Junctions were used
- disks other than NTFS, network drives, and a real OneDrive folder
- a program running as administrator
- HEIC from a real phone. The test file was made by hand
- pulling the plug. The process was stopped at each step instead

---

## Registering it

`src/Islet.App/Islet.App.csproj`:

```xml
<ProjectReference Include="..\Islet.Modules.Files\Islet.Modules.Files.csproj" />
```

`src/Islet.App/App.xaml.cs`:

```csharp
using Islet.Modules.Files;
```

```csharp
// Rename many files, find duplicates, and see what has a file open. On by default: it
// does nothing at all until a button on its page is pressed.
_host.Register(new FilesModule());
```

`Islet.slnx`:

```xml
<Project Path="src/Islet.Modules.Files/Islet.Modules.Files.csproj" />
```

`src/Islet.Core/DataFiles.cs`, in `NotInBackup`. The backup checks fail without it:

```csharp
Leave("rename-undo.jsonl", "Undoes the last rename on this computer."),
```

The module's id is `files`. It has a page (`IWorkspaceModule`), commands
(`IOffersCommands`) and no settings.

| command | id |
|---|---|
| Rename many files | `files.rename` |
| Find duplicate files | `files.duplicates` |
| What is using this file | `files.in-use` |

They open the page at that tool. None of them changes a file.
