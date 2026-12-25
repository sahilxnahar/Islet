# Upkeep

Disk cleanup that does not lie, a face for `winget upgrade`, and an uninstaller
that runs the publisher's uninstaller and then finds what it left behind.

Project: `src\Islet.Modules.Upkeep\` — builds clean in Release, 0 warnings. Nothing
outside that folder was touched.

## Wiring (three lines)

**1. `Islet.slnx`** — add inside the `/src/` folder:

```xml
    <Project Path="src/Islet.Modules.Upkeep/Islet.Modules.Upkeep.csproj" />
```

**2. `src\Islet.App\Islet.App.csproj`** — add to the `ProjectReference` group:

```xml
    <ProjectReference Include="..\Islet.Modules.Upkeep\Islet.Modules.Upkeep.csproj" />
```

**3. `src\Islet.App\App.xaml.cs`** — alongside the other registrations:

```csharp
        _host.Register(new UpkeepModule());
```

Needs `using Islet.Modules.Upkeep;`. The constructor takes no arguments and nothing
from `Islet.Core.Settings`. The module adds no properties to `Settings` and has no
options page worth the name; the one thing it does remember is the chat-downloads
retention rules, in a file of its own beside the settings
(`%APPDATA%\Islet\messaging-downloads.json`), and why that one exception exists is
explained under [Chat downloads](#chat-downloads) below.

Module id `upkeep`, `EnabledByDefault => false`, `IsAvailable => true`. It
implements `IWorkspaceModule` (glyph `\uE74D`, a broom) and `IConfigurableModule`,
so both the sidebar entry and the settings page are picked up automatically.

Do **not** add `harness\Islet.Modules.Upkeep.Harness.csproj` to the solution — it is
a manual driver, and the module csproj already excludes `harness\**` and `tests\**`
from its own compile items.

### One csproj detail worth knowing

`Islet.Modules.Upkeep.csproj` carries `<Compile Remove="obj\**" />` and
`<Compile Remove="bin\**" />` for the same reason TrayTidy does: without them the
WPF XAML compiler's generated `_wpftmp` project globs the generated `AssemblyInfo`
under `obj\` and the build dies with a pile of CS0579 duplicate-attribute errors as
soon as a second project in the folder has made `obj\` warm.

## Why there is no RAM cleaner

Because it does not work, and it is the single most common feature in this kind of
tool.

"Freeing memory" means calling `EmptyWorkingSet` on every process. That does not
free anything: it trims pages out of each process's working set and leaves them on
the standby list or in the page file. The number in Task Manager falls, which is
what the feature is actually for — and then every one of those pages faults back in
the moment the program is used again, from disk. The machine is measurably slower
afterwards and the graph looks better. Windows already manages this and manages it
better than a timer does.

So the module does not ship one, and the page says why where somebody looking for
the feature will read it.

Also absent, for the same reason: registry cleaning, "system junk", prefetch
clearing, and any form of deleting by age.

## The allowlist

Every path this module will ever delete comes from a hard-coded list of roots in
`CleanupCatalog.cs`. A path is touched only if it **is** one of those roots or sits
beneath one. Everything else is refused, and refusing is the default — `IsAllowed`
returns false for anything it cannot positively place inside a root, including
every path it fails to understand. No branch in `Allowlist.cs` turns an error into
a yes.

Three things make "beneath a root" harder than `StartsWith`, and all three are
checked by `tests\Checks.cs`:

- **`..` walks out.** Canonicalising first handles it, but a path carrying a `..`
  segment at all is refused outright before that, because nothing this module builds
  ever contains one.
- **A junction or symlink inside a root points anywhere.** `%TEMP%\x` can be a
  junction to `Documents`. Every component of a path is resolved to its final target
  before the comparison, and so is every root.
- **`…\Temp` is a `StartsWith` prefix of `…\Temp2`.** The containment test requires
  a directory separator at the join.

On top of that, a root must survive `IsSafeRoot`: at least three segments deep, not
a drive root, not Documents / Desktop / Downloads / Pictures / Music / OneDrive /
`Projects` / `source` / `repos` / System32 / Program Files at any depth, and not the
profile, `%LOCALAPPDATA%`, `%APPDATA%`, `%ProgramData%` or `C:\Windows` themselves.
That last group is refused as a root but allowed *beneath* — `C:\Windows` is not a
root, `C:\Windows\Temp` is.

The check runs **twice**: once on the root at scan time, and again on every single
entry immediately before it is removed. The second is the one that matters, because
the entries under a root have not been checked at all until then and any of them can
be a junction out of the tree.

## The uninstaller

A third page. Windows removes the program and leaves the caches, the registry
keys, the scheduled tasks, the startup entries and the service helpers behind;
this finds them and offers to remove them too.

### What it lists

Four sources, merged (`InstalledApps.cs`): `HKLM` and `HKCU` `…\Uninstall` in both
registry views, Appx/MSIX packages through `PackageManager.FindPackagesForUser`,
and `winget list`. 138 applications on this machine, with name, publisher,
version, install date, size where a source says one, and which sources each entry
came from. Deduplication is by normalised name **and** publisher — two programs
called "Chat" by two vendors stay two rows, because merging them would attach one
vendor's uninstaller to the other's leftovers.

Entries that are not applications are dropped where Windows marks them as such:
`SystemComponent`, a `ParentKeyName`, or a `ReleaseType` of update or hotfix. No
name is guessed at.

### It runs the publisher's uninstaller, always

`UninstallRunner.cs`. Islet never deletes a program's files itself. An uninstaller
knows which files in its folder are its, which are shared with three other
programs, and what has to be unregistered before anything goes; nothing outside it
knows any of that, and a tool that deletes the folder itself is not being thorough,
it is guessing with somebody's machine.

Three routes, in order: a Store package through the package manager, the
`UninstallString` from the registry run exactly as it was written, then winget.
Nothing is reported as finished until the process has exited — several uninstallers
sit behind a consent prompt of their own for as long as the person takes.

Afterwards the installed list is **read again**. The exit code is the uninstaller's
opinion; whether the entry is still there is the machine's, and an uninstaller that
exits zero and leaves its registration behind is common. Leftovers are not looked
for while the program is still registered.

### Leftovers, and why most of what it finds is refused

A leftover is a guess. There is no record of what a program created after it was
installed, so finding leftovers means matching names — and `%APPDATA%\Notes` may be
the leavings of a note-taking app or the only copy of somebody's notes. The rules
exist to make the guess fail closed:

- **Nothing is ticked.** Not on the first run, not ever. There is no code path in
  `UninstallView.cs` that ticks a box.
- **Evidence is ranked and shown on every row.** `Recorded path` — it is inside, or
  points inside, the folder the installer wrote down. `Publisher and name` — both
  segments match. `Name only — a guess`, which is what the row says.
- **Names are compared whole, never as prefixes**, after normalising (`AppName.cs`):
  "Visual Studio" is not "Visual Studio Code" in either direction.
- **Names shorter than four characters, and names that are ordinary words, are not
  matched at all.** An app called Notes, Code, Music or Mail gets no name matching;
  only a recorded path counts. The row says why.
- **Anything another installed application answers to is refused**, with the other
  application named.
- **A publisher folder holding more than one application is never offered** — only
  this application's own folder inside it. It is offered whole only when there is
  nothing else in it.
- **Shared folders are refused by name** whatever matches: `Microsoft`, `Packages`,
  `Temp`, `Programs`, `VirtualStore` and the rest of `NeverALeftover`.
- **Links are refused.** A junction named after the app points somewhere somebody
  chose.
- Every row shows the **full path, selectable**, and a **measured** size — a walk of
  the folder, not an estimate.

### Everything is recoverable

- Files and folders go to the **Recycle Bin**, through `SHFileOperation` with
  `FOF_ALLOWUNDO`. They are not deleted. A wrong match costs a trip to the bin.
- A **registry key is exported to a `.reg` file first**, with `reg.exe`, and if the
  export fails the key is not removed. The registry has no Recycle Bin.
- A **scheduled task's XML is written out first**, on the same terms.
- A **service is never removed**: every one needs administrator rights.

The exports go beside the log, in
`%APPDATA%\Islet\uninstall-backups\<when>-<app>\`, and the page prints the path.

### The allowlist had to be widened, and what paid for it

`IsSafeRoot` refuses `%APPDATA%`, `%LOCALAPPDATA%` and `%ProgramData%` outright, as
containers too broad to be a cleanup root. That is right for the cleanup page and
too narrow for an uninstaller, because the leftover is *exactly* a folder sitting
directly in one of those three.

So `Allowlist.OfLeftoverContainers()` admits those three — and only those three,
taken from Windows' own known folders, never from a path an installer wrote. What
pays for it:

- A container is **never a deletion target**. `IsAllowed` refuses it outright and
  refuses anything that is not strictly below it.
- Every candidate clears `IsSafeLeftoverCandidate` **on its own account**: the same
  three-segment depth floor and the same `NeverTouched` set a cleanup root faced,
  run against the candidate rather than the container above it.
- The `..` refusal, the link resolution and the separator-at-the-join containment
  test are the same code as before, unchanged.
- The gate runs **again immediately before the delete** (`LeftoverRemover.RefuseNow`),
  because a folder can have become a junction in the minutes somebody spent reading
  the list.

There is one deliberate hole: a shortcut in this user's Startup folder, which
`NeverTouched` otherwise covers. `Allowlist.IsAllowedStartupShortcut` allows exactly
one shape — a plain `.lnk` or `.url` file, a direct child of *this user's* Startup
folder, not itself a link — and the hunt will only offer one whose target points
into the removed program's folder, or whose target no longer exists. A shortcut that
still starts something that is there is left alone whatever its name says.

The registry has its own gate of the same shape (`RegistryGate`): `HKCU` only,
under `Software`, at least one key below it, never `Classes`, `Policies` or
`Microsoft` — with one written-out exception for the application's own entry in the
uninstall list, which is a ghost that makes Windows go on offering to remove
something that is gone.

### Elevation

Islet never asks for administrator rights, and this page does not change that. A
machine-wide application, a Windows-signed package, a task made by an administrator
and every service are shown with the reason and the exact command, for the person
to run themselves. A per-user uninstaller that turns out to need elevation anyway
(`ERROR_ELEVATION_REQUIRED`, 740) is reported as such rather than retried.

## What is on the list

Measured on this machine (Windows 11 Home 26300) on 19–20 December 2026:

| Category | Measured | How it goes | Notes |
|---|---|---|---|
| Temporary files (your account) | **4.8 GB**, 21 432 files | deleted | |
| Temporary files (shared) | **unmeasurable** | deleted | `C:\Windows\Temp` — writable by this account but *not listable*, so the size is genuinely unknown. The page says so rather than printing a zero. |
| Crash reports | **53 MB**, 6 files | Recycle Bin | `%ProgramData%\…\WER` needs administrator and is left out; the page says so. |
| Web cache (Windows) | **15 KB** | deleted | |
| Thumbnail and icon caches | **19 MB**, 32 files | deleted | The only target with a file-name list rather than "everything inside": `thumbcache_*.db`, `iconcache_*.db`, `ExplorerStartupLog*.etl`. The Explorer folder holds things that are not caches. |
| Graphics shader caches | **2.2 MB**, 65 files | deleted | |
| Microsoft Edge cache | **35 MB**, 656 files | deleted | |
| Google Chrome cache | **172 MB**, 2 056 files | deleted | Two profiles found, `Default` and `Profile 1`. |
| Brave cache | not installed | deleted | |
| Finished Windows Update downloads | **out of reach** | deleted | 92 MB is there, and `C:\Windows\SoftwareDistribution\Download` needs administrator. Shown as unavailable with the reason. |
| npm cache | **532 MB**, 1 808 files | deleted | offered apart — re-downloads |
| pip cache | not on this machine | deleted | offered apart — re-downloads |
| NuGet download cache | **114 MB**, 21 files | deleted | offered apart — re-downloads |
| NuGet packages folder | **425 MB**, 850 files | deleted | offered apart — re-downloads, and the next build of every project here has to fetch it again |
| Recycle Bin | **426 MB**, 10 items | emptied, final | its own two shell calls, not a folder walk |

**Total reachable: 6.5 GB.**

Browser profiles are found rather than hard-coded, because the browser names them.
A folder counts as a profile only if it is called `Default` or `Profile` followed by
digits, and only the eight fixed cache folder names below it are taken — and the
result still has to pass the allowlist like anything else.

### Recycle Bin versus deleted

Recycling is the default wherever it is honest. It is not honest everywhere: moving
five gigabytes of temporary files into the Recycle Bin frees nothing, because the
bytes are still on the same disk, and a page that then reports five gigabytes freed
is lying. So the catalogue says per category which it is, and the results panel
keeps the two figures apart — "the disk has X back" and "a further Y went to the
Recycle Bin, which is still on the disk until you empty it".

Where a category does recycle, `FOF_WANTNUKEWARNING` is set. Without it, a file too
large for the bin is deleted outright and silently while `FOF_NOCONFIRMATION` keeps
the shell quiet about it — so somebody who ticked a box expecting "I can get this
back" would get the opposite with no warning.

### The numbers are measurements

Both of them. The figure before is a walk; the figure after is a second walk of the
same folders. Nothing is estimated and nothing is totalled up from what we asked to
delete. A file that was locked is still there, is still counted, and brings the
reported figure down on its own.

A file in use is skipped quietly — not retried, not force-unlocked. It is somebody's
open document or a running program's log.

Sizes handle a folder that cannot be read. `EnumerateFiles(…, AllDirectories)`
throws at the first refusal and ends the enumeration, which on a real machine
happens inside `C:\Windows\Temp` and the shared crash-report folder — both on the
list. The walk here is explicit, every folder is its own `try`, what could not be
read is counted, and the page says "at least this much" when the count is not zero.
Reparse points are not followed, so a junction into a home directory cannot have
those files counted as reclaimable and then offered for deletion.

## Chat downloads

WhatsApp, Telegram and Signal each write received files into folders of their own
and never take anything out again. People find tens of gigabytes of somebody else's
forwarded video and have no idea where it came from. This page finds those folders,
measures them, and offers retention rules — "remove received video older than
ninety days" — that are off until switched on and only ever run when a button is
pressed.

It is the one part of this module that removes a file by its age, which everywhere
else in here is called out as the thing cleaners get wrong. The difference is not
that the rule is cleverer; it is that the folders it may be pointed at are a fixed
list of half a dozen places that one named application created and fills, and that
nothing is removed that was not named on screen first.

### Files

| File | What it is |
| --- | --- |
| `MessagingFolders.cs` | The fixed catalogue, and `IsAdmissible`, the admission rule |
| `MessagingRetention.cs` | `RetentionRule`, the matching, and the per-file refusals |
| `MessagingScan.cs` | The walk, the age bands, the per-kind totals |
| `MessagingSweep.cs` | The only code here that removes anything |
| `MessagingRules.cs` | The settings file, and what it refuses to load |
| `MessagingView.cs` | The page |

### The admission rule is not `Allowlist.IsSafeRoot`, and that is deliberate

`Allowlist.IsSafeRoot` refuses Documents, Downloads, Pictures and the Desktop
outright, at any depth, in either direction. That is right for the cleanup page,
whose relationship with a root is to empty it. It is fatal here, because
`Downloads\Telegram Desktop` and `Documents\WhatsApp` are the whole point. There is
no version of this feature that respects that rule, so the rule is replaced rather
than quietly widened, and `MessagingFolders.IsAdmissible` is narrow in a different
direction:

- The path must be inside this user's own profile.
- It may never **be** a folder people keep things in, nor an ancestor of one.
  `Documents\WhatsApp` passes; `Documents` does not, and neither does
  `%USERPROFILE%`.
- Four segments at the least, so a `Path.Combine` on an environment variable that
  came back empty cannot land somewhere shallow.
- Inside `Packages`, at least two levels below the package's own folder, so no rule
  can be aimed at a packaged app's whole `LocalState` or `LocalCache`.

And the list it admits from is fixed. Nothing is discovered by searching, inferred
from a registry key, or read out of a file an application wrote.

### Some folders are shown and may never be swept

The catalogue marks a folder `Sweepable = false` when it is the application's own
store rather than a pile of saved copies. Signal keeps the **only** copy of every
received attachment in `%APPDATA%\Signal\attachments.noindex`, under a random name;
a message whose file goes missing stays blank for ever, because Signal cannot fetch
it again. WhatsApp's Store build keeps its media inside a WebView2 profile. Both are
measured and shown — they are usually the largest thing on the page, and somebody
hunting a missing hundred gigabytes deserves to find them — and neither can be given
a rule.

That refusal has three locks, because if it ever opened it would delete somebody's
messages: the page builds no rule controls for such a folder, `Retention.Plan`
returns an empty plan for one whatever the settings file says, and
`MessagingSweeper.Sweep` refuses it outright before touching anything.

### The boundary

"Older than N days" means **strictly** older. A file exactly thirty days old is kept
at a retention of thirty days; one a second older goes. The age bands on the page
use the same comparison, so a file can never appear in a band that the rule with the
same number would not take. Both sides of that boundary have a check, because `>`
becoming `>=` is the single most likely edit anybody will ever make to that line.

A file dated in the future has a negative age and so is never matched. That is not a
curiosity — a camera with a flat clock, a machine whose time was wrong when the file
landed — and a rule that treated a negative age as a large one would take the newest
thing in the folder first.

### What a rule matches and still will not remove

Matching and removing are separate on purpose, so the page can say how many files
were left alone and why rather than them simply not appearing:

| Refusal | Why |
| --- | --- |
| It is a link | Nothing here follows one or deletes one |
| It resolves outside the folder | A junction can make somebody else's file look local |
| Read-only | Somebody set that bit; the Recycle Bin would take it anyway, which is why the refusal has to be ours |
| Hidden or system | Not a thing a chat app saves |
| It does not look like the app saved it | WhatsApp names what it writes `IMG-…-WA…`; a file without the marker was put there by a person |

The last one only exists where the application gives it to us. Telegram saves under
the sender's own filename, so `budget.xlsx` that arrived in a chat and one that was
dragged in are the same string. Rather than invent a test that would be wrong half
the time, the page says in so many words that it cannot tell them apart.

### Removal is the Recycle Bin or nothing

`MessagingSweeper` goes through `Recycler.SendToRecycleBin` and has no other route.
There is no fallback to `File.Delete` — not when the bin refuses the file, not when
the file is too large for it, not when the shell returns an error nobody recognises.
A file that cannot be recycled stays where it is and is reported as skipped.

Two more properties of that method are worth stating:

- **Everything is re-checked at the moment of removal.** The plan was built against
  a scan that may be minutes old; in between a file can have been replaced by a
  link, had its read-only bit set, or been opened. Each file is stat'ed again and
  put back through the same refusals.
- **The report is what the disk says, not what the shell said.** After the shell has
  been through, every file is checked for existence, and only the ones genuinely
  gone are counted as removed. A file the shell reported success for and left behind
  is reported as still there.

Files go in batches of a hundred, and a batch the shell refuses is retried one file
at a time, so a single locked file does not block the other ninety-nine.

### There is still no schedule

A rule being on means "this is what I would like removed when I press the button",
not "do this while I am not looking". Nothing on this page runs at startup, on a
timer, or when the module starts. That is why the rules are allowed to persist at
all: a remembered rule that cannot run by itself is a preference, not a cron job.

The rules file refuses on load what a hand edit could otherwise do: a rule for a key
nothing recognises is dropped rather than matched loosely, a rule for a folder the
catalogue marks unsweepable is dropped, a retention below seven days is raised to
seven, and a rule left with no kinds comes back off.

### What was actually seen on this machine

Of the six folders on the list, exactly one existed here, and it is one of the ones
that may never be swept:

| Folder | Here? |
| --- | --- |
| `Downloads\Telegram Desktop` | no — Telegram not installed |
| `Documents\WhatsApp` | no |
| `Downloads\WhatsApp` | no |
| `…\Packages\5319275A.WhatsAppDesktop_…\LocalCache\EBWebView` | **yes — 2,446 files, 1.2 GB** |
| `…\Packages\TelegramMessengerLLP.TelegramDesktop_…\…` | no |
| `%APPDATA%\Signal\attachments.noindex` | no — Signal not installed |

So one path is marked `Observed` and the rest `Documented`, and the page prints that
distinction on every row rather than implying all six were checked. The Store build
of WhatsApp was also found to save explicitly-saved files straight into
`%USERPROFILE%\Downloads` with no subfolder of its own — read from
`savefile.default_directory` in its WebView2 profile — which is why Downloads itself
is not and cannot be on the list: there is no way to tell a photo somebody sent from
a tax return downloaded five minutes earlier.

## App updates

`winget upgrade` already knows what is out of date. This page gives it a list you
can tick.

### Is there a machine-readable path? Partly, and it was checked

On winget **1.30.320**, measured rather than assumed:

- `winget upgrade` and `winget list` have **no** `--output`, `--json` or `--format`.
  Only `--output-locale`, which is about language.
- `winget export` writes JSON of what is installed, with **no available versions**.
- `winget dscv3 package --get` **does** answer in JSON — fed
  `{"id":…,"source":…}` on stdin it returns
  `{"_exist":true,"id":…,"source":…,"useLatest":false,"version":"1.25.3131.0"}`.
  But it cannot enumerate and it does not know the available version, so it cannot
  replace the table.
- `winget dscv3 package --export` blocks on stdin and was not pursued.
- The `Microsoft.WinGet.Client` PowerShell module returns objects and is not
  installed here. Shelling out to PowerShell to avoid parsing a table is a worse
  trade than parsing the table.

So the table is parsed — and then **every row's id is confirmed against the JSON
resource**, which is the one thing a parsing mistake would get wrong. A row that
does not confirm is shown saying so rather than hidden or quietly acted on. All
three rows on this machine confirmed, with the DSC version matching the parsed
installed version exactly.

### Parsing the table

Its column widths move with the content, its header is translated on a non-English
Windows, and the format has changed between versions. So the parse leans on
structure, not on words:

- The table is found by its **rule** — a line of nothing but hyphens — not by the
  word "Name". The header is the line above it.
- Columns come from where the header's words start, so the widths may be anything.
- Fields are matched by English header name when the header is English, and **by
  position** otherwise; winget emits the columns in the same order in every locale.
- When a value overflows its column, the slice produces an id with a space in it,
  which no winget id has. That row falls back to reading **from the right**: source,
  available, version and id are all single words, so whatever is left at the front
  is the name.
- A row that survives neither is **counted, not guessed at**, and the page says how
  many it could not read.
- A second table after the first is the "requires explicit targeting" list, found
  structurally by there being a second rule, so it works in any language.
- An id winget cut short to fit ends in `…`. It cannot be passed to `--id`, so the
  row is shown and is **not tickable**, with the reason.

One bug this caught, by running it against the real thing: winget's own summary
line, `3 upgrades available.`, slices into a name of `3 upgrades availab` and an id
of `le.` — which has no space in it and was otherwise indistinguishable from a
package. The parser now also requires a version-shaped value in the Available
column, which prose does not have.

### The permission prompt

Several installers ask for administrator rights of their own. Islet does not have
them and does not ask for them. While one of those prompts is up, winget is simply
waiting — so nothing is reported as finished until the winget **process has
exited**, and a timer watches for `consent.exe` so the page can say *"Windows is
asking you for permission to install X. It is on the secure desktop, in front of
everything."* rather than appearing to hang.

Cancelling stops us watching. It does not kill winget: killing an installer
part-way through is how a package ends up in pieces.

## Get apps

Search, tick, install. And the same for a list saved on another PC.

- winget does the looking and the downloading, from its own source only, and only
  when a button is pressed. Islet opens no connection.
- Installing accepts the publisher's licence, because winget otherwise waits for a
  key nobody can press. The page says so under the button.
- Nothing is ticked, not even in a list the user opened.

**Knowing what is here already is harder than it looks.** `winget list` and
`winget export` both missed VLC on the machine this was written on, because it had
come from VideoLAN's own site, and the page offered to install it again. winget only
matches such an app to its package when it is **asked for by name or id**. So a search
also asks which installed apps match the same words, and each package is asked for by
id once more before it is installed.

**The saved list** is winget's own export format, so `winget import` reads it too. The
apps the export gives up on are each asked for by name, and only an exact name counts.
Here that was 84 names, one app found (VLC), 65 in the list, 14 seconds.
When a list is opened, the packages the export does not know are asked for by id, a few
at once, or that same list would offer VLC again on the PC it was saved on.

**A list is a file from somewhere else.** `AppList` takes only ids that look like ids,
only from winget's own source whatever the file says, and never one that starts with a
hyphen, which winget would read as an option.

**The search table** is read more strictly than the others. winget pads by how wide a
name looks, so a name in Japanese pushes the columns after it out of line, and the id
would be cut in the middle and still look like one. A row whose columns do not start
under their headings is left out and counted.

Not tried: an install from this page, start to finish. The search, the list and the
page have been run against the real winget; nothing was installed to test it.

## The page

Five pages behind a segmented switch, each built on first use rather than at startup.
`IsRetainsWork` is true while a scan or an upgrade is running, so the app window does
not drop a half-finished walk of several large trees.

- **Scan first, always.** Until a scan has run there is one button and it says
  "Look at what is there".
- **Nothing is ticked.** Not on the first run and not on the hundredth. The
  selection is not remembered between visits, because a remembered tick is a tick
  nobody made today. This is also why the module has no settings file.
- **The button says what it will take** — "Delete 1.2 GB from 3 places" — and the
  list above it names each one and says which go to the Recycle Bin, which are
  deleted, and which is emptied for good.
- Afterwards, every tick is cleared and every size is replaced with `—`, because
  the numbers are stale and a stale number on a cleanup page is the problem.

There is no schedule, no "clean at startup", and nothing that runs by itself. A
cleaner with a schedule is a cleaner that deletes something while you are not
looking at the list.

## What I ran, and what I chose not to touch

Measured on Windows 11 Home **26300**, 19–20 December 2026, with
`harness\Program.cs` (`--scan`, `--winget`, `--clean <key>`, `--recycle-probe`,
`--shot`) and `tests\Checks.cs`.

**Really deleted, on this machine:**

| Category | Before | After | Removed | Entries |
|---|---|---|---|---|
| Graphics shader caches | 2.2 MB, 65 files | nothing | 2.2 MB | 42 removed, 0 skipped |
| Web cache (Windows) | 15 KB, 2 files | nothing | 15 KB | 4 removed, 1 skipped |
| Thumbnail and icon caches | 19 MB, 32 files | nothing | 19 MB | 32 removed, 0 skipped |

**Recycling, proved against the real Recycle Bin:** one small file named
`islet-upkeep-recycle-probe.txt` was written under `%TEMP%` and sent to the bin.
It left the disk, and `SHQueryRecycleBin` went from 10 items to 11. That file is
still in the Recycle Bin — it is there on purpose, as the evidence, and nothing was
emptied. `SHFileOperation` is hand-marshalled native code; a wrong struct layout
would not fail loudly, it would do something else, so it was watched working.

**Deliberately not touched:**

- **`%TEMP%` (4.8 GB).** Around twenty other sessions were building on this machine
  at the time and MSBuild lives in `%TEMP%`. The delete path is the same code,
  exercised instead against a real folder tree under `%TEMP%` that the checks make
  and remove themselves.
- **The Recycle Bin (426 MB, 10 items).** It was examined rather than emptied, and
  it should be: it holds a **446 MB `.nuget` folder deleted from `C:\Users\sahil` at
  15:07 on 19 December**, along with `.gradle` (1.65 GB), `.android` (274 MB),
  `.m2` (199 MB), `Downloads` and `.claude.json` — the wreckage of the incident
  described in the group's `DESKTOP-SAFETY-WARNING.md`. Thirty-one `$I` metadata
  records are present where the shell lists only ten items, so most are orphans
  whose contents are already gone; the live `C:\Users\sahil\.nuget` was recreated at
  15:08, one minute after the deletion. Worth a human look before anyone empties it.
- **npm cache (532 MB), NuGet packages (425 MB), NuGet download cache (114 MB).**
  Correct to offer, and clearing them would have made every other session on this
  machine re-download about a gigabyte mid-build.
- **Crash reports (53 MB).** The recycle path was proved with one small file of my
  own instead, rather than putting 53 MB into a Recycle Bin that already holds
  things somebody may want.
- **Any winget upgrade.** The three available — AutoHotkey 2.0.34 → 2.0.35,
  Microsoft Edge 159.0.4402.55 → 159.0.4402.70, Windows Terminal 1.25.3131.0 →
  1.25.3521.0 — were listed, parsed and confirmed, but not installed. Updating
  Edge or Terminal under the user while other sessions are driving the desktop is
  not a test, and the machine is their daily driver.

## The uninstaller, driven for real

On 20 December 2026, against **jq 1.8.2** (`jqlang.jq`), installed with
`winget install --id jqlang.jq --scope user` for this and removed again:

- The inventory found it once, merged from the HKCU uninstall key and winget, with
  publisher `jqlang`, version 1.8.2, the install date, the install folder, the
  winget id and the registry key — and the publisher's own uninstall command,
  `winget uninstall --product-code jqlang.jq_…`.
- `--uninstall jq` ran that command, waited for it, got exit 0, read the installed
  list again and confirmed the entry had gone.
- The hunt then ran. It correctly refused to match anything by name: `jq`
  normalises to two characters and the row says so. Nothing in `%APPDATA%`,
  `%LOCALAPPDATA%` or `%ProgramData%` was offered on the strength of that name.
- jq's own uninstall is clean — its package folder under
  `%LOCALAPPDATA%\Microsoft\WinGet\Packages` and its uninstall key were both gone,
  so there was genuinely nothing left to find. To exercise the rest of the path I
  made a stand-in leftover by hand before the second run,
  `%APPDATA%\jqlang\jq\config.json`, of the shape jq would have written if it kept
  settings. The hunt found **both** `%APPDATA%\jqlang\jq` (publisher and name, 59
  bytes, 1 file, measured) and `%APPDATA%\jqlang` (the publisher folder, offered
  only because nothing else was in it) and refused nothing else.

jq was installed by me for this and removed again; nothing else on the machine was
uninstalled.

Then the stand-in went out the way a real leftover would: through `LeftoverRemover`,
which sent `%APPDATA%\jqlang` to the Recycle Bin. The folder is no longer in
`%APPDATA%`, and the Recycle Bin lists it with `C:\Users\sahil\AppData\Roaming`
recorded as where it came from, so Restore puts it back where it was. That is the
whole point of `FOF_ALLOWUNDO` and it is the one thing worth checking by hand.

### The checks that need the real machine

`.\run-checks.ps1` runs 229 checks against logic alone and skips three groups that
cannot be faked. `.\run-checks.ps1 -Live` runs all 245. Those extra sixteen touch
the machine, which is why they are behind a flag, and each one puts back what it
took:

- **The Recycle Bin.** A probe file is written, sent through `Recycler`, and the
  check confirms it is gone from where it was and that the bin's item count grew.
  The probe is left in the bin on purpose — the proof is that it is recoverable, so
  deleting it would undo the proof. It is one line of text named
  `islet-upkeep-leftover-probe.txt`.
- **The registry export.** A throwaway key is created under `HKCU`, with a value and
  a subkey, exported with `reg.exe export`, and the check reads the `.reg` file back
  and finds the key name, the value and the subkey in it before the key is removed
  and confirmed gone. Then a shared branch and a key in another hive are offered to
  the same remover and refused.
- **The Startup carve-out.** A real `.lnk` is written into this user's Startup
  folder and accepted; a `.txt`, a folder and a `.lnk` one level down are written
  and refused. All four are removed again.

All 245 pass on this machine. One thing the live run taught: the junction checks
left their sandbox behind in `%TEMP%` every time, because a recursive delete walks
into a reparse point and fails partway. The junction is now removed on its own
first, and the sandboxes clean up.

## Known limits

- `C:\Windows\Temp` is writable by an ordinary account and **not listable** by one,
  so its size cannot be measured without administrator rights. The category is
  offered — deleting from it works — but the figure shows `—` and says why. A clean
  there will report what it managed, measured.
- Finished Windows Update downloads (92 MB here) need administrator. Shown as
  unavailable with the reason rather than quietly dropped.
- The shared crash-report folder under `%ProgramData%` is mostly unreadable, so the
  crash-reports figure is the per-user part only, and the row says one folder was
  left out.
- Browser caches are only cleared for profiles named `Default` or `Profile <n>`. A
  browser using some other profile naming is not covered, by design — it would mean
  guessing.
- A truncated winget id cannot be acted on. The row is shown and cannot be ticked;
  running `winget upgrade` yourself is the way through.
- Cancelling an upgrade stops the page watching, not the installer.

## Known limits of the uninstaller

- **A leftover is a guess, and the page says so on every row it is guessing on.**
  Nothing here can know that a folder belonged to a program; it can only say what
  the evidence is and let somebody look.
- **An application whose name is short or ordinary gets no name matching at all.**
  jq, Git, Notes, Code and Mail are matched only by a path somebody recorded. That
  is a deliberate miss: it will leave folders behind rather than offer one that may
  be yours.
- **The install folder is often absent or wrong.** Installers are not obliged to
  record it, and about half the entries on this machine have none. Without it the
  path evidence — which is the only strong evidence there is — is unavailable, and
  so are scheduled tasks and services, which are matched by path only.
- **A leftover under `C:\Program Files` is shown and refused.** It is in
  `NeverTouched` and stays there; the row says to remove it by hand.
- **Nothing machine-wide is removed.** A machine-wide application, a service, a
  task made by an administrator: shown with the command, not acted on.
- **An uninstaller that hands off to a second process and exits** will look
  finished while it is still working. The page catches the usual form of this by
  reading the installed list again and saying the entry is still there, but it
  cannot wait for a process it was not told about.
- **`winget list` is still a text table.** A truncated id is kept off the record
  rather than handed back to winget, and a row whose columns do not line up is
  dropped rather than guessed at.
- **Appx `InstalledPath` needs Windows 10 2004.** On an older build the package
  rows have no folder, so they have no path evidence.
