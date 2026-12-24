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

## Checks

```powershell
.\run-checks.ps1
```

Decisions only, over plain data. The live half is `harness\`, run by hand, and
`probe\` holds the questions that were put to Windows first.
