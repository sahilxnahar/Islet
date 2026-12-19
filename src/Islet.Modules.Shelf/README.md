# Shelf and scratchpad

Two small things Windows has no answer for, in one module (`shelf`).

**The shelf** is somewhere to drop files on their way somewhere else. Moving three
files out of three folders into a fourth means three round trips, or a staging
folder you then forget to delete. Drag them onto the shelf as you find them; drag
them all out together when you know where they belong.

**The scratchpad** is a plain note that is always one keystroke away and saves
itself. One buffer, no formatting, no documents, no file to name, a word count and
nothing else.

They are one module because they are one habit — the places you put something down
for a minute — and because two modules would mean two rows in every list for about
two hundred lines of code each.

---

## Registering it

Four other sessions were editing `Islet.App` while this was written, so nothing
outside `src/Islet.Modules.Shelf/` has been touched. These are the lines to add.

`Islet.slnx`:

```xml
<Project Path="src/Islet.Modules.Shelf/Islet.Modules.Shelf.csproj" />
```

`src/Islet.App/Islet.App.csproj`:

```xml
<ProjectReference Include="..\Islet.Modules.Shelf\Islet.Modules.Shelf.csproj" />
```

`src/Islet.App/App.xaml.cs` — one using and one registration:

```csharp
using Islet.Modules.Shelf;
```

```csharp
_host.Register(new ShelfModule());
```

`src/Islet.App/MainWindow.xaml.cs`, in `GlyphFor`:

```csharp
"shelf" => "\uE74C",   // MoveToFolder — nothing else in the map uses it
```

`src/Islet.App/TrayIcon.cs`, in `Rebuild`, beside the mixer and convert items —
the shelf and the scratchpad are things you open rather than merely switch on, so
they want an action each above the tick list they also appear in:

```csharp
if (_host.Modules.OfType<ShelfModule>().FirstOrDefault() is { } shelf &&
    _host.IsRunning(shelf.Id))
{
    var panel = new ToolStripMenuItem("Shelf…")
    {
        ToolTipText = "Somewhere to drop files on their way somewhere else.",
    };
    panel.Click += (_, _) => shelf.ShowShelf();
    menu.Items.Add(panel);

    var note = new ToolStripMenuItem("Scratchpad…")
    {
        ToolTipText = "A plain note that saves itself.",
    };
    note.Click += (_, _) => shelf.ShowScratchpad();
    menu.Items.Add(note);
}
```

and the `using Islet.Modules.Shelf;` that goes with it.

**Do not add `Bind<ShelfModule>(…)` lines to `RegisterShortcuts`.** This module
registers its own two actions with `ShortcutRegistry` in `Start()`, which is what
`ShortcutRegistry.Add` documents itself for. Binding them again in `App.xaml.cs`
would replace the handler with one that does the same thing, and the defaults
below would be lost. The cost of doing it here is that the two actions are only
listed on the Shortcuts page while the module is running; the host's `Bind<T>`
lists them always. If that matters more than self-containment, move both
`registry.Add` calls out of `ShelfModule.Start` and into `RegisterShortcuts`,
keeping the ids and the defaults.

## The shortcuts

| Action | Id | Default |
| --- | --- | --- |
| Show the shelf | `shelf.show` | **Ctrl+Alt+D** |
| Show the scratchpad | `scratchpad.show` | **Ctrl+Alt+N** |

D for drop, N for note. Pressing the same keys again puts the window away.

`Ctrl+Alt+S` was the obvious first choice for the shelf and it is **already taken
by another program** on the machine this was written on — `RegisterHotKey` refused
it outright. That is the argument for going through `Shortcuts.cs` rather than
calling `RegisterHotKey` directly: the clash is reported on the Shortcuts page as
a shortcut that did not take, and the user can rebind it there, instead of a key
that silently does nothing.

Both of these are against the house habit of shipping with no shortcut at all.
They were asked for, and they are two of the three combinations in this part of
the keyboard that were free here; if a default turns out to collide widely, clear
them and the module is still reachable from the tray.

## Files

```
src/Islet.Modules.Shelf/
  ShelfItem.cs              one path on the shelf; normalising and existence, neither throwing
  ShelfStore.cs             the list and shelf.json — add, remove, clear, load, save
  ShelfRow.cs               a row for the list: the item, an icon, whether it is missing
  ShelfWindow.xaml(.cs)     the panel: drop target and drag source
  FileIcons.cs              the shell's icon for a type, cached, without opening the file
  ScratchpadFile.cs         the atomic read and write
  ScratchpadBuffer.cs       the buffer, the debounce, the word count
  ScratchpadWindow.xaml(.cs)
  ShelfOptions.cs           shelf-settings.json — two switches
  ShelfSettingsView.xaml(.cs)
  ShelfModule.cs            IModule + IConfigurableModule
  AssemblyInfo.cs, README.md, run-checks.ps1
  tests/                    128 checks, console runner, no framework
  harness/                  a standalone window to drive both by hand (see below)
```

What it writes, all under `%APPDATA%\Islet`:

* `shelf.json` — the list of paths, nothing else.
* `scratchpad.txt` — the note, UTF-8, no byte-order mark.
* `shelf-settings.json` — the two switches.

Nothing leaves the machine, nothing is read that was not dropped, and the module
is off on a fresh install: it remembers things between sessions and claims two
global shortcuts, and neither is something to start doing to somebody's machine
before they have asked for it.

## How the dragging works, and why that way

**References, never copies.** Putting a 4 GB video on the shelf writes one line of
JSON and reads nothing. There is no file operation anywhere in this module — no
`File.Copy`, no `File.Move`, no `File.Delete` — and the checks prove it by
clearing a shelf full of real files and reading every one of them back.

**Dropping in reports `Link`.** The effect a drop target reports is an instruction
to the source: a source told `Move` deletes its originals afterwards. The shelf
keeps a path and touches nothing, so `Link` is the only honest answer, and
Explorer draws it as "Create link in Shelf". `Copy` would be safe but untrue;
`Move` would be a data-loss bug. A source that does not offer `Link` gets `Copy`,
which is still safe — it is only ever the source that acts on `Move`.

**Dragging out is a plain `DataFormats.FileDrop`,** offered as
`Copy | Move`, which is exactly what Explorer puts on the clipboard for its own
files. The target decides what happens, so the normal rules apply without this
module implementing any of them: move within a volume, copy across one, Ctrl for
copy, Shift for move. It works into anything that accepts files, not only
Explorer. The shelf does not perform the move — it hands Windows the paths.

**After a drag out,** rows leave the shelf only when the target reported `Move`
*and* the path has genuinely stopped existing. A copy, a cancelled drag or a move
that failed leaves the shelf exactly as it was.

**A file that goes missing stays on the list, shown as missing** and greyed, with
"missing — " in front of its folder. Dropping it silently would hide the fact that
something you were about to move has been renamed out from under you. Missing rows
are skipped when you drag out, so one dead row does not spoil a drag of six.
Existence is re-checked when the window is activated, not per repaint: a list that
hit a dead network share on every frame would stall.

**Duplicates collapse.** The same path twice is one entry, case-insensitively and
across spellings — `C:\work\a.txt`, `c:/WORK/a.txt`, `C:\work\sub\..\a.txt` and a
trailing separator are all the same file.

## How the scratchpad saves

Written **1.5 s after typing stops**, and also when the window loses focus, is
hidden, is closed, or the module stops. A ceiling of 15 s catches someone typing
steadily who never pauses for a second and a half. It never shows a dialog; if it
ever does, it has failed.

The write is **temp file, then move**: `scratchpad.txt.tmp` is written, flushed all
the way to the device, and then moved over the real file. `File.WriteAllText` on
the real file truncates it first, and losing power in that window would leave the
user with an empty note. The worst this can leave behind is a stray `.tmp` and the
previous note intact — and the next write clears the stray.

A line longer than 20,000 characters turns wrapping off and puts a horizontal
scrollbar up instead. WPF lays wrapped text out line by line, and wrapping a
single line of a few hundred thousand characters takes long enough to look like a
hang. The word count and the line measurement both run on the window's 250 ms
timer rather than per keystroke, so a pasted megabyte does not make typing stutter.

## Checks

```powershell
.\run-checks.ps1
```

137 checks, a console program, no framework and no packages. No window is opened,
nothing is written to `%APPDATA%` and nothing goes near the network — every file
they touch is in a throwaway folder under `%TEMP%` which is deleted again. Safe to
run while Islet is live.

```powershell
.\run-checks.ps1 -ShellDrop
```

adds fourteen more, for 151. They hand the real drag-out payload —
`ShelfWindow.BuildDropData`, the same object a mouse drag uses — to **Explorer's
own drop handler** for a folder: `SHGetDesktopFolder`, `BindToObject` to the
folder's `IShellFolder`, then `CreateViewObject` for `IID_IDropTarget`, which is
the object the shell uses for a real drop into one of its windows. Asking for
`DROPEFFECT_MOVE` moves the files and leaves nothing behind; asking for
`DROPEFFECT_COPY` copies them and leaves the originals. That is the copy-vs-move
claim, proved against the shell rather than against a mock of it.

They are opt-in because, unlike everything else here, they reach into the live
shell, really move files about and can put a progress window up. The folders they
work in are still throwaway ones under `%TEMP%`.

Three of them earn their keep:

* **Clearing the shelf must not touch a file.** It is the one bug here that would
  cost somebody their work rather than their time, so it runs against five real
  files with real contents and a folder with a file in it, and reads every byte
  back afterwards.
* **A write killed half way must leave the previous note whole.** The check
  re-runs the test program as a child process with `--die-mid-write`, which writes
  the temporary file and then kills itself before the move. The parent then checks
  that the old note is intact, that the half-written text is not in it, and that
  the temporary file really had been written — so the check is of the atomic
  write, not of a process that died early. Nothing short of a real kill proves it.
* **A drag over the shelf must never be told `Move`.** The effect a drop target
  reports is an instruction to the source, and a source told Move deletes its
  originals. `ShelfWindow.EffectForDrop` is a method of its own, and the checks
  run every combination of allowed effects through it to show that Move never
  comes back out.

## The harness

`harness/Islet.Modules.Shelf.Harness.csproj` is a standalone window that starts the
real module, with the real windows and the real `%APPDATA%` files, without
registering it in `Islet.App`. It exists because four other sessions were editing
that project at the same time. It stands in for the host only: it makes an
`Application` and loads `Theme.Dark.xaml` and `Theme.xaml` off disk so that the
`DynamicResource` colours resolve.

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" run --project harness -c Release
```

It takes three arguments, all of them for verifying things a mouse would otherwise
have to:

| Argument | What it does |
| --- | --- |
| `light` | loads `Theme.Light.xaml` instead of the dark palette |
| `--shot "<folder>"` | renders each window to a PNG and exits |
| `--type-then-die "<text>"` | types the text into the real scratchpad a character at a time, lets the real debounce run, then kills the process outright — no `Stop`, no window closing, no save on the way out |

Delete the folder once the module is registered in the app; it is scaffolding, not
a feature.

## What has not been verified with a mouse

Everything above was checked without one, because desktop control was held by
another session for the whole of this module's build and then stopped responding,
and because File Explorer is granted to Claude at a tier that blocks
drag-and-drop outright.

So the following have **not** been done by hand: picking files up in an Explorer
window and dropping them on the shelf, and dragging a selection off the shelf into
an Explorer window. What stands in for each:

* **Dropping in** — `ShelfWindow.EffectForDrop` is checked exhaustively, and
  `ShelfStore.Add` is checked against every spelling of a duplicate. What is not
  covered is WPF's own routing of the drop to the window, and the feel of it.
* **Dragging out** — covered by `-ShellDrop` above, which is the real payload
  through the real shell drop handler, moving and copying real files. What is not
  covered is `DragDrop.DoDragDrop` itself and the cursor feedback.
* **The scratchpad surviving a kill** — done for real, via
  `--type-then-die`: the text was typed into the window, the debounce wrote it,
  the process was killed with `Process.Kill` (exit code -1), and the note was
  still there, whole, with no leftover `.tmp`.

Someone with a mouse should spend two minutes on the two drags before this is
called finished.
