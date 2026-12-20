# Islet.Modules.Snap

Keyboard window snapping, as an Islet module. Hold **Ctrl+Alt** and press an arrow
to put the window in front into half the screen, a numpad key for a corner, a
number for a third. Rectangle and Magnet, for Windows.

`Id` is `snap`. `EnabledByDefault` is **false**: the module claims sixteen
shortcuts across the whole machine and moves other people's windows about, and a
first run must do neither without being asked.

---

## Wiring it up — not done

This module is on disk but is **not** in `Islet.slnx` and **not** referenced by
`Islet.App`. It was built in isolation while other sessions worked in those files;
the three additive edits that put it in the suite are in
`side-session-notes\…\snap-module.md` and in the table below.

| File | Change |
|---|---|
| `Islet.slnx` | `<Project Path="src/Islet.Modules.Snap/Islet.Modules.Snap.csproj" />` |
| `src\Islet.App\Islet.App.csproj` | a `ProjectReference` to the module |
| `src\Islet.App\App.xaml.cs` | `using Islet.Modules.Snap;` and `_host.Register(new SnapModule());` |

---

## What it does

| Position | Default shortcut |
|---|---|
| Left half | `Ctrl+Alt+←` |
| Right half | `Ctrl+Alt+→` |
| Top half | `Ctrl+Alt+↑` |
| Bottom half | `Ctrl+Alt+↓` |
| Top left quarter | `Ctrl+Alt+Num 7` |
| Top right quarter | `Ctrl+Alt+Num 9` |
| Bottom left quarter | `Ctrl+Alt+Num 1` |
| Bottom right quarter | `Ctrl+Alt+Num 3` |
| Left third | `Ctrl+Alt+1` |
| Centre third | `Ctrl+Alt+2` |
| Right third | `Ctrl+Alt+3` |
| Left two thirds | `Ctrl+Alt+4` |
| Right two thirds | `Ctrl+Alt+6` |
| Maximise | `Ctrl+Alt+Enter` |
| Centre, same size | `Ctrl+Alt+Num 5` |
| Back to previous size | `Ctrl+Alt+Backspace` |

All sixteen are rebindable on the settings page: click a shortcut and press the
keys you want. Esc keeps the one it has, Delete removes it. A clash with another
position is refused rather than silently letting the first registration win; a
clash with another *program* cannot be refused, so those are named in a card at
the top of the page instead of quietly doing nothing.

`Ctrl+Alt` throughout, deliberately. `Win`+arrow belongs to Windows' own snapping
and a bare `Alt` combination collides with menu access keys everywhere.

There is also a **gap** setting — pixels pulled in from every edge of a snapped
window, outer edges included, so a gap of 8 leaves 16 between neighbours and 8
against the bezel. Zero by default, because windows meeting exactly is what
snapping is for.

Settings live in `%APPDATA%\Islet\snap-settings.json`, this module's own file.
Delete it to get the defaults back; nothing else is affected.

---

## The parts that are easy to get wrong

Three of them, and each is invisible when you get it wrong — the window moves, it
just moves to not quite the right place.

**The monitor.** The work area comes from `MonitorFromWindow` +
`GetMonitorInfo(rcWork)` — the monitor the window is actually on. Using the
primary screen instead works perfectly on a one-monitor machine and throws every
window onto the laptop display on a docked one. `rcWork` rather than `rcMonitor`
is also what keeps snapped windows clear of the task bar, and, for free, clear of
Islet's own menu bar: the bar registers as an appbar, which takes its strip out of
`rcWork` for every application on the machine.

**The frame.** Since Vista, a standard window's `GetWindowRect` is *larger* than
what DWM paints — the invisible resize border, around 7 physical pixels a side at
100%. Setting `GetWindowRect` to the work area leaves that much blank at the
screen edge and overlaps the neighbour by twice it. `WindowSnapper.FrameMargin`
measures the difference with `DWMWA_EXTENDED_FRAME_BOUNDS` and grows the outer
rectangle by it, so what the user sees lands exactly on the target.

**The state.** A minimised window's rectangle is off-screen nonsense and a
maximised one ignores `SetWindowPos` outright, so both are restored first.
*Maximise* itself is a real `SW_MAXIMIZE` rather than a work-area-sized window, so
the title bar's restore button keeps telling the truth.

Halves and thirds divide as "the left piece gets the floor, the right piece gets
the remainder", so two halves always add back up to the full width on an odd
number of pixels. Rounding each piece on its own is what produces the one-pixel
seam down the middle of the screen.

### Windows it leaves alone

The desktop and the shell (`Progman`, `WorkerW`, `Shell_TrayWnd` and friends),
child windows, tool windows, `WS_EX_NOACTIVATE` windows, cloaked windows — a
closed Store app is not destroyed, only cloaked, and snapping one moves something
nobody can see — and, for anything that resizes, windows with no `WS_THICKFRAME`.

**Not** `WS_DISABLED`, which is the obvious rule and is wrong on Windows 11:
File Explorer's frame window carries `WS_DISABLED` permanently, because input goes
to the XAML island inside it. That rule refuses to snap the most commonly snapped
window on the machine. This was caught by the live checks and is why they exist.

### Remembering where a window was

`Restore` puts a window back to where it was before the **first** snap, not before
the last one, so left → right → restore gives you the size you started with. The
module keeps the pre-snap rectangle per window handle, and refreshes it only when
the window is somewhere other than where the module last put it: a window the user
has since dragged or resized themselves is a new starting point. The table is
pruned of dead handles, so a recycled handle cannot inherit a closed window's
rectangle, and it is cleared entirely on `Stop()`.

### Shortcuts

`RegisterHotKey` against a message-only window (`HwndSource` parented to
`HWND_MESSAGE`), created on the UI thread — a hot key belongs to the thread that
claimed it, and that thread has to be the one pumping. `MOD_NOREPEAT` throughout,
or holding a shortcut down repeats it many times a second.

This duplicates work going on in `Islet.Core\HotKeys.cs` at the time of writing.
The duplication is deliberate and temporary: it keeps this module building on its
own, and `ShortcutHost.cs` is a few dozen lines to delete once the shared version
lands. For the same reason this module's own shortcut type is called
`SnapShortcut` rather than `HotKey`: `SnapOptions.cs` imports `Islet.Core`, and a
`HotKey` in both namespaces would stop this module compiling the day the shared
version arrives.

---

## Checking it

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build src\Islet.Modules.Snap\Islet.Modules.Snap.csproj -c Release
```

Zero warnings, which the repository treats as errors.

```powershell
cd src\Islet.Modules.Snap
.\run-checks.ps1
```

**This moves real windows.** It opens Notepad and a File Explorer window, snaps
each to every position, measures where they landed against the work area with
`DWMWA_EXTENDED_FRAME_BOUNDS`, and closes them. It presses a real `Ctrl+Alt+←` and
`Ctrl+Alt+→` through `SendInput` to prove the keystroke path, drives the minimised,
maximised and restore cases, checks that the desktop and the task bar are refused,
and renders the settings page to PNG — XAML is parsed at run time, so a mistyped
resource compiles perfectly and throws the first time a user opens the window.

Last run on this machine: **44 passed, 0 failed**, three times in a row.

Two things it does not cover, and cannot here:

- **A second monitor.** This machine has one. The code takes the work area from
  `MonitorFromWindow(MONITOR_DEFAULTTONEAREST)` and never touches
  `SystemParameters` or the primary screen, and the single-monitor work area it
  reads is verifiably the right one (y starts at 30, below Islet's menu bar), but
  cross-monitor behaviour has not been watched happening.
- **The settings page being clicked.** It is constructed, laid out and rendered,
  so the XAML is real, but the recorder's key capture has not been driven by hand.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.

---

## The four window features

Four things that are not snapping live in this module because they share its idea
of what a window is (`WindowList`) and its verbs for touching one
(`WindowActions`). **All four are off by default, and every shortcut they add is
unbound by default** — seven global shortcuts claimed on a first run would be
seven shortcuts taken away from whatever the user already had on them. A feature's
shortcuts exist only while that feature is switched on, so a shortcut listed on the
Shortcuts page is one that works.

| Id | What it does |
| --- | --- |
| `snap.switcher` | Show the window switcher |
| `snap.tabs.add` | Add the window in front to the tab group |
| `snap.tabs.remove` | Take the window in front out of the tab group |
| `snap.tabs.next` | Next tab |
| `snap.tabs.previous` | Previous tab |
| `snap.tabs.clear` | Break up the group |
| `snap.close` | Close the window in front, asking first if it is protected |

### The window switcher

One row per window: title, application, which monitor it is on, and a live
thumbnail. Typing filters by title or application name. Thumbnails come from
`DwmRegisterThumbnail`, which is the compositor handing over the frame it already
has — no window is ever screenshotted, and a minimised window still shows what it
looked like.

Two things it is careful about:

- **It touches nothing until you pick something.** Opening, filtering and moving
  the selection do not raise, move, minimise or activate any window. Only Enter or
  a click does, and the harness asserts exactly that.
- **The destination of a DWM thumbnail must not be layered**, so the switcher
  window is opaque (`AllowsTransparency="False"`). A translucent switcher is a
  switcher with no pictures in it. Virtualisation is off for the same family of
  reason: recycled containers would leave thumbnails pointing at the wrong rows.

### Window tabs: what was tried

A tab strip above a group of windows, one visible at a time, for applications that
have no tabs of their own.

The obvious implementation is `SetParent`: make each window a child of a host
window and let the host draw a strip. **It was tried, measured, and rejected.**
`harness/Reparent.cs` runs the experiment on a probe window this harness opens
itself; this is what it recorded on a 125% single-monitor machine:

```
host is 0x80AD0; GetAncestor(GA_PARENT)=0x80AD0 but GetParent=0x0 and IsChild=False
styles 0x16CF0000 -> 0x16CF0000: WS_CHILD False -> False, WS_POPUP False -> False
extended styles 0x00040100 -> 0x00040100
DPI reported for the window 120 -> 120
rectangle 200,200 800x525 -> 1334,363 800x525, now read against the parent's client area
input queues: the probe's thread reports active=0x58017C focus=0x58017C,
              ours reports active=0x80AD0 focus=0x80AD0 — different
after the parent window was destroyed: the probe's window is gone and its process is gone
```

Read honestly, in the order it matters:

1. **Destroying the host destroys the other application's window, and its process
   went with it.** The application was never asked and anything unsaved in it was
   never offered a chance to be saved. Islet crashing, or being closed, would do
   this to every window in the group. This on its own is disqualifying.
2. **The window is left in a state where the API lies about it.** `SetParent` does
   not add `WS_CHILD`, so the window keeps top-level styles while really having a
   parent: `GetParent` returns 0 and `IsChild` returns false for a window that
   genuinely has been reparented. Only `GetAncestor(GA_PARENT)` tells the truth.
   Anything else in the system that asks the usual way gets the wrong answer.
3. **Its coordinates are silently reinterpreted** against the parent's client
   area, so the application's own idea of where it is on screen is now wrong.
4. The two hazards most often quoted for this technique were **not** reproduced
   here: the DPI the window reports did not change, and the two threads' input
   queues were not attached. That is one machine with one monitor at one scale; it
   is evidence that those two are not universal, not evidence that they are safe.

So the strip here **reparents nothing**. `SetParent` does not appear anywhere in
the module — only in the harness, where it is used to run the experiment above.
The group is a rectangle; activating a tab restores that window, moves it to the
rectangle, raises it and **minimises** the others. Minimised, never `SW_HIDE`: a
hidden window is one the user cannot get back from the task bar if Islet goes
away, and minimised is an ordinary state every application already handles.

What this costs, said plainly: the tab strip is a separate always-on-top window
rather than part of each window's frame, there is a visible moment of switching,
and a window moved out of the rectangle by hand stays where it was put. A broken
tab group is worse than a modest one.

### Quit on close

For applications that keep a tray icon alive forever after their last window is
gone. **Only applications the user has added by hand** — there is no default list,
because a default list is a list of other people's applications being ended on
someone else's machine.

It is a two-second sweep rather than a `SetWinEventHook`: the hook would have to
be global and in-process for every application on the desktop, and two seconds of
delay before a background process exits is not worth that. A process is only ever
acted on once it **has been seen with a window**, so an application that starts up
headless is not killed on sight. When its last window goes, Islet posts `WM_CLOSE`
to every top-level window the process has — the same request the system makes —
waits ten seconds, and if the process is still there, **gives up and writes that it
did**. Nothing is ever force-killed; `TerminateProcess` and `EndTask` appear
nowhere in this module.

### Close protection: what it can and cannot do

Be clear about this one, because it is easy to oversell.

**It cannot detect unsaved work.** There is no way to ask another application
whether it has unsaved changes. What it has is a heuristic over the window title —
a leading `*` or `●`, a `*` anywhere, a trailing `(modified)` or `— Edited` — which
is a convention most editors follow and some do not. With
*"Ask only when the title looks unsaved"* switched off it simply asks every time,
which is the honest default and the less useful one.

**It only covers Islet's own close shortcut.** `snap.close` asks before closing a
protected window. Bind it to Alt+F4 and the keyboard route is covered. The X button
in the title bar is **not** covered and cannot be without either injecting a DLL
into every protected application or installing a global low-level mouse hook —
the first is the kind of thing anti-malware software is right to flag, the second
puts Islet in the path of every mouse click on the machine. Both were rejected.
The settings page says so on the page, in the warning colour, rather than leaving
the user to find out.

## Checking the four features

They are checked by the same live harness as the snapping, in `harness/`, against
probe windows it opens itself (`harness/probe/`) — not against Notepad, because on
Windows 11 one Notepad process is behind every Notepad window on the machine, and
a quit-on-close check written against it would be a check that can end somebody's
unsaved notes. Everything the harness opens, it closes.

Driven with real input: the switcher is opened by **a shortcut registered through
`ShortcutRegistry` and pressed with a real keystroke** (`Ctrl+Alt+F9`, rebound for
the run and put back afterwards) — not by calling `Open()`, because Windows only
hands the foreground to a process that owns the hot key just pressed, so a
switcher opened straight from code could never be asked what ends up in front. A
row in the switcher and a tab on the strip are each clicked with a real pointer.

Called in code rather than driven: filtering, the enumeration rules, the
close-protection decision, and the quit-on-close sweep.

The desktop is shared, so three cases report rather than fail when the foreground
has been taken by something else mid-run, and the pointer cases distinguish *the
click never arrived* (an environment note) from *the click arrived and did the
wrong thing* (a failure). Every click re-checks that the intended window is both
in front and the window actually at that point, immediately before it is sent.
