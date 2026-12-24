# Window layouts

Saves where all your windows are under a name, and puts them back. Opens a set of apps,
files, folders and web addresses together.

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

Three, plus one for each saved layout and each set, all on the Shortcuts page under "Window
layouts". None has a key until you assign one, so nothing here needs checking against
`ShadowedShortcuts`; the registry checks the key you choose.

| Id | |
|---|---|
| `layouts.save` | Save the windows to the quick layout. Always the one called "Quick layout", so a key pressed by mistake cannot replace a layout you named. |
| `layouts.restore` | Restore the layout used last |
| `layouts.undo` | Undo the last layout change |
| `layouts.restore.<id>` | Restore one layout. The id survives a rename. |
| `layouts.open.<id>` | Open one set |

## Opening things together

A set is a name and an ordered list, written by hand on the same page: "Work" is the
mail, a folder and two web pages. It is in this module and not one of its own because it
is the other half of a layout. A set can finish by restoring one, and they share the
page, the undo and the shortcuts.

**Opening a set** goes down the list one item at a time. What is open is left alone; the
rest is started, and given up to 8 seconds to show a window before the next. With less
than 2 GB of memory free the wait is up to 20 seconds, with a 3 second pause after it.
It does not give up for lack of memory, but there is a Stop button. Then, if a layout
was chosen, it is restored, and windows still on their way are waited for. The layout
starts nothing itself, whatever "Start programs that are not open" says: the set is the
list of what to open.

| Item | Counts as open when |
|---|---|
| App | It has a window, by the id Windows groups it under or by its program. A web app is not the browser, though they share one. |
| Folder | File Explorer has it open, in any window or tab |
| File | A window's title names it. Programs do not say otherwise which files they have. A program (`.exe`) is matched by its path. |
| Web address | Never. Islet cannot see which pages a browser has, so it opens every time. |

Every result is said by name: what could not be opened and why, what was, what was open
already, and what was started but has shown no window. An item that fails, throws or
hangs (20 seconds) is reported, and the next has its turn. A notification has room for
255 letters, so failures come first and the whole answer stays on the page.

### What it will not do

- **Start anything as administrator.** The program's manifest, its "Run as
  administrator" box and that of its Start menu shortcut are read first. One that would
  ask is named and left alone.
- **Pass arguments.** An item has nowhere to put any. An app's own Start menu entry may
  have some; those are on this computer and not in the list.
- **Start an app by a path from the list.** An app is an id, and is started only if this
  computer's Start menu has that id at that moment.
- **Open scripts, installers or shortcuts**, or a program from a network share. A
  shortcut can hide what it opens. Choosing one adds what it points to.
- **Open any address but http and https**, or one with a user name in it.
- **Open anything by being loaded.** Reading the file, restoring a backup, drawing the
  page and listing commands start nothing and look nothing up on disk or a share.
  There is no "at sign-in" here; the At sign-in page is for that.

### Lists from somewhere else

A set that came in a backup, or was changed in the file by anything but the page, does
not open. The page shows each item's real path, address or app id, never only the name
the file gives it, with a button that says the list is right. Until then a shortcut or
the palette leads to the page.

A set that has been looked at is remembered by a keyed hash (HMAC-SHA256) of its items
in order, so any change to the list needs another look. The key is encrypted by Windows
for this account on this computer, and neither it nor the hashes go into a backup, so a
file cannot arrive already approved. This protects against files, not against a program
already running as you, which could start things itself.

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

Off: one object. On, with nothing saved: a check for two files and three entries on the
Shortcuts page. No window, timer, thread or hook.

Opening a set reads the Start menu's list (about 0.3 seconds for 130 apps, when the set has
an app in it) and looks for windows four times a second until it is done.

With "follow monitors" on: three window-event hooks and a one-shot timer that runs only
after one of them has fired. There is no polling. Listing the windows took about 1 ms on
the machine it was written on, with three open, and 108 ms the first time.

The work happens off the UI thread, one job at a time.

## Limits

- Only the virtual desktop in front is saved or restored. To Windows, windows on the
  others look the same as closed Store apps.
- A started program opens empty, and some place their own window late. Islet looks for
  the window for up to 20 seconds.
- An app that is open only on another virtual desktop counts as not open, and is started.
- A console program shows its window through Windows Terminal, so it never counts as open.
- A program can also ask for administrator in ways that cannot be read beforehand. Then
  Windows puts its own question, and "No" is reported.
- The same window class is required, so a program that changes its window class in an
  update has to be saved again.

## The files

`layouts.json` in Islet's data folder. If it cannot be read it is renamed to
`layouts.json.unreadable`, not overwritten. Starting programs from it is limited to
`.exe` files on a lettered drive and packaged apps by id: no shares, scripts or documents.

`app-sets.json` holds the sets, and is treated the same way. Paths inside your own folder
are kept as `%USERPROFILE%\…`, so they still work under another account name.

## Checks

`run-checks.ps1` is headless: about 450 checks over plain data, on monitors the machine
does not have and with pretend programs. CI runs it.

`run-live-checks.ps1` moves real windows, and only ones it opened. The module is given a
desktop that can see the harness's own processes and nothing else. Run it by hand. For
sets it uses the real launcher on two copies of itself under other names: both start, one
is closed and only that one starts again, a program that asks for administrator and a
missing file are named, and the windows land where the layout has them.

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
- **A window that is really elevated**, and starting a missing program from a layout.
- **A set opening a real app, a document, a folder or a web page.** What Windows is asked
  for in each case is checked; that Outlook, File Explorer or a browser then does it is
  not, nor whether each is recognised as open afterwards.
- **The file and folder dialogs**, which the checks answer in place of.
- **The keyboard and a screen reader on the page itself.** The names, the tab stops and
  the buttons are checked without a window; nobody has yet used it with NVDA.

## Registering it

Done, except for what sets add.

**`src/Islet.Core/DataFiles.cs`**, in `InBackup` after `layouts.json`. Without it the
backup checks fail, because the module uses a name that nobody has classified:

```csharp
        Keep("app-sets.json", "Sets of apps to open together") with
        {
            // Which sets somebody has looked through on this computer, and the key that
            // vouches for it. A restored set waits to be looked at again.
            StaysHere = ["seen", "seenKey"],
        },
```

**`src/Islet.App/MainWindow.xaml.cs`**, `KeywordsFor`:

```csharp
        "layouts" => "windows arrange arrangement position restore save workspace monitor dock open start launch apps together set",
```

`ShowBalloonTip` in `TrayIcon.cs` needs nothing: what a set has to say is already cut to
what a notification can show.

What was needed before:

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

`LayoutsCommands.cs` offers these itself. Listing reads memory, not the desktop.

| Title | Id |
|---|---|
| Open *set* (says how many items, never which) | `layouts.open.<id>` |
| Stop opening *set* (while it is being opened) | `layouts.open-stop` |
| Restore *layout* | `layouts.restore.<id>` |
| Save where the windows are | `layouts.save` |
| *`UndoText`* (when there is something to undo) | `layouts.undo` |

For a set that nobody has looked through, "Open" goes to the page and opens nothing.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
