# Contributing to Islet

Thank you for looking. Islet is a one-person project with an open licence, which
means a pull request is genuinely welcome and also that there is no team here to
absorb a change that does not fit. This file is an attempt to make "does it fit"
answerable before you write the code rather than after.

The short version: **per-user, light, and offline.** Those three are below under
[The house rules](#the-house-rules), and they are the reason a change gets refused.

---

## Getting it building

### 1. The SDK

Islet targets `net10.0-windows10.0.19041.0`, so you need the **.NET 10 SDK**. Not
the runtime — the SDK.

**It does not have to be on your PATH, and it does not need administrator.** The
scripts in this repository assume a per-user install, because that is what Islet
itself promises its users and it would be odd to demand more from the people
building it:

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
.\dotnet-install.ps1 -Channel 10.0
```

That installs to `%LOCALAPPDATA%\Microsoft\dotnet`, writes nothing outside your own
profile, and — this is the part that trips people up — **does not add itself to
PATH**. So `dotnet build` in a fresh terminal will say `dotnet: command not found`,
or worse, will find a *different* dotnet: a machine can have the runtime in
`C:\Program Files\dotnet` (on PATH, no SDK) and the SDK in `%LOCALAPPDATA%` (off
PATH), and the first one answers `build` with "No .NET SDKs were found".

Three ways to deal with that, in order of how much they commit you to:

```powershell
# Per command — what every script in this repository does internally
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build Islet.slnx -c Release

# Per terminal session
$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"

# Permanently, for your user only, no administrator
[Environment]::SetEnvironmentVariable(
    'PATH',
    "$env:LOCALAPPDATA\Microsoft\dotnet;" + [Environment]::GetEnvironmentVariable('PATH', 'User'),
    'User')
```

If you would rather use winget: `winget install Microsoft.DotNet.SDK.10`. Check
with `dotnet --list-sdks` that you ended up with 10.x, and note that the version
**must be 9.0.200 or newer whatever you do** — `Islet.slnx` is the XML solution
format and older CLIs cannot read the file at all.

### 2. Build it

```powershell
dotnet build Islet.slnx -c Release
```

Under a minute. Two things about this build that surprise people:

- **Warnings are errors.** `Directory.Build.props` sets `TreatWarningsAsErrors` and
  `EnforceCodeStyleInBuild`, so an unused variable fails the build. This is not
  strictness for its own sake — it is how a codebase full of P/Invoke and nullable
  reference types stays honest. If an analyser rule is genuinely wrong for Islet,
  turn it off in `.editorconfig` **with a comment saying why**, which is what every
  rule already disabled there does.
- **`Islet.Sensors.exe` is built too.** `Islet.FanProbe` is a second executable that
  reads fan speeds and is the only part of Islet that asks for administrator. It has
  to sit beside `Islet.exe`, and the build copies it there.

### 3. Run it

```powershell
dotnet run --project src/Islet.App
```

> **One warning before you run a build of Islet on a machine where you also use
> Islet.** If you have "start at sign-in" switched on, that setting is a shortcut in
> your Startup folder, and a freshly started Islet repoints that shortcut at
> wherever it was started from. Launch a build from `bin\Release\…` and your next
> sign-in may start that build rather than your installed copy. It has happened. If
> you develop on your daily machine, either switch start-at-sign-in off while you
> work or check the shortcut afterwards.

---

## Running the checks

Most modules, and `Islet.Core`, have a `run-checks.ps1` beside their code. None is a
`dotnet test` project — they are console programs, deliberately, because the things
worth checking here are either pure functions with no dependencies or live windows that
no test framework helps with.

```powershell
pwsh -File src\Islet.Core\run-checks.ps1
```

Each prints its result and exits non-zero if anything failed. They keep their settings
and log in a folder of their own under `%TEMP%`, never in `%APPDATA%\Islet`, so they
cannot touch the settings of an Islet you use. Run the one beside whatever you changed.
Three are worth knowing about:
### Text replacement — headless, safe, fast

```powershell
pwsh -File src\Islet.Modules.TextReplace\run-checks.ps1
```

Prints `All N checks passed.` and exits non-zero if anything failed. A few seconds.
It covers CSV round-tripping, word-boundary matching, case handling, Apple `.plist`
import and export, the store's indexing, and — the check that earned its keep —
resolving every P/Invoke the module declares without calling any of them. (A real
bug: `LibraryImport` generates imports with `ExactSpelling`, `MapVirtualKeyEx` is
not an export, only `MapVirtualKeyExW` is, and nothing caught it until expansion
silently stopped working on a live keyboard.)

**It installs no keyboard hook and types nothing anywhere**, so it is safe to run
while Islet itself is running.

You can also point it at a real replacement list, which is checked for round-tripping
and reachability. Only counts and trigger names are printed, never expansions:

```powershell
pwsh -File src\Islet.Modules.TextReplace\run-checks.ps1 -DataFile "$env:APPDATA\Islet\replacements.csv"
```

### Snap — moves real windows, about a minute

```powershell
pwsh -File src\Islet.Modules.Snap\run-checks.ps1
```

**This one takes over your desktop.** It opens a real Notepad and a real File
Explorer window, snaps each of them to every position, measures where they landed
against the monitor's work area, presses a real `Ctrl+Alt+Left` through `SendInput`,
and closes them again. Do not type while it runs. It prints `N passed, M failed`.

None of that can be done headlessly, which is the whole reason it exists as a
harness rather than as unit tests: the invisible resize border only has a size when
DWM is composing one, the work area only shrinks when there is a task bar in it, and
a window only refuses to move when it is maximised.

### Input — swallows the keyboard and mouse for about a second

```powershell
pwsh -File src\Islet.Modules.Input\run-checks.ps1
```

It installs real hooks for about 0.8 seconds, and changes the system pointer settings
and puts them back.

The programs under each module's `harness\` folder drive the desktop in the same way
and are run by hand. CI compiles them all and runs none.
> **If you write a harness that sends keystrokes, read this.** During development,
> one of these harnesses once deleted twenty-three items out of the developer's own
> profile — Desktop, Downloads, Pictures — because it checked that Notepad was in
> the foreground *once, at startup*, then sent `Ctrl+A` and `Delete` before each
> case. A Windows error dialog stole the foreground mid-run, and every keystroke
> after that went to a File Explorer window showing the home folder. Everything
> was recovered, and the lesson is cheap to apply: **re-check the foreground
> window immediately before every destructive keystroke, and abort the run rather
> than continue when it is not yours.** `TargetIsFocused()` and `TargetLost()` in
> `src\Islet.Modules.TextReplace\harness\Program.cs` are the pattern to copy.

---

## What CI does, and what it cannot

`.github/workflows/build.yml` runs on every push and pull request, on
`windows-latest`: restore, `dotnet build Islet.slnx -c Release` with warnings as
errors, every `run-checks.ps1` under `src\` except two, the theme and update checks,
and a compile-only pass over the desktop-driving harnesses. A new module's suite is
picked up without anybody adding it.

The two it does **not** run are Snap and Input, nor any live harness. A hosted
runner has no composited desktop to speak of, no task bar in a meaningful work area,
and no interactive session where `RegisterHotKey` means anything, so wiring them up
would produce a red cross on every single run — and a check that always fails is
worse than no check, because it teaches everyone to ignore the cross.

**So: if your change touches window placement, the keyboard hook, the tray, or
anything else that only exists on a real desktop, run the relevant suite yourself
and say so in the pull request.** CI cannot do it for you and will not pretend to.

---

## The house rules

These three are the ones a change gets refused over, rather than reviewed. None of
them is arbitrary; each is a promise the README already makes to the people running
Islet.

### 1. Per-user. No administrator, ever.

Islet's manifest is `asInvoker`, its installer is `PrivilegesRequired=lowest`, and it
writes to `%APPDATA%\Islet` and `%LOCALAPPDATA%\Programs\Islet` and nowhere else. No
`HKEY_LOCAL_MACHINE`, no `Program Files`, no service, no scheduled task running as
SYSTEM, no "just once, to set it up" elevation prompt.

The single exception is `Islet.Sensors.exe`, the fan-speed reader, which is a
*separate* executable, is marked `requireAdministrator`, and never starts unless the
user switches fan readings on. Started by Islet, it only reads. It also contains fan
control that is switched off behind `--allow-fan-control`, which Islet never passes;
read `src/Islet.FanProbe/FAN-CONTROL.md` before touching that. It is deliberately not referenced by
the main app's assembly. If a feature you want needs administrator, the shape to
propose is "another thing like the fan probe", not "Islet asks for elevation now".

### 2. Light. It idles at about 55 MB.

That is measured, not aspirational, and it took real work to get there: 98.5 MB down
to 55 MB, 37 threads down to 15, software rendering instead of loading the Intel
driver stack for a pill that draws nothing. The floor — WPF, a tray icon, no modules
— is 20 MB, so most of what is left is unavoidable.

The point of the number is that Islet replaces half a dozen separate tray utilities
and has to cost less than they did, on the 8 GB laptop it was built for. What that
means in practice:

- **Build windows on first use, not at startup**, and let them go when they close.
  A visited-every-page session used to hold 45 MB of visual tree.
- **Reach for a heavy subsystem when it is first needed**, not eagerly. The WinRT
  media session is loaded on the first hover over the island, not at launch.
- **Do not add a timer, a thread or a file watcher without saying in the pull
  request what it costs.** Fifteen threads is a number someone fought for.

If you add a window, a timer or a background thread, look at private bytes in Task
Manager with Islet idle before and after. `DESIGN.md` has the full accounting and is
worth reading before any change that allocates.

### 3. Offline. Three uses of the network, and all of them wait for the user.

Islet talks to the network in **exactly three** places. `Updater.cs` asks GitHub whether
a newer release exists; it is off until the user switches it on, and when it is off the
method returns immediately without touching a socket. `SpeedTest.cs` contacts
`speed.cloudflare.com` while a speed test runs that the user pressed Run on; no timer,
start-up path or setting can start it, and the page names the host and the size first.
`Fetch.cs` in Dictation brings the speech engine from `github.com` and its model from
`huggingface.co` when the user presses Download, after the page has named both hosts, the
sizes and the licences, and keeps a file only if it matches a SHA-256 written in the code.

**A pull request that adds telemetry will be refused.** So will analytics, crash
reporting, a "usage ping", an A/B flag service, a remote configuration fetch, a font
or icon loaded from a CDN, and an error dialog that offers to send a report. This is
not a negotiation about anonymisation or opt-out defaults. The README's claim is "No
telemetry of any kind", a user can verify it by watching the process, and a single
exception would make the sentence false.

A feature that genuinely needs the network — fetching an exchange rate for the
converter, say — is a different conversation, and the answer is likely "off by
default, visible in settings, and it says exactly what it talks to". Open an issue
before you write it.

---

## Style, roughly

- **Comments say why, not what.** The codebase is full of comments explaining why
  something odd-looking is correct — why `WS_DISABLED` cannot be used to filter
  windows on Windows 11, why the manifest and not the WinForms bootstrap sets DPI
  awareness. A reviewer will ask about anything surprising that has no comment, so
  it is cheaper to write it than to be asked.
- **Every source file starts with the two-line licence header** the rest of them
  have. Copy it from any neighbouring file.
- **Four spaces, CRLF, UTF-8.** `.editorconfig` has the rest and the build enforces
  it.
- **Nullable reference types are on everywhere.** Do not silence a nullable warning
  with `!` unless you can say in a comment why the compiler is wrong.
- **A new NuGet package needs a justification in the pull request.** Islet has
  exactly one dependency outside the targeting pack — `System.Management`, in the fan
  probe. Every megabyte of package is a megabyte in a 211 MB self-contained release
  and a thing that can break on someone else's machine.
- **Keep a module inside its own folder.** Modules implement `IModule` and are
  registered in `App.xaml.cs`; nothing else in the app should know they exist.

---


## If more than one of you shares one checkout

Normally this section would not need to exist. It does because Islet was built
by several agents working in one working tree at once, and that arrangement has
a trap sharp enough to be worth writing down.

**`git add` stages into an index shared by everyone in that checkout, and a bare
`git commit` commits the whole index — not just the paths you staged.**

So this, which looks careful, is not:

```sh
git add src/Islet.Modules.Yours/
git commit -m "your work"      # also commits whatever anyone else has staged
```

It happened here three times in one afternoon. One commit swallowed eighteen
files of another module's work in progress, which at that moment did not
compile. Another put an entire window-switcher implementation — thirty-one
files — inside a commit whose message was about clipboard documentation. And a
`reset --soft` meant to undo the first left a third module's finished work
staged and in no commit at all, which is the state most likely to be destroyed
by someone else's next `reset`.

No code was lost in any of it, which is the thing to understand about this
failure: it does not corrupt your work, it mislabels it, so nothing goes wrong
until months later when someone runs `git log` to find out why a thing is the
way it is. The window-switcher commit was split back out afterwards, while the
repository was a day old with no forks — a force-push nobody had to be warned
about. That window closes the first time anyone clones you.

Use a pathspec. It ignores the index for every other path:

```sh
git commit -F message.txt -- src/Islet.Modules.Yours/
```

Two more habits that follow from the same cause:

- **`git show --name-only` your commit before pushing.** Cheap, and the only
  thing that catches a commit that quietly grew.
- **Hashes are not stable while others are committing.** A `reset --soft` by one
  worker moves everyone's HEAD. Verify by content, not by hash.

If you can work in your own clone or worktree instead, do that and ignore all of
this.

## Pull requests

Small and single-purpose beats large and comprehensive, mostly because a large
change cannot be reviewed against "does it still idle at 55 MB" in any honest way.

The template asks you to confirm the build is clean, which suite you ran, and the
three house rules. If something there does not apply, delete the line rather than
ticking it untruthfully — an unticked box with a sentence next to it is a perfectly
good answer.

For anything substantial, **open an issue first**. The bug report form asks for the
Windows build number and `%APPDATA%\Islet\log.txt` because nearly every bug in a
program that talks to the shell, DWM and WinRT is a bug on one build of Windows and
not another.

---

## Releases

Maintainer-only, and documented properly in
[`packaging/README.md`](packaging/README.md) — including why the release is
self-contained and ReadyToRun but not single-file, trimmed or compressed, with the
sizes and start times measured rather than guessed.

The short version, now that CI exists: set `<Version>` in `Directory.Build.props`
(it is the only place a version is written), commit, then push an annotated tag.

```powershell
git tag -a v0.2.0 -m "What changed, in the words that will appear on the release page."
git push origin v0.2.0
```

`.github/workflows/release.yml` takes it from there: it checks the tag against
`Directory.Build.props`, runs the checks, runs `packaging\publish.ps1`, and creates
the GitHub release with the zip, the installer and a `.sha256` beside each — using
the tag's own message as the notes. The winget manifest is still updated by hand
afterwards, because its hash has to be the hash of the installer that ended up on
the release page; the run summary prints exactly what to paste.

---

## Licence

MIT, Copyright (c) 2026 Sahil Nahar. By contributing you agree your contribution is
licensed under the same terms. There is no CLA.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.

## A clean local build is not proof that CI will pass

The GitHub runner builds with a newer .NET SDK than the 10.0.405 on the machine
this project was written on. `build.yml` asks for 10.0.x, but the runner has
.NET 11 as well, and with no `global.json` the newest one is used: 11.0.101 on
25 December 2026. A newer SDK ships analyser rules the older one does not have.
`Directory.Build.props` sets `TreatWarningsAsErrors`, so a rule that exists
only on the runner turns into a build failure there and nothing at all here.

This keeps happening, twice on the first day alone and then again with the same
two rules, and each time it was a real defect rather than a pedantic rule:

- **CA2027** in the Watch module — `Task.WhenAny` raced against a `Task.Delay`,
  so every still that arrived promptly, which is nearly all of them, left a
  two-second timer running behind it. On a timer over a live window those
  accumulate.
- **CA2026** in the update tests — `JsonDocument.Parse(...).RootElement`, where
  the document owns pooled buffers and nothing disposed it. The `.Clone()` on
  the end made the element safe to keep, which is a different question from the
  document leaking, and the two are easy to conflate.

Neither was visible to eleven sessions and several thousand local checks. So CI
is not a formality that confirms what you already know: it is the only place
some of these are findable, and the first push of a change is where you find
out.

The temptation is to pin the SDK in `global.json` so the two agree. Resist it in
that direction — it would buy a quiet local build by giving up the stricter gate
that has now caught two genuine leaks. If the gap becomes annoying, close it by
upgrading the local SDK to match the runner, not by holding the runner back.
