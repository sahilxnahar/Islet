# Packaging Islet

Everything needed to turn a working build into something a stranger can install.

| | |
|---|---|
| [`publish.ps1`](publish.ps1) | One command: builds the program, the portable zip, the installer and the checksums |
| [`installer/Islet.iss`](installer/Islet.iss) | Inno Setup script — per-user, no administrator |
| [`winget/`](winget/) | The three-file winget manifest set |
| [`make-icon.ps1`](make-icon.ps1) | Draws `Islet.ico`; run only if the tray icon's design changes |
| `Islet.ico` | The pill, at eight sizes. Committed, so a release does not depend on running the script |

```powershell
pwsh -File packaging\publish.ps1
```

leaves `packaging\dist\` holding the zip, the installer, a `.sha256` beside each,
and `release.md` with the numbers to paste into the GitHub release.

---

## Choosing the publish profile

Measured on this project, not guessed from a blog post. Twelve-core i5-13420H,
16 GB, Windows 11, .NET 10.0.405 SDK, `win-x64`, Release.

**Sizes re-measured** against the current ten-project solution, with
`Islet.FanProbe` published into the same folder — which is what a release actually
contains and what an earlier version of this table got wrong. Publishing
`Islet.App` alone understates every row, and understates the single-file rows
badly, because there the probe stops sharing the app's runtime and gets a whole
copy of its own.

| Profile | Files | On disk | Warm start † | Build |
|---|---:|---:|---:|---:|
| Framework-dependent | 23 | **26.2 MB** | 188 ms | 3 s |
| Framework-dependent + R2R | 23 | 28.2 MB | — | 3 s |
| Framework-dependent, single-file | — | *does not build* | — | — |
| Self-contained | 269 | 179.8 MB | 263 ms | 4 s |
| **Self-contained + ReadyToRun** | 269 | 211.6 MB | **185 ms** | 4 s |
| Self-contained, single-file | 15 | 292.6 MB | 201 ms | 9 s |
| Self-contained, single-file + R2R | 15 | 401.4 MB | 219 ms | 106 s |
| …+ compression | 15 | 175.6 MB | 571 ms | 23 s |
| …+ trimming | — | *does not build* | — | — |
| …+ trimming, forced through | 7 | 182.5 MB | **crashes** | 44 s |

† **Warm start and the two trimming rows are from the earlier seven-project
measurement and have not been re-run.** Timing this app means launching it, and a
second Islet on a machine where the first is not running repoints the user's
startup shortcut at wherever it was launched from — which happened once already
(see the note). Several sessions are working on this desktop, so the sizes were
re-measured and the timings deliberately were not. Treat the timing column as
ordering, not magnitude; the sizes are current.

**Warm start** is time from `Process.Start` to the first window, median of three
runs — the number that matters, because this is a tray app that starts at login and
then lives for days.

**The chosen profile is self-contained plus ReadyToRun, not single-file, not
trimmed, not compressed.** Four decisions, each with a reason:

**Self-contained, despite being seven times larger than framework-dependent.**
Islet's README promises "No administrator rights, ever", and the app's manifest is
`asInvoker`. Installing the .NET Desktop Runtime normally needs an administrator.
Shipping a 26 MB download that fails on a clean machine until someone with admin
rights fixes it would make that promise false in the one place it matters most —
the first five minutes. Pass `-FrameworkDependent` to `publish.ps1` if a build for
a managed fleet that already has .NET 10 is ever wanted.

**ReadyToRun, even though it adds 32 MB.** It is the only change here that makes the
app faster rather than slower: 185 ms against 263 ms warm, a 30% cut. The work it
saves — JIT-compiling WPF's startup path — outweighs the extra bytes to read. For
something that starts at login, next to a dozen other things starting at login,
that is the right side of the trade.

**Not single-file**, which is the counter-intuitive one, and more so now the
measurement is honest. Islet ships *two* executables: `Islet.exe` and the elevated
sensor helper `Islet.Sensors.exe`. Published side by side into one folder they share
a single copy of the .NET runtime — 179.8 MB. Published as single files they get one
copy each — 292.6 MB. **Single-file costs 113 MB here**, and with ReadyToRun on top
the single-file build reaches 401.4 MB against the chosen profile's 211.6 MB. It
buys a tidiness the user never sees, because they download one
`Islet-Setup-x.y.z.exe` either way; that is what an installer is for. A single-file
app is also slower to start cold, because it must extract its native libraries
first.

This is the row an earlier version of this table got most wrong, by publishing
`Islet.App` alone. Leave the probe out and single-file looks like it costs ~88 MB;
put it in and the figure is 113 MB, because the probe is exactly the thing that
stops sharing a runtime when you switch single-file on.

**Not compressed**, and this is now the closest call in the table.
`EnableCompressionInSingleFile` produces the **smallest** self-contained build of
all — 175.6 MB, below even the chosen profile's 211.6 MB. It also took warm start
from 219 ms to 571 ms, and it does that on *every* launch, forever, because the
payload is decompressed each time. For a tray app the 36 MB is not worth a third of
a second at every login, and the download is the installer's 59 MB regardless. If
on-disk size ever becomes the binding constraint, this is the row to revisit — but
re-measure the warm start before trusting it.

**Not trimmed, and not because it is risky — because it does not work.** The SDK
refuses outright:

```
error NETSDK1175: Windows Forms is not supported or recommended with trimming
enabled.
```

Islet references WinForms for `NotifyIcon`, which WPF still does not provide. Forced
through with the SDK's private escape hatches
(`_SuppressWinFormsTrimError`, `_SuppressWpfTrimError`), it does build, and the
result is 182.5 MB — 13% smaller than the chosen profile. It also dies immediately:

```
Faulting application name: Islet.exe
Faulting module name: KERNELBASE.dll
Exception code: 0xc0000005
```

An access violation before the first window. That is what trimming a framework built
on reflection and COM interop does, and 13% is not a reason to go looking for which
of several hundred types the linker removed. `PublishAot` is not an option either:
WPF does not support it at all.

### What a release actually weighs

`publish.ps1` run against this repo at 0.1.0, with all ten projects in the solution:

```
269 files, 211.6 MB
Compressing the portable zip ...
  83.8 MB
Building the installer ...
  59.1 MB
```

211 MB on disk, and **59 MB to download** — most of the payload is .NET's own
assemblies, which compress extremely well. Worth knowing before the on-disk number
frightens anyone: the thing a user actually waits for is 59 MB, once.

The installer is 29% smaller than the zip of the same files, which is the one place
Inno's `lzma2/max` with `SolidCompression` earns its 35 seconds of compile time:
`Compress-Archive` deflates each entry separately, while solid LZMA2 compresses the
whole payload as a single stream and so gets to notice how much two hundred .NET
assemblies have in common. If the zip ever matters more than the installer, that is
the knob to turn.

### The fan probe, and why `publish.ps1` publishes it itself

`Islet.Sensors.exe` is a separate executable that has to sit beside `Islet.exe`.
`Islet.App.csproj` used to copy it with a target running `AfterTargets="Build"`,
which cannot work: a file a custom target drops into `bin\` is not a publish item,
so it never reaches the publish folder however the glob is written. A published
release therefore contained **no `Islet.Sensors.exe` at all**, the app looked
perfectly healthy, and fans and temperatures silently never worked.

That is fixed in the csproj now, by a second target running `AfterTargets="Publish"`.
`publish.ps1` keeps its own belt and braces regardless: it publishes
`Islet.FanProbe` explicitly into the same folder and then **hard-fails if either
executable is missing**, so a release cannot be cut without one. The two guards
catch different mistakes — the csproj protects a plain `dotnet publish`, the script
protects a release — and they cost nothing to keep both.

> **Known regression in the csproj fix, reproduced here.** The publish target globs
> the probe's `bin\$(Configuration)\$(TargetFramework)\` and excludes `win-*\`. On a
> RID-specific publish the probe builds *into* `win-x64\`, so on a clean tree the
> item list is empty and the target's own `<Error>` fires:
>
> ```
> error : Islet.Sensors.exe was not found, so this publish would ship with no fan
> or temperature support. Build Islet.FanProbe first.
> ```
>
> `publish.ps1` fails with it, which means **a release cannot be cut from a clean
> checkout or in CI**. It passes on a developer machine only because an earlier
> non-RID build left files in the folder the glob does look at. Replacing the glob
> with an `<MSBuild Targets="Publish" … PublishDir="$(PublishDir)">` call on
> `Islet.FanProbe.csproj` fixes it; that was tested on a wiped tree and produced a
> correct payload for both the self-contained and the framework-dependent profile,
> `System.Management.dll` included. The csproj belongs to another session, so this
> is reported rather than changed.

---

## Why Inno Setup

WiX produces an MSI, which is the more "official" Windows format, and it is the
wrong choice here.

**Per-user without administrator is one line in Inno and a minefield in MSI.**
`PrivilegesRequired=lowest` and Setup never requests elevation, never shows a UAC
prompt, and writes nothing outside the user's own profile. A per-user MSI needs
`ALLUSERS=""`, trips ICE validation, cannot be repaired by an elevated process, and
brings the familiar mess where a per-user and a per-machine install of the same
product cannot coexist and each tells the user the other is "already installed".

**The installer should not contradict the app.** Islet's manifest is `asInvoker` and
its README says "No administrator rights, ever". An installer that raised a UAC
prompt would be the only part of Islet that did — and on an unsigned build that
prompt is the yellow "Unknown publisher" one, which is exactly the wrong first
impression for a free tray utility nobody has heard of.

**winget supports Inno first-class.** `InstallerType: inno` tells winget the silent
switches without the manifest having to spell them out, and Inno's `HKCU` uninstall
entry is what winget matches on for upgrade detection.

**CI already has it.** GitHub Actions' `windows-latest` runners ship Inno Setup
preinstalled, so building the installer needs no extra step. WiX would need a tool
install on every run.

**There is nothing for MSI's machinery to do.** No COM registration, no services, no
custom actions, no shared components — Islet is a folder of files, two shortcuts and
an uninstall entry. The transactional rollback that justifies MSI's complexity has
nothing to roll back.

The honest counter-argument: MSI is better for *managed* deployment — Group Policy,
Intune, SCCM. Islet is a per-user tray utility, which is not that audience. If it
ever becomes that audience, the answer is to ship an MSI **alongside** this, not to
replace it.

### What the installer does

- Installs to `%LOCALAPPDATA%\Programs\Islet`, per-user, no elevation
- Start Menu entries for Islet and for Islet's settings window
- Optional, **unticked**: start at sign-in, and a desktop shortcut
- Refuses to install below Windows 10 1809, the floor the app enforces anyway
- Uses the Restart Manager to close a running Islet before replacing its files
- Keeps the install folder and the chosen tasks across upgrades

The start-at-sign-in entry is written to `{userstartup}\Islet.lnk` — deliberately the
same folder, filename and target that `Islet.Core\StartupShortcut.cs` uses. That
class treats the presence of that file as the truth about whether start-at-login is
on, so an entry made by the installer shows up correctly ticked in the settings
window and can be turned off there. Give it any other name and the app and the
installer would quietly disagree about a setting the user can see.

### What the uninstaller leaves alone

`%APPDATA%\Islet` — settings, the text-replacement list, the clipboard history and
the log. Nothing in the script writes to it and nothing deletes it. Removing a
program is not consent to delete the data it made, and someone uninstalling in order
to reinstall a version that works would otherwise lose all of it.

It *does* remove `{userstartup}\Islet.lnk` even when the app rather than the
installer created it, because a startup shortcut pointing at a deleted executable is
an error dialog at every sign-in.

### Building it

Inno Setup 6.3 or newer (`ArchitecturesAllowed=x64compatible` is 6.3+):

```powershell
winget install --id JRSoftware.InnoSetup --scope user
```

`publish.ps1` finds `ISCC.exe` on PATH or in the usual install folders and builds the
installer automatically. If it is not installed, the script says so, skips that step
and still produces the zip and its checksum.

#### What has actually been verified

Compiled with Inno Setup 6.7.3, then installed and uninstalled on Windows 11
(10.0.26300) as an ordinary user. From Setup's own log:

```
User privileges: None
Administrative install mode: No
Install mode root key: HKEY_CURRENT_USER
RestartManager found no applications using one of our files.
```

- **No administrator.** `User privileges: None` is Setup reporting that it never
  had any, so there was no UAC prompt to decline.
- **Per-user.** 271 files in `%LOCALAPPDATA%\Programs\Islet`, one key under HKCU,
  nothing in HKLM.
- **The uninstall key is `{4D4EBC71-…}_is1`**, which is exactly the `ProductCode`
  in the winget manifest, so winget will track the package rather than lose it.
- **Start Menu, Startup and desktop entries** are created from the tasks chosen and
  only those: with `/TASKS=startupicon` the Startup shortcut appeared and the
  desktop shortcut did not.
- **Uninstall removed all of it** — files, both Start Menu entries, the Startup
  shortcut and the registry key — and reported `Removed all? Yes`.
- **`%APPDATA%\Islet` survived**, verified by SHA-256 of every file before and
  after rather than by re-reading this script: all six, `replacements.csv`
  included, byte-for-byte identical. Neither the install log nor the uninstall log
  mentions that folder at all.

Two things remain untested, both because they need a second machine: installing on
a Windows that has never had .NET, and upgrading in place over an older version
while Islet is running.

> **One compile error worth remembering if you edit the `AppId`.** Inno reads `{`
> as the start of a constant, so a bare `AppId={4D4EBC71-…}` does not compile — it
> fails with `Unknown constant "4D4EBC71-…"`. The opening brace must be doubled in
> the `#define`. The value that reaches the registry is still the single-brace GUID.

---

## Cutting a release

1. Set `<Version>` in `Directory.Build.props`. It is the only place a version is
   written; everything else reads it.
2. `pwsh -File packaging\publish.ps1` — produces `packaging\dist\`.
3. Install `packaging\dist\Islet-Setup-<version>.exe` on a machine that has never had
   Islet, and check: no UAC prompt, the tray icon appears, Start Menu entries work,
   `%APPDATA%\Islet` survives an uninstall.
4. Tag `v<version>` and push it.
5. Create the GitHub release and upload everything in `packaging\dist\`.
6. `pwsh -File packaging\publish.ps1 -StampManifests` — fills the real release URL
   and SHA-256 into `packaging\winget\`, then re-validates.
7. Submit to winget (below).

**The two things that cannot be filled in before a release exists** are the
installer's `InstallerSha256` and its `InstallerUrl`, because neither the file nor
the release page exists until step 5. They are committed as a release URL for the
version in `Directory.Build.props` and a SHA-256 of all zeros, which is
syntactically valid — `winget validate` passes — and obviously not real. Step 6
replaces both; `publish.ps1` computes the hash from the installer it just built, so
nobody has to run `Get-FileHash` by hand and paste it into the right line.

The `.sha256` files `publish.ps1` writes beside each download are in `sha256sum`
format, so `sha256sum -c Islet-Setup-0.1.0.exe.sha256` works, and the app's own
updater fetches the one beside the installer before running anything it downloaded.

### Submitting to winget

```powershell
winget validate --manifest packaging\winget
winget install wingetcreate
wingetcreate submit --token <github-pat> packaging\winget
```

or by hand: fork `microsoft/winget-pkgs`, copy the three files to
`manifests/s/SahilNahar/Islet/<version>/`, open a pull request. The pipeline installs
the package in a sandbox and will reject a manifest whose hash does not match the
file at `InstallerUrl`.

`winget validate` passes on the current manifest set (winget v1.30.320).

> The package identifier `SahilNahar.Islet` and the repository `SahilNahar/Islet`
> are assumptions — the repo has no remote yet. If it lands anywhere else, change
> `PackageIdentifier` in all three manifests, the URLs in the locale and installer
> manifests, `-Repository` in `publish.ps1`, and `Updater.Repository` in the app.
> The `AppId` GUID in `Islet.iss` must **not** change: it is the product's identity
> across versions, and changing it gives Windows a second Add/Remove Programs entry
> and loses winget's track of the package.

---

## Auto-update

`src\Islet.Core\Updater.cs` asks GitHub whether a newer release exists.
`src\Islet.App\UpdateCheck.cs` shows the answer, and the tray menu and settings
window both call it — but `Updater.Repository` is never set, and `Updater.CheckAsync`
returns `null` immediately when it is empty. The whole path is wired and inert.

Making it work needs three things that do not exist yet: somewhere for the check to
run on its own, a way to tell the user that does not steal focus, and a way to
actually apply an update to a program that is currently running and holding a
keyboard hook. The design and the exact code are in the session note at
`side-session-notes\local_97606788-0c44-450d-8f1c-db0af2c99357\packaging.md`, ready
to paste; it compiles against this solution with `TreatWarningsAsErrors` on.

The short version: the check runs two minutes after start and at most once a day,
only when the user has switched it on; the user is told with a tray balloon rather
than a dialog; and an update is applied by downloading the installer, verifying it
against its published SHA-256, and starting it from `App.OnExit` — after the tray
icon is disposed and every module is stopped, so the keyboard hook is gone and no
file is held. `winget upgrade` remains the better route, because winget checks the
hash recorded in `microsoft/winget-pkgs`, which is a different origin from the
download.

## Code signing

There is none, and it is the largest remaining gap. An unsigned installer gets a
SmartScreen warning until enough people install it anyway, and the app's updater can
verify that a download arrived intact but not that GitHub served what was built.
Fixing it properly needs an Authenticode certificate; an OV certificate is a few
hundred a year and still has to build SmartScreen reputation, and an EV one is more.
Until then, the honest position is that winget is the safest way to install Islet,
because the hash in `microsoft/winget-pkgs` was reviewed by someone other than the
author.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
