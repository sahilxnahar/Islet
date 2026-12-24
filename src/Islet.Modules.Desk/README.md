# Desk

Small things about the desktop itself. Each has its own switch, and each is off until
somebody switches it on.

---

## Hot corners

Push the pointer into a corner of the screen and something happens: show the desktop,
open task view, open the notification centre, lock, or turn the display off. Each corner
has its own action, its own wait, and an optional key to hold (Ctrl, Shift or Alt).

A corner is ignored while a full-screen program is in front, and while a mouse button is
held. That includes the moment a drag ends: a window snapped into the corner of the
screen does not also lock it.

With several screens, a corner counts only where both of its edges stop the pointer.

### How a corner is noticed

An invisible window, one pixel square, sits in each corner that has something to do.
Four ways were measured on Windows 11 build 26300 (`probe corner-cost`), with the pointer
still and then moving 1000 times a second:

| | Still | Moving |
|---|---|---|
| Low-level mouse hook | 0.2 ms CPU/s | 28 ms CPU/s |
| Raw input | 0.05 ms CPU/s | 27 ms CPU/s |
| A 100 ms timer | 0.6 ms CPU/s, 9 wakes/s | 0.3 ms CPU/s |
| **Four 1 px windows** | **0.04 ms CPU/s** | **0.06 ms CPU/s** |

The still figures are all close to the noise. The moving ones are not, and a hook has a
second cost the table does not show: it runs ahead of whatever is waiting for the mouse.

**Raw input was ruled out for another reason.** A process can register for raw mouse
input once. `probe raw-conflict` registers two windows, and the second silently takes
everything from the first:

```
first window registered:             first saw 20, second saw 0
second window registered as well:    first saw 0, second saw 20
second window destroyed:             first saw 0
```

The Mouse and keyboard module holds that registration in Islet. Registering here would
have broken its wheel and trackpad detection, and switching corners off would not have
given it back.

In a whole process, over five seconds with nobody near a corner, corners on and corners
off both measured **0 ms of CPU and no extra threads**, and the difference in memory was
smaller than the variation between runs (100 to 350 KB either way).

A timer runs only while the pointer is in a corner: every 30 ms while the wait is being
timed, then four times a second until it leaves, then once a second if it is parked there.

### What that design has to get right

- **The window lets go when it is touched.** It becomes click-through at once, because the
  close button of a maximised window is in that pixel.
- **The taskbar covers it.** The taskbar is always-on-top too, and goes over the bottom
  two corners whenever it is used. One event hook hears a window come to the front, and
  the corners get back on top.
- **It stands down for full screen.** The windows are hidden while a full-screen program
  is in front, so nothing of Islet's is drawn over a game. A program that goes full screen
  without a change of window, such as a browser on F11, is caught when a corner is touched.
- **Showing a window under a still pointer looks like a movement.** So a pointer that is
  already in the corner when a film ends has to leave before the corner works.
- **A drag hides the pointer from it.** Windows sends the mouse to the program doing the
  dragging, so the corner first hears of it as the button comes up. The same event hook
  says when a drag ends, and a pointer that arrives within a quarter of a second of that
  is ignored.

### Turning the display off

It waits until the pointer has been still for half a second, because any movement turns
the display on again. On a laptop with Modern Standby (`powercfg /a` says "S0 Low Power
Idle") Windows may put the machine to sleep once the display is off, as it does when the
display times out.

### What was tried, and what was not

`harness corners` pushes a real pointer into real corners with the actions recorded: 22
checks, all passing. `harness actions` runs show desktop, task view and the notification
centre for real, and each opened in under a quarter of a second.

Not tried: locking and turning the display off were never run for real. Only one screen
was attached, so several screens are covered by checks and not by use. The pushes were
injected movements, not a hand on a mouse or trackpad.

Asking for the notification centre while it is open leaves it open. Task view and show
desktop go back.

## Hiding a window in the tray

A shortcut, `Ctrl+Alt+Shift+M` until somebody changes it, hides the window in front and
puts an icon in the tray for it. Choosing the icon, with the mouse or with Enter, brings
the window back where it was and gives it the keyboard. The icon has a menu, the settings
page lists what is hidden, and a second shortcut (bound to nothing at first) brings back
the last one. Neither shortcut is claimed until the feature is switched on.

### Not losing somebody's window

A hidden window is running, may hold unsaved work, and appears in no list Windows shows.

- **It is written down before it is hidden**, in `%APPDATA%\Islet\hidden-windows.json`. If
  the note cannot be written, or the tray will not take an icon, the window is left alone.
- **Switching off and closing Islet bring everything back**, and check that it came.
- **The next start does the same for a copy that was killed.** `DeskModule.RecoverIfInterrupted()`
  has to be called whatever is switched on, because the windows are hidden either way.
- **A program that has stopped answering** cannot show its window when asked. Closing Islet
  waits a second and a half at most, then leaves that window in the note. The request is
  also still waiting for the program, so the window appears by itself once it recovers.
- **A handle is not proof.** Windows reuses handles and process numbers, so the note also
  holds when the program started and the window's class, and a window that does not match
  is left alone. It holds no titles.
- **If Explorer restarts** every tray icon is lost, and these are put back.
- **If the program shows, closes or loses the window itself**, the icon goes.

Floating palettes that belong to a window go and come back with it.

### What it refuses, and says so

Programs running as administrator (Windows would refuse to bring them back), the desktop,
the taskbar, Start and everything else the shell draws, Islet's own windows, dialogs, a
window waiting for its dialog, small tool windows, and programs that are not responding.
File Explorer's folders are allowed although the shell owns them. The reason arrives as a
notification, from an icon that lasts eight seconds.

### What was tried

All with windows the harness opened in processes of its own.

- `harness tray`, 29 checks: ordinary and maximised windows, the icon confirmed with
  Explorer, the real shortcut, palettes, every refusal that can be arranged, a program that
  shows, closes or loses its window, and an unwritable note.
- `harness tray-killed`, 6 checks: a process hides two windows and is killed. Both are
  still hidden, and the next start brings both back as they were.
- `harness tray-busy`, 6 checks: a program that stops answering while its window is hidden.
- `harness tray-store`, 3 checks: Calculator, hidden for eight seconds.
- `harness tray-verdicts` hides nothing, and prints what would be said about each open window.

Not tried: a real window of a program running as administrator, because opening one needs
the prompt this project never shows. The rule was checked against system processes, which
refuse to say how trusted they are and are therefore refused. Explorer was not restarted;
the message it sends was.

While a window is hidden, one event hook listens to the thread that owns it. It measured
0 ms of CPU over five seconds. With
nothing hidden, nothing runs.

## Keeping a window on top

A shortcut, `Ctrl+Alt+Shift+T` until somebody changes it, keeps the window in front above
the others, and the same again lets it go. The settings page lists what is being kept.

Windows does the keeping, through a flag every window has, so nothing runs while a window
is up there: no timer, no hook. The care is all in taking the flag off again.

- **Only what Islet put there is let go.** Plenty of programs set the flag themselves, and
  those windows are refused, because letting go later would undo somebody else's choice.
- **It is written down**, in `%APPDATA%\Islet\windows-on-top.json`, with no titles. If Islet
  is killed, `DeskModule.RecoverIfInterrupted()` lets go at the next start.
- **A program that has stopped answering** cannot hold Islet up: requests are posted, and
  one that is not acted on in a quarter of a second stays in the note.
- **The coloured edge** is `DWMWA_BORDER_COLOR`, which Windows 11 draws and Windows 10 does
  not have. There is no way to read the colour a program had set for itself, so letting go
  gives the window Windows' ordinary edge. Few programs set one.
- **Windows that close, or that something else puts back**, are forgotten the next time
  anybody looks at the list.

Refused, with the reason: programs running as administrator, parts of Windows, Islet's own
windows, dialogs, programs that are not responding, and windows already on top.

`harness top`, 35 checks, all passing, with windows of its own: the order of two windows
that overlap, the edge read back from the screen, a floating palette, a program that stops
answering, a killed process, and the real shortcut. Not tried: anybody else's program, a
second screen, Windows 10, and a window kept on top over the Dynamic Island, where whichever
was used last is in front.

## Focus guard: not built, and why

The idea was to stop programs taking the keyboard while somebody is typing. It was tried on
Windows 11 build 26300 before anything was written, with a typist, a thief and a guard in
processes of their own (`probe focus` and `probe focus-return`). It is left out because what
can be stopped is already stopped, and what is left cannot be stopped reliably.

**Windows already refuses the ordinary ways.** Keys sent while a thief tried each way:

| How the thief tried | Default lock timeout, 200000 | Timeout 0 | Timeout at its maximum |
|---|---|---|---|
| `SetForegroundWindow` | refused | **taken** | refused |
| Showing its window | refused | refused | refused |
| `SwitchToThisWindow` | refused | refused | refused |
| Tapping Alt first | refused, 1 key lost | **taken** | refused, 1 key lost |
| Started by the typist, who carried on typing | refused | refused | refused |
| `AttachThreadInput` | **taken** | **taken** | **taken** |
| Minimising and restoring itself | **taken** | **taken** | **taken** |

- **Raising `SPI_SETFOREGROUNDLOCKTIMEOUT` changes nothing.** Windows accepts it, and every
  row comes out as it does at the default.
- **`LockSetForegroundWindow` is not Islet's to hold.** From a background program it was
  accepted once and then refused 71 times with access denied. While it was tried, the last
  two rows still took the keyboard.

**Giving it back afterwards is not good enough.** A guard can hear the change and return the
keyboard, but only by using `AttachThreadInput` itself; asking plainly and tapping Alt never
worked.

- With a thief that was answering, it worked 24 times out of 24 in two runs, in 1 to 36 ms,
  losing one key at most. In an earlier run it did not work at all, and why is not known.
- With a thief that was busy, it failed and the guard was stuck for 2.5 seconds, as long as
  the thief was. A program that takes the keyboard as it starts is usually busy starting.
- It cannot tell a theft from a request. A program started by a key press came to the front
  about 600 ms after that key, exactly as it should, and a guard sees the same thing in both
  cases. Telling them apart would mean watching every key somebody types, and would still
  push back windows they had asked for.

**Worth knowing on this machine:** the timeout in force was already at its maximum before
any of this ran, although the registry holds the usual 200000. Something else had raised it.
The probe put it back to that value. No setting was left changed.

## Checks

```powershell
.\run-checks.ps1
```

Decisions only, over plain data. The live half is `harness\`, run by hand, and
`probe\` holds the questions that were put to Windows first.

## Registering it

`Islet.slnx`, beside the other modules, and with the other checks if they are listed:

```xml
<Project Path="src/Islet.Modules.Desk/Islet.Modules.Desk.csproj" />
```

`src/Islet.App/Islet.App.csproj`:

```xml
<ProjectReference Include="..\Islet.Modules.Desk\Islet.Modules.Desk.csproj" />
```

`src/Islet.App/App.xaml.cs`:

```csharp
using Islet.Modules.Desk;

// Beside GameMode.RecoverIfInterrupted(). Needed even when this module is off: a copy of
// Islet that was killed may have left somebody's window hidden.
DeskModule.RecoverIfInterrupted();

_host.Register(new DeskModule());
```

The module is on by default and everything in it is off, so each feature has one switch.
`desk.json` belongs in a backup. `hidden-windows.json` and `windows-on-top.json` must
never be in one.

## What the command palette could offer

| Id | Title | Calls |
|---|---|---|
| `desk.show-desktop` | Show the desktop | `DeskActions.Run(CornerAction.ShowDesktop)` |
| `desk.task-view` | Task view | `DeskActions.Run(CornerAction.TaskView)` |
| `desk.notification-centre` | Open the notification centre | `DeskActions.Run(CornerAction.NotificationCentre)` |
| `desk.display-off` | Turn the display off | `DeskActions.Run(CornerAction.DisplayOff)` |
| `desk.hide-window` | Hide this window in the tray | `HideWindow(window)`; a returned sentence says why not |
| `desk.show-hidden-windows` | Bring back the hidden windows | `ShowAllHiddenWindows()` |
| `desk.keep-on-top` | Keep this window on top, or stop | `ToggleOnTop(window)`; a returned sentence says why not |
| `desk.let-windows-go` | Stop keeping windows on top | `LetAllWindowsGo()` |

The ones about windows only while their feature is on, and the two that put things back
only while there is something to put back. Lock is not listed because the palette has it already.
