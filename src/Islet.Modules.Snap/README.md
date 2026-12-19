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
