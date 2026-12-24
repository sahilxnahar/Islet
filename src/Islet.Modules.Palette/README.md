# Command palette

A search box over the machine and over Islet. Press the shortcut — `Ctrl+Alt+P`
by default — type a few letters, press Enter.

No command here is a feature of its own. Each drives something Islet already
does, and that is the point: a palette earns its place by collecting what exists.
The one thing it adds is [answers](#answers) to sums, conversions, dates and time
zones. Its own commands drive `QuickActions`, `Ports`
and `KeepAwake` in the core; the rest come from the modules that are switched on.

Off by default (`EnabledByDefault => false`). It takes a global shortcut, and a
shortcut taken on a first run is a shortcut stolen from whatever the user
already had on it.

## What it can do by itself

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

## Answers

Type a sum and the answer is the first result. Enter copies it.

| Typed | Answer |
| --- | --- |
| `12*(3+4)`, `2^10`, `sqrt 2`, `17 mod 5`, `5 squared` | 84, 1,024, 1.4142135624, 2, 25 |
| `15% of 2400`, `2400 + 18%`, `20% off 1500`, `30 as % of 120` | 360, 2,832, 1,200, 25% |
| `5 ft 7 in in cm`, `72 f to c`, `1200 sq ft in sq m`, `how many days in 3 weeks` | 170.18 cm, 22.2222 °C, 111.4836 m², 21 days |
| `days until 15 march`, `weeks since 1 jan`, `3 weeks from today`, `15 march + 45 days`, `in 90 minutes`, `what day is 15 march 2027` | |
| `5pm london in india`, `9am new york to tokyo on 15 july`, `time in tokyo` | 10:30 PM (9:30 PM in summer), ... |
| `password`, `password 32`, `uuid` | |

The line under the answer says how the question was read, that the number is
rounded when it is, and anything decided on the way.

**An ordinary search is never taken for one.** Every character has to make sense and
something has to be worked out, so `7zip`, `port 3000`, `brightness 50`, `50%`,
`1920x1080`, a version, an IP address, a date and a bare number all do what they did
before. A bare number is still about ports. A half-typed sum is nothing yet, except
that a bracket not closed is closed for you.

### What was decided

- **Exact.** Numbers are fractions, not doubles, so `0.1+0.2` is 0.3 and `1/3*3` is 1.
  Roots that do not come out even, and anything over about 300 digits, are doubles.
  About ten decimal places are shown, and it says so when that rounded something off.
- **Per cent the way a shop means it.** `2400 + 18%` adds 18% of 2400. `10 % 3` is
  nothing, because it could be a remainder; type `mod`.
- **Commas.** `1,20,000` and `120,000` are both read in any region. The decimal mark,
  and the grouping of the answer, are the Windows region's. In a comma region `1,5` is
  one and a half, and so is `1.5`, but `1.500` is fifteen hundred wherever the full
  stop groups. In a full-stop region `1,5` is nothing rather than a guess.
- **A gigabyte is 1000 megabytes**, as on the box a disk comes in. Windows counts in
  1024s and calls it the same, so the line underneath gives that figure too. `gib` and
  `mib` are always 1024s.
- **Gallons, pints, cups and spoons are American** unless it says `uk`. A plain `ton`
  is a metric tonne. A year is 365 days and a month a twelfth of it. Each says so.
- **`15 march` with no year** is the next one, or the last one after `since`. `3/4`
  goes by the region's order. Month and day names are English.
- **Time zone rules are Windows' own**, applied to the day asked about. A time the
  clocks skip is refused, one that comes twice says so, and a country with several
  zones asks for a city. `5pm in london` starts from the time here, and says what it
  would be the other way round.
- **The password is never shown.** It is made when Enter is pressed, from the
  cryptographic source, and is not logged or kept. The copy carries the marks that
  Islet's clipboard history, Windows' own and its cloud copy, and Ditto go by. A
  program that ignores them can still read the clipboard.
- **What is copied** is the number alone, without grouping or unit: `43560` for
  43,560 ft². An answer is not added to the recently used commands.
- **No currencies.** That needs live rates, and Islet makes no network calls for this.

All of it is in `Answers\`; `Answering.For` is the way in, and takes the region, the
time and the time zone as arguments, so the checks can be anywhere at any time.
Anything over 200 characters is not looked at.

## What the modules add

Only while the module is on. Titles say what will happen now, so "Pause the focus
block" replaces "Start a focus block" while one runs.

| Module | Commands | Asks first |
| --- | --- | --- |
| Pomodoro | start, pause or carry on; skip; stop | skipping a focus block, stopping |
| Mixer | show or hide the volume mixer | |
| Audio | mute or unmute every microphone; switch to the best speakers on your list, when there is a list | |
| Convert | convert a file | |
| Clipboard | show the history; forget it | forgetting |
| Shelf | show the shelf; show the scratchpad; empty the shelf | emptying |
| Quick panel | show or hide it | |
| Radial menu | show it | |
| Watch | watch part of a window; stop, or watch the same one again | |
| Snap | the sixteen positions, the window switcher, and tab groups when those are on | |
| Display | brightness at 100, 75, 50 and 25%; dim every screen | |
| Camera | show or hide the preview | |
| Bluetooth | keep or drop devices on sleep; opens its page when none is chosen | |
| Upkeep | see what is using the disk (opens its page, deletes nothing) | |
| Text replacements | edit the list | |
| Input | lock the keyboard to clean the screen | yes |
| Tray tidy | show the hidden icons | |
| Wallpaper | next wallpaper, when a folder is chosen | |

And for every module, once the app has connected the palette (below): **Open
_name_**, and **Turn _name_ on** or **off**. Turning the palette itself off asks.

## Adding commands to a module

Implement `IOffersCommands` from `src/Islet.Core/ModuleCommands.cs`. The module
does not reference the palette, and nothing has to be registered.

```csharp
public sealed partial class MixerModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        yield return new ModuleCommand
        {
            Id = "mixer.toggle",               // stable, starts with the module's id
            Title = "Show the volume mixer",   // what will happen, true right now
            Keywords = "sound per app",
            OpensWindow = true,                // the palette gets out of the way first
            Run = _ => { Toggle(); return null; },   // or a sentence for the footer
        };
    }
}
```

- **It is asked each time the palette opens, on the UI thread**, and the answer is
  dropped when the palette closes. Read fields; leave anything slow to `Run`. A
  module that takes over 25 ms is named in the log.
- **Set `Confirm` for whatever cannot simply be done again to undo it.**
- **Never put what somebody copied, typed or saved in a title or subtitle.** Say
  how many clipboard entries there are, not what they are.
- `ModuleCommandContext.WindowInFront` is the window they were working in. By the
  time a command runs, the window in front is the palette.
- A module that throws loses its own commands and gets a line in the log. The
  palette opens regardless.

## Connecting it to the app

Module commands, pages and on/off switches need the list of modules, which only
`Islet.App` has. Until this is added the palette offers its own commands only. In
`src/Islet.App/App.xaml.cs`, after the last `_host.Register(...)`:

```csharp
// The palette offers what every other module can do, and opens their pages.
_host.Modules.OfType<PaletteModule>().First().Connect(new PaletteHost(
    _host,
    page => ShowSettings(page),
    (module, on) =>
    {
        _settings.SetModuleEnabled(module.Id, on);
        _settings.Save();
    })
{
    Pages = ["Home", "Shortcuts", "Settings"],
});
```

`PaletteHost` starts and stops modules through `ModuleHost` itself, then reports
what really happened, so a module that failed to start is saved as off. Pages are
opened by title, and a module's page has the module's `Name` for its title.

## How it behaves

- **Subsequence matching.** `shf` finds "Show hidden files". Every letter must
  appear in order; letters at the start of a word, letters typed in a row, and
  shorter names all score higher. Keywords match too, a little lower than the
  name, so the dark theme is also under "night" and ports are under "listening".
  Several words may come in any order.
- **What does something comes first.** A module's page ranks below its actions and
  its on/off switch below both, so "pomodoro" starts a focus block, and "open
  pomodoro" or "turn pomodoro" gets the others. All of it is in `Ranking.cs`,
  which touches no window.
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
  "shortcut": "Ctrl+Alt+P",
  "maxResults": 9,
  "confirmRiskyCommands": true,
  "recent": ["keep-awake", "hidden-files"]
}
```

`PaletteModule` implements `IConfigurableModule`. Its page has a shortcut field
that records rather than reads — click it and press the combination — plus the
confirmation switch, how many results to show, and a way to forget the recent
list.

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

- `default(HotKeyResult).Ok` used to be **true**, because `HotKeyOutcome.Registered`
  was zero. Zero is now `NotAttempted`, so a result nobody has filled in no longer
  reads as a success.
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

When the palette was first written, with synthesised key presses that Windows
routes through the hot key exactly as it routes a person's, and `Ctrl+Space` as the
shortcut it had then:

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

## Checks

`run-checks.ps1` builds and runs `tests\`, which needs no desktop: ranking, a module
that throws, one that is off, confirmations, private text kept out of titles, and
the switches, and what is and is not an answer, with some two hundred checks on things
that must not get one. 704 checks. Nothing they do goes near the real clipboard.

`harness\` is a runnable program, not in `Islet.slnx`.

```
dotnet build src\Islet.Modules.Palette\harness\Islet.Modules.Palette.Harness.csproj -c Release
src\Islet.Modules.Palette\harness\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Palette.Harness.exe
```

- **With nothing**, it proves the shortcut states against a real Windows: a second
  `HotKeys` really claims the combination, the module really fails to get it, and
  off, blocked and live must never read the same on the page. 17 checks.
- **`--run`** opens the real palette with eighteen real modules behind it and runs
  commands through it: a focus block started and stopped, the mixer, quick panel
  and converter opened, Convert switched off and on, a window of the harness's own
  snapped. 46 checks with the 17. `--pictures <folder>` saves what it drew.
- **`--time`** prints the numbers below.

It synthesises no input, and drops real keys and clicks sent to its own windows, so
somebody typing when the palette appears cannot run a command. Its data folder is a
throwaway one, and it stops if that did not take. It tests on
`Ctrl+Alt+Shift+F24`, because a running Islet already holds the real shortcut and
the harness could not tell "somebody else has it" from "we have it".

## How fast

`--time`, two runs each, taken in turn on a laptop in use, software rendering.
"Before" is the palette with only its own commands; "after" has eighteen modules.

| | Before | After |
| --- | --- | --- |
| Shortcut to visible window, median | 140, 131 ms | 19, 44 ms |
| ... 95th percentile | 201, 177 ms | 25, 80 ms |
| ... first time in a session | 973, 493 ms | 295, 702 ms |
| Keystroke to laid-out list, median | 6.1, 5.1 ms | 5.0, 6.3 ms |
| ... 95th percentile | 100, 88 ms | 69, 76 ms |

Opening is faster although there is more to list, because the TCP table, about
100 ms by itself, is now read when somebody asks about a port and not before. The
first open is mostly WPF starting, and varies too much from run to run to compare.
The slow keystrokes are the ones that bring many new rows on screen at once.

Looking for an answer adds 0.006 ms to a keystroke at the median and 0.1 ms at the
99th percentile, measured by `run-checks.ps1` over 2,820 of them. The first one after
Islet starts costs more, 59 ms in a fresh process, because everything it needs is
loaded then. Opening the palette reads the time zone again, 0.3 ms, so that a laptop
that has travelled is right about where it is.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
