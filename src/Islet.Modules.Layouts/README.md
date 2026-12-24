# Window layouts

Saves where all your windows are under a name, and puts them back.

A layout holds, for each ordinary window: its program, its position and size, whether
it is normal, maximised or minimised, and which monitor it was on. Restoring a layout
moves the windows that are open now. It can also start the programs that are missing,
and it can put windows back by itself when a set of monitors returns. Both are off
until you switch them on, and so is the module.

## What it does

| | |
|---|---|
| Save | Under a name. A name already in use is replaced, and that can be undone. |
| Restore | Open windows go to their places and come to the front in their saved order. The keyboard stays with the window that had it. |
| Undo | Takes back the last save, restore, rename or delete. Undoing a restore puts windows back where they were a moment before. It does not close programs the restore started. |
| Start missing programs | Off. Starts each missing program once, empty. It does not know which files or pages were open. |
| Follow monitors | Off. See below. |

The settings page does all of it from the keyboard. Every button names its layout, so
a screen reader says "Restore Work" and not "Restore" four times over.

### Shortcuts

Three, plus one for each saved layout, all on the Shortcuts page under "Window
layouts". None has a key until you assign one, so nothing here needs checking against
`ShadowedShortcuts`; the registry checks the key you choose.

| Id | |
|---|---|
| `layouts.save` | Save the windows to the quick layout. Always the one called "Quick layout", so a key pressed by mistake cannot replace a layout you named. |
| `layouts.restore` | Restore the layout used last |
| `layouts.undo` | Undo the last layout change |
| `layouts.restore.<id>` | Restore one layout. The id survives a rename. |

## Window titles

**Titles are not stored.** They hold document names, web pages and the names of people
you are writing to.

Something from the title is needed, though. Two File Explorer windows are the same
program with the same kind of window, and once Explorer has been closed and opened
again only the title says which folder belongs on the left. So a layout keeps sixteen
bits of an HMAC-SHA256 of the title, with a random salt for each layout.

- The title cannot be read back: one in 65,536 of all possible titles gives the same
  number.
- Somebody who has the file and already suspects a particular title could test that
  guess, and would be wrong once in 65,536 times. That is the limit of what it protects.
- Program paths are stored in full, because restoring needs them. They include your
  Windows account name when a program is installed under it.

The log gets counts, never titles or program names.

## How a window is recognised

In three passes, each over what the last one left, and no window is used twice:

1. **The very same window**, still open: handle, process and the moment the process
   started all agree. A handle alone is not trusted, because Windows reuses them.
2. **The same title**, by its mark, among windows of the same program and kind.
3. **The nearest** remaining window of the same program and kind.

Version numbers in a program's path are ignored, so a Store app or a self-updating
program is still found after an update. Older Store apps all share one host program and
are told apart by application id. The parts of WPF, Windows Forms and MFC class names
that change on every run are ignored too.

## Where a window goes

Everything is in physical pixels, and worked out on the visible part of the window. A
window's rectangle reaches about 8 pixels past what you see, so one flush with the left
of the screen starts at -8. Treating that as "off the screen" is how windows creep.

- **Same monitor, unchanged:** back to the pixel.
- **Changed resolution, scaling or monitor:** a tiled window (touching at least two
  edges of the work area) keeps its share of the screen, so a left half stays a left
  half. Any other keeps the size it appears to be, and its position between the edges.
- **Absent monitor:** by the monitor's id, then the same model on another port, then
  a connected monitor that nothing else has claimed, then the primary.
- **Never off the screen:** a window moved to another monitor ends inside its work area.
  One that refuses to be that small is kept at its own size with its title bar in
  reach. On an unchanged monitor a window you keep half off the edge goes back there,
  unless its title bar would be out of reach.

### Windows Islet cannot move

Windows does not let a program move a window of one running as administrator. Islet
does not ask for administrator, so those windows stay where they are and Islet names
them: on the page, or in a notification when a shortcut or a monitor started it. A
program that is not responding is named in the same way and not waited for.

## Following the monitors

By the time Windows says a monitor has gone, it has already moved that monitor's
windows. So the arrangement is recorded beforehand: five seconds after a window is
moved, minimised or brought to the front. At the first sign of a display change
recording stops. When the displays have been quiet for two seconds, the arrangement for
the new set of monitors is put back, if there is one, and recording starts again.

- Twelve sets are remembered. Switching the option off forgets them all.
- Nothing is recorded or moved while the computer is locked.
- A new resolution on the same monitors moves nothing. The old one returning does.
- A window moved by the keyboard (Win+Left) or by another program is recorded with the
  next change of window. Windows offers no quiet way to be told at once.
- Windows 11 has an option of its own, in Settings, System, Display, Multiple displays:
  "Remember window locations based on monitor connection". The two can both be on.

## What it costs

Off: one object. On, with nothing saved: one check for a file and three entries on the
Shortcuts page. No window, timer, thread or hook.

With "follow monitors" on: three window-event hooks and a one-shot timer that runs only
after one of them has fired. There is no polling. Listing the windows took about 1 ms on
the machine it was written on, with three open, and 108 ms the first time.

The work happens off the UI thread, one job at a time.

## Limits

- Only the virtual desktop in front is saved or restored. To Windows, windows on the
  others look the same as closed Store apps.
- A started program opens empty, and some place their own window late. Islet looks for
  the window for up to 20 seconds.
- The same window class is required, so a program that changes its window class in an
  update has to be saved again.

## The file

`layouts.json` in Islet's data folder. If it cannot be read it is renamed to
`layouts.json.unreadable`, not overwritten. Starting programs from it is limited to
`.exe` files on a lettered drive and packaged apps by id: no shares, scripts or documents.

## Checks

`run-checks.ps1` is headless: 180-odd checks over plain data, on monitors the machine
does not have. CI runs it.

`run-live-checks.ps1` moves real windows, and only ones it opened. The module is given a
desktop that can see the harness's own processes and nothing else. Run it by hand.

Checked on a real desktop, one 1920x1080 display at 125%: normal, snapped, maximised,
minimised and fixed-size windows going back to the pixel, the same after five more
rounds, stacking order, undo, two windows of one program closed and opened again, a
window saved on an absent 200% monitor, a window that refuses to shrink, and one that
is not responding. The administrator case is checked with a low-integrity copy of the
harness trying to move an ordinary window, which Windows refuses by the same rule
(error 5).

**Not checked on real hardware:**

- **A monitor being unplugged and plugged back in, docking, or waking from sleep.** The
  decisions are covered by the headless checks with invented monitors and times. The
  real messages from Windows, and how Windows 11's own option behaves alongside this,
  are not.
- **A window crossing between monitors with different scaling.** The arithmetic is
  covered. The second move that corrects for a window resizing itself on arrival is not.
- **A task bar or Islet's menu bar at the top or left of the screen** together with
  maximised and minimised windows, whose stored position is offset by the bar.
- **A window that is really elevated**, and starting a missing program for real.
- **The keyboard and a screen reader on the page itself.** The names, the tab stops and
  the buttons are checked without a window; nobody has yet used it with NVDA.

## Registering it

**`Islet.slnx`**

```xml
    <Project Path="src/Islet.Modules.Layouts/Islet.Modules.Layouts.csproj" />
```

**`src/Islet.App/Islet.App.csproj`**

```xml
    <ProjectReference Include="..\Islet.Modules.Layouts\Islet.Modules.Layouts.csproj" />
```

**`src/Islet.App/App.xaml.cs`**, with the other usings:

```csharp
using Islet.Modules.Layouts;
```

and after `SnapModule`:

```csharp
        // Saved arrangements of windows. Off by default, like Snap, because it moves them.
        _host.Register(new LayoutsModule());
```

**`src/Islet.App/TrayIcon.cs`**, so that it can say something when its page is closed.
Without this a window that could not be moved after a shortcut is only noted in the log.
In the constructor, beside `AlertNotifier.Attach(ShowAlert);`:

```csharp
        LayoutNotifier.Attach((title, message) =>
        {
            _onBalloonClick = null;
            _icon.ShowBalloonTip(10_000, title, message, ToolTipIcon.Info);
        });
```

and in `Dispose`, beside `AlertNotifier.Attach(null);`:

```csharp
        LayoutNotifier.Attach(null);
```

with `using Islet.Modules.Layouts;` at the top. It is always called on the UI thread.

**`src/Islet.App/MainWindow.xaml.cs`**, in `GlyphFor` and `KeywordsFor` (`GroupOf`
already has it):

```csharp
        "layouts" => "\uE737",
```

```csharp
        "layouts" => "windows arrange arrangement position restore save workspace monitor dock",
```

## For the command palette

Everything is public on `LayoutsModule`, on the UI thread, and returns a sentence to
show. Listing reads memory, not the desktop.

| Title | Id | Call |
|---|---|---|
| Restore *name* (one per layout; `Detail` is a ready subtitle) | `layouts.restore.<id>` | `foreach (var l in module.Layouts)` then `RestoreAsync(l.Id)` |
| Restore the layout used last (when there is one) | `layouts.restore` | `RestoreLastAsync()` |
| Save the windows to the quick layout | `layouts.save` | `SaveAsync("Quick layout")` |
| *`UndoText`* (when it is not null) | `layouts.undo` | `UndoAsync()` |
| Window layouts settings | `layouts.settings` | open the page "Window layouts" |

Close the palette before saving, and start the work without waiting for the returned
task: a restore can take seconds when it starts programs. Suggested keywords: windows
arrange arrangement position restore workspace monitor dock.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
