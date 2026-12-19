# Upkeep

Disk cleanup that does not lie, and a face for `winget upgrade`.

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
from `Islet.Core.Settings` — the module keeps no settings file at all, which is
itself a design decision and is explained on its settings page.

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

## The page

Two pages behind a segmented switch, each built on first use rather than at startup.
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
