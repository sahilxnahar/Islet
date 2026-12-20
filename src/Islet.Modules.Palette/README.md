# Command palette

A search box over the machine. Press the shortcut — `Ctrl+Space` by default —
type a few letters, press Enter.

Nothing here is a feature of its own. Every command drives something
`Islet.Core` already does, and that is the point: a palette earns its place by
collecting what exists, not by adding to it. Three complete helpers in the core
had no caller before this module — `QuickActions`, `Ports` and `KeepAwake` —
and the palette is now the way in to all three.

Off by default (`EnabledByDefault => false`). It takes a global shortcut, and a
shortcut taken on a first run is a shortcut stolen from whatever the user
already had on it.

## What it can do

| Command | Drives |
| --- | --- |
| Switch to the light / dark theme | `QuickActions.SetDarkMode` |
| Show / hide the desktop icons | `QuickActions.ToggleDesktopIcons` |
| Show / hide hidden files | `QuickActions.SetHiddenFilesShown` |
| Show / hide file extensions | `QuickActions.SetFileExtensionsShown` |
| Hide the taskbar automatically, or stop it | `QuickActions.SetTaskbarAutoHide` |
| Keep this PC awake — now, for 30 minutes, or for 2 hours | `KeepAwake.On` / `KeepAwake.Off` |
| `port 3000` — what is listening, and stop it | `Ports.Listening` / `Ports.Free` |
| Lock the screen, sleep | `QuickActions.LockScreen` / `Sleep` |
| Empty the Recycle Bin, with its size | `QuickActions.RecycleBinSize` / `EmptyRecycleBin` |
| Display, sound, Bluetooth, apps, startup, update, power pages | `QuickActions.OpenSettingsPage` |
| Open Islet's folder | `Log.Directory` |

The toggles read the machine each time the palette opens, so the wording is
always the thing that will happen rather than the thing that is already true.

### Ports

Typing a number, or anything starting with `port` or `:`, reads the TCP table
live and turns each listener into its own row:

```
port 3000   →   Port 3000 — node
                pid 24180, listening on 0.0.0.0. Enter stops it.
```

Enter asks first, then calls `Ports.Free`, which closes the process politely
before resorting to a kill. If nothing holds the port, the palette says so
rather than showing an empty list — "port 3000 is free" is the answer somebody
asking that question wants.

## How it behaves

- **Subsequence matching.** `shf` finds "Show hidden files". Every letter must
  appear in order; letters at the start of a word, letters typed in a row, and
  shorter names all score higher. Keywords match too, a little lower than the
  name, so the dark theme is also under "night" and ports are under "listening".
- **Recently used float up.** With an empty box the list is ordered by what you
  last ran. Kept in the module's own settings file, twenty deep.
- **Up, Down, PageUp, PageDown, Enter, Escape.** Selection clamps at the ends
  rather than wrapping: wrapping means holding Down never tells you that you
  have reached the bottom.
- **Risky commands ask.** Sleeping, emptying the Recycle Bin and stopping the
  process behind a port show the question in the footer; Enter confirms, Escape
  or typing anything backs out. Switch it off in settings if you would rather
  not be asked.
- **Dismissed on Escape or on losing focus.** Clicking elsewhere closes it.
- **Centred on the screen the pointer is on**, not the primary one. On a laptop
  with an external monitor the primary screen is often the one you are not
  looking at.

## Settings

`%APPDATA%\Islet\palette-settings.json`. Nothing was added to
`Islet.Core\Settings.cs`.

```json
{
  "shortcut": "Ctrl+Space",
  "maxResults": 9,
  "confirmRiskyCommands": true,
  "recent": ["keep-awake", "hidden-files"]
}
```

`PaletteModule` implements `IConfigurableModule`. Its page has a shortcut field
that records rather than reads — click it and press the combination — plus the
confirmation switch, how many results to show, and a way to forget the recent
list. As of writing nothing in `Islet.App` calls `CreateSettingsView()`, so the
page renders but is unreachable until `SettingsWindow` asks modules for one.

### Saying whether the shortcut is actually in force

Ask `PaletteModule.ShortcutState`, never `LastShortcutResult`. There are three
answers, not two — `ModuleOff`, `Live`, `Blocked` — because "you switched it
off" and "another program has taken it" need different words, and the page
colours them differently for the same reason.

This is a fixed bug rather than a design note. The page used to read
`LastShortcutResult.Outcome == Registered`, which is the *default* of that
struct: a page opened before the module had ever asked Windows for anything
drew the accent-coloured everything-is-fine line. It is the same defect the
clipboard module had on its own page, and it matters more there than in a log,
because a settings page that cannot say a setting is not in force answers the
question wrongly instead of not at all.

Two things follow for anyone else holding a `HotKeyResult`:

- `default(HotKeyResult).Ok` is **true**. `HotKeyOutcome.Registered` is zero, so
  a result nobody has filled in reads as a success. Set the field from a real
  answer before trusting it, or keep a separate flag as this module now does.
- Ask live, do not capture. The page can be opened before `Start`, and the
  answer changes the moment a new combination is saved.

## Driven from the radial menu

`Islet.Modules.Radial` builds its ring from this module's command list rather
than keeping a second copy, which needs `InternalsVisibleTo` on this assembly —
see `AssemblyInfo.cs`. One list beating two that drift apart is the right call,
and the surface it reaches is small: `Commands.Build()`, and `Run()` on what
comes back.

What that boundary does and does not promise:

- **No palette history crosses it.** `Commands.Build()` takes no arguments, so
  it cannot see the recent-commands list, and nothing outside this module
  references `PaletteSettings` or `PaletteWindow` at all. What a caller gets is
  the state of the machine, not the state of the user.
- **`InternalsVisibleTo` is assembly-wide**, not per-type. It grants more than
  `Commands`; the narrowness above is a fact about the call sites, checked by
  grep, not something the attribute enforces.
- **`PaletteCommand.Confirm` is part of the command, not palette chrome.** A
  non-null value means running it unasked destroys something, ends somebody's
  process or sleeps the machine. Of the commands `Build()` offers, `sleep` and
  `recycle-bin` carry one; the port-killers come from `ForQuery` and so are not
  reachable from the ring at all. A surface that drops `Confirm` is choosing to
  — which the radial menu does, deliberately and in writing.
- **Use `RefillsSearchOnly`, not a list of ids.** Two entries exist only to put
  a query back in the palette's search box and do nothing useful anywhere else.
  They are flagged on the command. Matching `"ports"` and `"ports-all"` by
  string works today and stops being right the moment a third is added.

## Adopting `HotKeys`

`src\Islet.Core\HotKeys.cs` is new in this change and is meant to be the one
place in the process that talks to `RegisterHotKey`. Other modules are
currently doing their own registration inside their own folders; consolidating
onto this is a one-line change each:

```csharp
// Taking a shortcut. The id is a name for the registration, not the shortcut.
var result = HotKeys.Shared.Register("clipboard.open", settings.Shortcut, OnPressed);
if (!result.Ok) ShowTheUser(result.Message);   // never fails silently

// Giving it back, in Stop().
HotKeys.Shared.Unregister("clipboard.open");
```

What it is worth knowing:

- **It owns its own thread.** Windows delivers `WM_HOTKEY` only to the thread
  that registered, and only while that thread pumps messages. Tying that to a
  UI thread breaks twice over: a module that starts before any window exists
  has nowhere to register, and a module whose window closes silently loses its
  shortcut. `HotKeys` keeps a hidden message-only window on a thread of its
  own and lives as long as the process.
- **Callbacks come back where you registered.** The synchronisation context
  current at `Register` is captured and used, so registering from the WPF
  dispatcher means the callback arrives on the dispatcher and may touch
  windows. Registering from somewhere else does not, so marshal by hand if you
  are not sure — `PaletteModule.ApplyShortcut` shows the belt-and-braces form.
- **A clash is reported, not thrown.** `HotKeyResult.Outcome` separates
  `TakenByAnotherApp` from `TakenByIslet`, and the latter names the module
  holding it. "Convert already has Ctrl+Space" is a far more useful thing to
  tell someone than "another program has it".
- **Re-registering an id replaces it.** That is what a settings screen wants
  when somebody changes a shortcut.
- **Shortcuts are text.** `HotKey.TryParse` reads `Ctrl+Shift+Space`,
  `win+alt+F12`, ``Alt+` ``, `Ctrl+,`, `Ctrl++`, `Ctrl+NumPad5` — case and spacing
  are ignored, and Ctrl/Control/Ctl, Win/Windows/Super/Meta, Esc/Escape,
  Enter/Return and PgUp/PageUp are all accepted. `ToString` writes them back in
  Windows' own order, Ctrl then Alt then Shift then Win.
- **`MOD_NOREPEAT` is always set**, so holding the combination fires once.
- **Dispose gives everything back** and stops the thread. The host owns
  `HotKeys.Shared`; a module only unregisters its own ids.

## Verified

Built Release and Debug with zero warnings, then run for real, driven by
synthesised key presses that Windows routes through the hot key exactly as it
routes a person's:

- `Ctrl+Space` opened the palette over a full-screen app, centred, focused.
- Typing `keep aw` narrowed twenty-one commands to the three keep-awake ones.
- Enter ran the top one; `KeepAwake.IsOn` read `true` afterwards and the footer
  said "Keeping this PC awake."
- `port 2` listed ports 27036 (steam), 28385 and 28390 (System) with their pids
  and addresses, matching `Ports.Listening()` exactly.
- Enter on one of those showed "Stop System (pid 4) and free port 28385?" and
  did nothing further — the gate held.
- Escape closed it, leaving nothing on screen and nothing typed into the window
  underneath.
- Registering `Ctrl+Space` twice reported `TakenByIslet` naming `palette.open`;
  registering it from a second service instance reported `TakenByAnotherApp`.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.

## The harness

`harness\` — a runnable program, not in `Islet.slnx`, following the same
arrangement as the clipboard module's.

```
dotnet build src\Islet.Modules.Palette\harness\Islet.Modules.Palette.Harness.csproj -c Release
src\Islet.Modules.Palette\harness\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Palette.Harness.exe
```

Safe to run by reflex: it synthesises no key presses, and it points
`Log.Directory` at a fresh folder under `TEMP` before anything touches it — so
it writes no lines into the log people are sent to read, and cannot overwrite
the user's own `palette-settings.json`. It aborts if that redirection did not
take rather than carrying on into the real folder.

It proves the shortcut states against a real Windows rather than a stub: a
second `HotKeys` instance really claims the combination, the module really
fails to get it, and the assertion is the shape of the bug itself — off,
blocked and live must never read the same on the page.

It tests on `Ctrl+Alt+Shift+F24`, not on the shipped `Ctrl+Space`. The first
version used the real one and three checks failed, correctly: a running Islet
already holds `Ctrl+Space`, so the rival could not take it and the live case
was never exercised at all. A harness that borrows a shortcut the machine is
using cannot tell "somebody else has it" from "we have it".

17 checks, all passing. Clean builds in Debug and Release.
