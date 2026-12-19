# Islet.Modules.TextReplace

The macOS Text Replacement feature, as an Islet module. You type a short trigger,
it becomes the long text, in any application.

Ported from a standalone .NET Framework 4.8 WinForms app of the same purpose.
That app was not modified in any way —
it is still installed, still running, and still owns its own data folder.

---

## Wiring it up — done

The module is in the suite. Three additive edits, nothing else in those files
changed:

| File | Change |
|---|---|
| `Islet.slnx` | `<Project Path="src/Islet.Modules.TextReplace/…csproj" />` after Mixer |
| `src\Islet.App\Islet.App.csproj` | a `ProjectReference` to the module |
| `src\Islet.App\App.xaml.cs` | `using Islet.Modules.TextReplace;` and `_host.Register(new TextReplaceModule());` |

`Id` is `text-replace` and `EnabledByDefault` is **false** — it installs a
system-wide keyboard hook, which is not something to switch on for somebody
without asking. It appears in Islet's settings list, switched off, until the user
turns it on.

Verified in the real host: with the module enabled, Islet's own log reads

```
text-replace: hooks installed
text-replace: 0 replacement(s) loaded
text-replace started
```

`CreateSettingsView()` returns the settings page, which carries an **Edit list…**
button; `ShowList()` opens the list window directly if you would rather hang it
off the tray menu.

`Islet.Modules.Clipboard` and `Islet.Modules.Convert` exist on disk but are **not**
in `Islet.slnx` or referenced by `Islet.App`. They are other sessions' work and
were left exactly as they were.

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build Islet.slnx -c Debug
```

---

## One app, not two

The standalone TextReplacements app has been retired in favour of this module:

- The 49 entries were **copied** (never moved) from
  `%APPDATA%\TextReplacements\replacements.csv` into `%APPDATA%\Islet\replacements.csv`.
  Both files are byte-for-byte identical; the old one is still there untouched, as
  a backup you did not ask for but now have.
- `text-replace` is **enabled** in `%APPDATA%\Islet\settings.json`.
- `TextReplacements.lnk` was removed from the Startup folder, and the running
  process stopped. Nothing was uninstalled and no project file was touched — the
  app still exists in its own folder, and its own
  settings screen will recreate the shortcut if you ever want it back.

Islet repoints its own startup shortcut at whichever copy of itself you launch.
Running the Release build therefore moved `Islet.lnk` from `bin\Debug\…` to
`bin\Release\…`. That is the faster build and the right one to start at login, but
it is worth knowing: it will not change again until you run a different copy, so a
Debug rebuild during development will not be what starts at login.

**Verified against the shipped app, not the harness.** `harness … external` starts
no module of its own and drives Notepad against whatever already owns the keyboard
hook — the real `Islet.exe`. It uses a trigger added for the test, so none of your
own entries is ever typed, read back or written anywhere. Both the Debug and the
Release build passed.

One other thing turned up: `espanso.lnk` is still in your Startup folder. Espanso
is another text expander. It is not running, so it is not conflicting today, but
two expanders with overlapping triggers would both fire. Left alone — it is not
mine to remove.

---

## Performance

The keyboard hook is the hot path, and it is hotter than it looks: the callback
runs on the UI thread of the whole app, Windows silently unhooks a callback that
overruns `LowLevelHooksTimeout` (300 ms), and every allocation on it is a garbage
collection the user feels as a stutter *while they are typing*.

`FindMatch` runs on every boundary character — every space. Measured with
`run-checks` in Release, 200 000 iterations, against a 52-entry list whose longest
trigger is a 20-character phrase:

| | before | after |
|---|---|---|
| FindMatch, no match (every space you type) | 218.1 ns, **104 B** | **94.4 ns, 0 B** |
| FindMatch, match found | 270.2 ns, 176 B | **146.5 ns, 32 B** |
| gen0 collections over the run | 3 and 5 | **0** and 1 |

```powershell
& ".\src\Islet.Modules.TextReplace\tests\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.TextReplace.Tests.exe" --bench
```

Two changes did it, and the first was fixing damage the phrase-trigger work had
done:

1. **Nothing allocates until there is something to expand.** The matcher used to
   cut a `string` out of the keystroke buffer for every candidate length. Phrase
   triggers made that far worse, because the longest trigger sets how many
   candidates get tried — a 20-character phrase meant up to 20 throwaway strings
   per space. It now matches over a `ReadOnlySpan<char>` against a
   `Dictionary.AlternateLookup<ReadOnlySpan<char>>`, and returns the matched
   *length*; the one string is cut only once an expansion is definitely happening.
2. **Candidate lengths no trigger has are skipped.** The store keeps a bool array
   of which trigger lengths exist, so the matcher stops hashing slices of the
   buffer for lengths that could not possibly match. This is where most of the
   time went.

The deferral check builds its prefix with `stackalloc` for the same reason.

Behaviour is unchanged and that is the point: all 230 checks and all 27 live cases
pass identically before and after.

### Where the app's idle CPU actually goes

The matcher work above is real but it is not what an always-on tray app costs you.
That is idle CPU, and on a laptop it is battery. I measured it by turning modules
on and off, 60–120 second samples:

| configuration | idle CPU | working set |
|---|---|---|
| text-replace only | **0.000 %** | 74 MB |
| + mixer, constructed but never shown | **0.000 %** | 101 MB |
| menu bar on as well | **1.3–1.7 %** | 170 MB |
| menu bar shown, its one-second tick disabled | **0.000 %** | 156 MB |

So **all of Islet's idle CPU is the menu bar's one-second tick**, and text
replacement contributes none of it — the keyboard hook costs nothing when you are
not typing. The window merely being on screen is free too; it is the repaint that
costs, because the CPU and memory readouts genuinely change every second.

**Two things I was wrong about, and the measurement said so:**

- The network readout looked like the culprit: `GetAllNetworkInterfaces()` is
  9.7 ms of a 10.2 ms call in a microbenchmark, and this machine has **49 network
  adapters**. I cached the adapter list (rebuilt only on a `NetworkChange` event,
  plus a 60-second fallback) and got the call to 0.31 ms and 26 KB. **It did not
  measurably change the app's idle CPU.** The tight-loop benchmark had inflated
  the figure with garbage-collection time that does not arise when the call
  happens once a second. The change is still worth keeping — 68 KB/s less garbage
  and real work off the UI thread, which is the thread the keyboard hook runs on —
  but it is not the 1 % it looked like.
- `AllowsTransparency="True"` makes the menu bar a layered window, which WPF
  renders in software. Turning it off measured **worse** (2.06 % against 1.56 %).
  That change is fully reverted; the file is byte-identical to how I found it.

Turning the disk, network and date readouts off changed nothing either (1.69 %
against 1.56 %). **Beware the noise**: repeat samples of the same configuration
ranged 1.39–2.06 %, so treat any difference under about 0.5 % as nothing,
especially while the machine is busy building.

### One real bug, found and fixed

`MixerWindow` started its 900 ms tick on `Loaded` and stopped it only on `Closed`
— but the mixer is **hidden, never closed**. So from the first time anyone opened
it, it enumerated every audio session over COM every 900 ms for the rest of the
session, behind a window nobody could see. `AudioMixer.Sessions()` measures
**5.5 ms** a call, and the same tick asked `MasterMuted()` twice and built two
fresh `SolidColorBrush`es.

Measured end to end — open the mixer, click away so it hides, then watch for 90
seconds:

| | idle CPU |
|---|---|
| before | **2.361 %** |
| after | **1.094 %** |

That is about 1.3 % of a core given back, and it returns the app to its
menu-bar-only baseline. The tick now stops on `IsVisibleChanged`, the mute state
is read once, and the brushes are static and frozen.

### What I did not change

`Directory.Build.props`, `Islet.Core/Settings.cs`, `Audio/**` and
`Islet.Modules.MenuBar/**` are untouched. The menu bar's cost is inherent to
showing a live CPU readout once a second; the only lever is the update rate, and
slowing it is a change to how the app behaves, which is yours to make, not mine.
For the record: 1 s measured 1.30 %, 2 s 1.08 %, 5 s 0.81 % — a weaker effect than
you would expect, and close enough to the noise that I would not trust the shape
of it.

---

## Customising how an entry fires

Two axes, both asked for and both built: a trigger can be a **phrase**, and each
entry can carry its **own rules** instead of obeying one global setting.

### Phrase triggers

A trigger is no longer limited to one word. `see you soon` → `See you soon!`
works, and so does punctuation inside a trigger (`e.g`). The keystroke buffer
went from 64 to 128 characters to make room.

The one thing that still cannot work is a trigger **ending** in a boundary
character while it fires on a word boundary: typing that character is what asks
the matcher to look, and at that moment the trigger is not yet finished. The
editor says so, and now says so accurately — set **Fires** to *Instantly* and
`(c)` → `©` works, which it did not before.

### Longer triggers win

Add `ty so much` next to `ty` and the short one would fire at the first space,
making the long one unreachable forever. **Let a longer trigger win** (on by
default, in the module's settings) holds the short one back while a longer
trigger starting with it is still reachable.

The cost is real and stated in the UI: where a longer trigger shadows it, the
short one stops firing on its own. The editor lists every such pair, and an
import warns about any it creates. Checked against the live 49-entry list:
**no prefix shadows, so the default changes nothing for it.**

### Per-entry rules

| Rule | Values | Default |
|---|---|---|
| On/off | a row kept but not firing | on |
| Fires | *After a word* / *Instantly* / *Anywhere* | After a word |
| Capitals | *As set* / *Smart* / *Verbatim* / *Exact* | As set (follows the global setting) |
| Only in | process names, `;`-separated | everywhere |
| Never in | process names, `;`-separated | nowhere excluded |

*As set* is a fourth state, not a synonym for Smart: the entry has no opinion and
the module-wide setting decides.

*Instantly* fires the moment the last character is typed. *Anywhere* also drops
the word-start requirement, so it fires mid-word too — the loosest rule, and the
easiest to surprise yourself with.

An entry scoped out of the current app does not block the match: a shorter
unscoped trigger can still win, which is why `FindMatch` takes a filter rather
than testing scope after the fact.

### The file stays readable

`replacements.csv` keeps **two columns** while every row is plain, and widens to
seven (`shortcut,expands_to,enabled,case,mode,only_in,never_in`) only once a row
carries a rule. So an uncustomised list is still the file a spreadsheet opens and
the standalone app could read.

Reading is backward and forward compatible: an old two-column file loads with
every rule at its default, a headerless wide row loads positionally, and columns
are matched **by name**, so a file whose columns were reordered in a spreadsheet
still loads into the right fields rather than silently scrambling the rules.

Apple `.plist` has nowhere to put the rules, so an export to plist carries the
trigger and expansion only. CSV is the lossless format.

---

## What was ported

| From the old app | To here | Notes |
| --- | --- | --- |
| `Model.cs` | `Replacement.cs`, `TextReplaceOptions.cs` | `Replacement` is now an immutable record; settings are JSON, not INI |
| `Native.cs` | `NativeMethods.cs` | `LibraryImport` everywhere the signature allows |
| `ExpansionEngine.cs` | `ExpansionEngine.cs` | matcher logic unchanged |
| `TextInjector.cs` | `TextInjector.cs` | WPF clipboard instead of WinForms; timing untouched |
| `CsvFile.cs` | `CsvFile.cs` | unchanged behaviour |
| `ReplacementStore.cs` | `ReplacementStore.cs`, `LegacyList.cs` | plus `AtomicFile` |
| `ApplePlist.cs` | `ApplePlist.cs` | now exports as well as imports |
| `tests\Tests.cs` | `tests\Checks.cs` | 117 checks, up from 85 |

The WinForms UI (`MainForm`, `EditForm`, `SettingsForm`, `TrayApp`, `Program`,
`AppIcon`) was **not** ported. `ReplacementsWindow` and `TextReplaceSettingsView`
are new WPF, in the `SettingsWindow.xaml` dark theme (`#15141A` background,
`#1D1C24` cards, `#7DD3FC` accent, Segoe UI Variable Text).

Modernised throughout: file-scoped namespaces, nullable reference types,
collection expressions, records, pattern matching, `LibraryImport`.

### The hard-won behaviour, kept

Every one of these was a real bug in the original. They are preserved deliberately:

- **Ctrl+V is paced as three separate injections** (`TextInjector.SendCtrlV`) —
  Ctrl down, pause, V, pause, Ctrl up. As one `SendInput` array behind a burst of
  backspaces it failed 14 times in 49. The settle delay still scales with the
  number of backspaces.
- **The clipboard restore waits for the paste to land**, 250–2000 ms scaled by
  backspace count, and checks `GetClipboardSequenceNumber()` first so it never
  clobbers something the user copied in the meantime.
- **`VK_PACKET` (0xE7) is handled** — the character rides in `scanCode`. Dictation,
  emoji pickers and Remote Desktop all arrive this way.
- **Our own input is stamped `dwExtraInfo = 0x54585250`** and always ignored,
  whatever the settings say.
- **`LLKHF_INJECTED` is how synthetic input is spotted**, and `IgnoreSyntheticInput`
  defaults to **true**, which is what stops Wispr Flow's dictated text from firing
  triggers.
- **The clipboard payload is marked** `ExcludeClipboardContentFromMonitorProcessing`,
  `CanIncludeInClipboardHistory`, `CanUploadToCloudClipboard` and
  `Clipboard Viewer Ignore`, so expansions never enter Ditto or Windows clipboard
  history.
- **Expansion content is never logged.** Only the trigger and a character count.

---

## Data, and the old app

| | |
| --- | --- |
| List | `%APPDATA%\Islet\replacements.csv` |
| Settings | `%APPDATA%\Islet\text-replace-settings.json` |

The standalone app's `%APPDATA%\TextReplacements\` folder is **read once and never
written**. On first run, if its `replacements.csv` exists and this module's list is
empty, it offers to **copy** the entries across. The original is left exactly where
it is, so the old app keeps working. The question is asked once, whatever the
answer, and the copy merges without overwriting.

---

## Checks

```powershell
.\src\Islet.Modules.TextReplace\run-checks.ps1
```

**176 headless checks pass.** The original's suite was 85 (139 with its real
49-row CSV passed on the command line); all of those came across, plus checks for
plist export round-tripping, `Add`/`Replace`/`Remove` reindexing, removing one of
two identical rows, the migration copy, and the whole of the customisation work:
phrase triggers, deferral, prefix shadows, every per-entry rule, and the CSV
widening and column-name mapping.

Run against the real list for the full equivalent of the original's 139:

```powershell
.\src\Islet.Modules.TextReplace\run-checks.ps1 -DataFile "$env:APPDATA\TextReplacements\replacements.csv"
```

That gives **230 passing**, and reports the same shape as the original did for that
file: 49 rows, 0 skipped, 4 multi-line, 9 non-ASCII, 4 with a trailing space,
longest expansion 1009 chars. It also now reports whether that list contains any
prefix shadows — it does not, so deferral changes nothing for it. It only prints
counts and trigger names — never an expansion.

---

## The bug phrase triggers were hiding

Running the live harness repeatedly turned up an intermittent failure — about half
of runs — where the first characters of a long trigger survived the expansion:

```
typed    [see you soon ]
expected [See you soon! ]
got      [sSee you soon! ]        ... and [seSee you soon! ], [see See you soon! ]
```

Only ever the long ones. `omw`, `url` and `np` never failed. The amount left over
varied, which ruled out an off-by-one in the backspace count.

My first diagnosis was wrong and worth recording. The settle delay after the
backspaces is `PasteDelayMs + backspaces × 2`, floored at 40 ms — so a
three-letter trigger waited 40 ms and a twelve-character phrase waited 44 ms, four
milliseconds more for nine more backspaces. That looked like the answer. Raising
the coefficient to 8 ms changed nothing: still three failures in six runs.

The log settled it. `SendInput` is checked for partial delivery and logs when it
happens; across three runs with a failure in them it **never fired once**. Every
event was injected. The target was throwing them away — Windows 11's Notepad is a
WinUI app with an asynchronous text pipeline, and it drops keys from a burst it
cannot drain. Waiting longer afterwards cannot help, because by then the keys are
already gone.

So the fix is not a longer wait, it is pacing — the same lesson the original
learned for Ctrl+V, which sends the modifier as three separate injections rather
than one array. `SendBackspaces` now sends one key per injection with a short gap
instead of putting the whole burst in a single `SendInput` array.

| | clean runs |
|---|---|
| before | **3 of 6** |
| after | **8 of 8** |

This was mine, introduced with phrase triggers: a one-word trigger is three or
four backspaces, small enough that the burst always drained. Twelve is not. The
feature did not break the injector so much as walk into a limit that had never
been reached before.

## A hazard I introduced, and closed

Once your real list lived at `%APPDATA%\Islet\replacements.csv`, the live harness
became dangerous. It starts a *real* module, and a real module loads whatever list
is there — so it was driving Notepad against **your** 49 entries. Ten cases failed
because none of the test triggers are in your list, which is how I noticed.

The failing run is not the worry. The worry is a test trigger colliding with a
real one. The harness types `addr` and expects a London tourist attraction; on a
real list `addr` is somebody's home address, and it would have been typed into
Notepad and copied into a results file. One trigger did collide — `omw`, which you
have — and the run captured a line of unrelated text that was already sitting in
the Notepad window. I deleted those result files.

`ReplacementStore.DefaultPath` now honours `ISLET_TEXTREPLACE_LIST`, and the
harness points it at a fixture of its own under `%TEMP%` before starting the
module. The shipped app never sets it. Verified: your list's SHA-256 is identical
before and after a full live run.

Two of the fixture entries were wrong when I first wrote them, and the failures
were mine rather than the engine's: the "fires mid-word" case needs the trigger to
sit inside the typed word (`tm2` in `atm2`, not `atm`), and smart case only
changes anything when the typed capitals *differ* from the stored trigger, so that
entry has to be stored lowercase.

## What I actually ran

`harness\` is a small WPF program that starts the module for real and drives
Notepad with it. The failures that matter in this module are all failures of timing
against a live window, and none of them reproduce headlessly.

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build src\Islet.Modules.TextReplace\harness\Islet.Modules.TextReplace.Harness.csproj -c Debug
.\src\Islet.Modules.TextReplace\harness\bin\Debug\net10.0-windows10.0.19041.0\Islet.Modules.TextReplace.Harness.exe live results.txt shots\
```

### Verified by running it — all 27 live cases passing

Against Notepad on Windows 11 26300, with the standalone app still running in the
tray:

- simple expansion — `omw ` → `On my way! `
- **all-caps trigger** — `OMW ` → `ON MY WAY! `
- capitalised trigger — `Omw ` → `On my way! `
- **`curl ` does not fire the `url` trigger** (and `whirl ` does not fire `rl`)
- **multi-line expansion** — three lines, pasted intact
- trigger inside a word is inert — `homw ` stays `homw `
- trailing space inside an expansion is kept — `np ` → `No problem` + two spaces
- non-ASCII expansion — `inr ` → `₹ `
- Return as the boundary key — re-sent after the paste, not pasted as a newline
- **with the synthetic-input guard ON, text injected by another program does not
  expand** — tested both as `VK_PACKET` (how dictation does it) and as virtual key
  codes
- with the guard OFF, injected text *does* expand — so the `VK_PACKET` path itself
  is known to work

And for the customisation work, all run live against Notepad in the same way:

- **multi-word trigger** — `see you soon ` → `See you soon! `, while `soon ` alone
  stays inert
- **deferral** — with both `ty` and `ty so much` in the list, `ty ` stays `ty `,
  and `ty so much ` → `thank you so very much `
- **instant trigger** — `-->` → `→` with no boundary key typed at all
- instant still respects the word start — `a-->` stays `a-->`
- **a trigger ending in a boundary character** — `(c)` → `©`, the case that was
  impossible before
- **anywhere trigger fires mid-word** — `atm2` → `a™`
- **a switched-off entry does not fire** — `off1 ` stays `off1 `
- **per-entry Verbatim** beats the global setting — `VB ` → `as stored `
- **per-entry Smart** beats it the other way — `SC ` → `SMART ONE `

The editor was also rendered with a ruled entry selected
(`shots\list-window-rules.png`), which is what proves the rule controls read an
entry's rules back out rather than merely showing their defaults.

Plus: both WPF views load and render (`shots\list-window.png`,
`shots\settings-view.png`), and the first-run migration offer appears, answers
cleanly, copies nothing on "No", and leaves the old app's CSV **byte-for-byte
identical** (SHA-256 checked before and after, modification time included).

### Two bugs the running found

1. **`MapVirtualKeyEx` did not exist.** `LibraryImport` generates its import with
   `ExactSpelling`, so unlike the old `DllImport` with `CharSet.Auto` it never adds
   the `W` suffix — and there is no unsuffixed export. Every keystroke threw
   `EntryPointNotFoundException` inside the hook, which the callback swallowed by
   design, so *nothing expanded and nothing was reported*. Fixed by naming
   `MapVirtualKeyExW`. `tests\NativeEntryPoints.cs` now prelinks every P/Invoke so
   this whole class of mistake is caught in a second without a keyboard.

2. **The plist importer rejected real macOS exports.** It used
   `DtdProcessing.Prohibit`, and a genuine export opens with Apple's `<!DOCTYPE
   plist PUBLIC …>` line. The original app had the same bug; its test fixture had
   no DOCTYPE, so nothing caught it. Now `DtdProcessing.Ignore`, which skips the
   declaration without processing it — no entity expansion, no network fetch — and
   the export round-trip is covered by a check.

### Deliberate differences from the original

- **`DebugLogKeys` is now `Diagnostics`, and logs counts only** — physical vs.
  injected-by-others vs. our own — never virtual key codes. The original recorded
  each key code to `log.txt`, which is a keystroke log in all but name, and Islet's
  log is something users paste into bug reports.
- `SendMessageTimeout` with `SMTO_ABORTIFHUNG` replaces `SendMessage` in the
  password-field check, so an application that has stopped pumping cannot stall the
  hook thread long enough for Windows to tear the hook down.
- Case-insensitive trigger lookup uses an `OrdinalIgnoreCase` dictionary rather
  than a hand-lowercased key.
- `StartAtLogin` was dropped — the Islet host owns that.

### Not verified

- **Physical keystrokes.** Windows flags everything `SendInput` produces as
  injected and there is no public way around it, so the driver's typing is always
  synthetic. The cases above therefore ran with `IgnoreSyntheticInput` turned off,
  and the only untested difference on the real path is that one flag. **Worth 30
  seconds of your own typing to confirm.**
- Password-field suppression, elevated-window detection, the global per-application
  exclusion lists, and the keystroke-injection fallback — all ported unchanged, none
  exercised live.
- **Per-entry Only in / Never in.** The scope logic itself is covered headlessly
  in both directions, including the unknown-app case and a scoped-out entry
  letting a shorter one win, but it was not driven against two real applications.
  Notepad is the only window the harness brings up.
- Binary `.plist` import is still unsupported, and still says so with the
  `plutil -convert xml1` instruction.
- Import and export were exercised through their code paths by the checks, not by
  clicking through the file dialogs.

### Housekeeping

Where things stand on disk:

| Path | State |
|---|---|
| `%APPDATA%\Islet\replacements.csv` | your 49 entries, live |
| `%APPDATA%\Islet\settings.json` | `text-replace: true` |
| `%APPDATA%\Islet\text-replace-settings.json` | **absent** — the module is on its defaults, so `IgnoreSyntheticInput` is on |
| `%APPDATA%\TextReplacements\` | untouched, byte-for-byte, still a complete backup |
| the old app’s own project folder | untouched; no file in it was modified at any point |

The guard that makes dictated text not fire triggers is **on**, which is the
default. It was turned off twice to let the test driver's injected keystrokes be
seen, and restored both times by deleting the settings file so the defaults apply.

Test data used during the live runs was removed afterwards; the only entry ever
added to your real list was `isletcheck`, added for the two external checks and
removed immediately. The list's SHA-256 matches the old app's file exactly.

`%APPDATA%\Islet\log.txt` was truncated several times while debugging; it is
shared with the other modules and self-rotating. Islet was stopped and restarted
a few times — it holds its own DLLs open, so a build cannot refresh them while it
runs.

A copy of the removed `TextReplacements.lnk` is in this session's scratch folder,
but scratch is cleared periodically — if you want the standalone back at login,
use its own settings screen rather than relying on that copy.

## Placeholders

A list of fixed strings only goes so far. The signature that should carry today's
date, the reply that should quote what you just copied, the template you always
have to click back into the middle of — none of those are fixed strings. Espanso
and TextExpander both do this, and without it the feature is half a feature.

| Placeholder | Gives you |
|---|---|
| `{date}` | today, in your short date format |
| `{date:ddd d MMM}` | today, in a format you choose |
| `{date+1}` / `{date-7}` | a day offset, with or without a format |
| `{time}` / `{time:HH:mm}` | the time now |
| `{clipboard}` | whatever is on the clipboard |
| `{cursor}` | where the caret ends up |
| `{{` | a literal `{` |

An unknown placeholder is **left exactly as written**. Deleting it would quietly
eat text you meant to keep, and seeing `{databse}` in the output tells you what
went wrong far faster than its absence would. Braces that are not placeholders
survive untouched, so a snippet of JSON or code still works.

### Where this happens, and why it has to be there

Resolution runs in `TextInjector.Run`, on the injector's own STA thread, not in
the engine on the hook thread. Two reasons, both forced:

- The clipboard can only be read from an STA thread.
- It has to be read **before** the paste overwrites it. The expansion itself goes
  in via the clipboard, so by the time the text is being inserted, `{clipboard}`
  would return the expansion rather than what the user copied.

`{cursor}` is Left-arrow taps after the text lands, paced the same way the
backspaces are and for the same reason — a burst gets dropped. If the trigger
ended with Return or Tab, `{cursor}` is ignored and says so in the log: moving the
caret into the middle of the text and then pressing Return is never what anyone
meant.

The clipboard's contents are never written to the log. People keep passwords and
account numbers there.

## A harness that deleted the user's files

Worth recording, because the lesson generalises well beyond this module.

The live harness clears Notepad before each case with **Ctrl+A, Delete**. It
confirmed Notepad was in the foreground once, at startup, and never again.

Mid-run, a Windows "Location is not available" dialog took the foreground. Every
clear after that went to whatever window was in front — including File Explorer
showing the user's profile folder. Twenty-three items went to the Recycle Bin:
`Desktop`, `Downloads`, `Pictures`, `Music`, `.claude.json` and more. All were
recovered, and the deletion of `Desktop` is what produced the dialog that caused
the rest of the cascade.

`SendInput` has no idea who is listening. **Re-check the foreground window
immediately before every destructive keystroke, not once at startup**, and abort
rather than continue — `TargetIsFocused()` and `TargetLost()` in
`harness\Program.cs`. The tell in the results file was a case whose "got" value
was the text of a Windows dialog rather than Notepad's contents.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
