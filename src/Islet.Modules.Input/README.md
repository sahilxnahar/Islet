# Input module

The things Windows will not do, or buries: reverse the wheel on a mouse without
reversing the trackpad with it, switch the keyboard off for a minute so the screen
can be wiped, scroll the same distance per notch however fast the wheel is spun,
turn pointer acceleration off and put it back, bind the side buttons of a mouse,
ignore the second click of a worn switch, and open something of your own with the
Windows key without breaking Win+E.

**Every one of these is off by default.** Silently changing how somebody's mouse
behaves is alarming, and two of them — the click filter and the key debounce — can
make a working machine feel broken if the threshold is set wrong. Both therefore
show a running count of what they have suppressed, on the settings page, so
somebody who typed 200 ms by accident can see why their mouse stopped working.

Nothing outside `src\Islet.Modules.Input\` was edited. The module is **not** in
`Islet.slnx` and the app does not reference it; the lines to add are at the bottom
of this file.

```
Islet.Modules.Input.csproj      the module
  NativeMethods.cs              the whole Win32 surface, in one auditable place
  PointingDevices.cs            which raw-input device handles are touchpads
  WheelClassifier.cs            which device a wheel event came from
  RawInputWatcher.cs            WM_INPUT, on a thread of its own
  MouseFilter.cs                the WH_MOUSE_LL hook, swallow and replace
  MouseInjector.cs              sends the replacements, off the hook thread
  KeyboardFilter.cs             the WH_KEYBOARD_LL hook: debounce and the super key
  KeyInjector.cs                sends keystrokes, off the hook thread
  InjectionMark.cs              the signature both injectors stamp, in one place
  ScrollShaper.cs               linear and smooth scrolling, as pure arithmetic
  ScrollExclusions.cs           a list of programs, and which window is theirs
  OpenPrograms.cs               the programs open now, for the page's "add" menu
  ClickFilter.cs                the extra-click filter for a worn switch
  KeyDebounce.cs                the same for a failing key
  SuperKeyWatcher.cs            the Windows-key state machine, with no Win32 in it
  ShortcutTargets.cs            what a side button can be bound to
  PointerSystemSettings.cs      acceleration and focus-follows-mouse, and putting them back
  InputLock.cs                  cleaning mode: four independent ways out
  CleaningOverlay.cs            the full-screen countdown panel
  Countdown.cs                  the countdown arithmetic, with no clock of its own
  EscapeSequence.cs             Esc three times, and why it is not a chord
  InputOptions.cs               %APPDATA%\Islet\input-settings.json
  InputSettingsView.cs          the settings page
  InputModule.cs                the IModule
tests\                          601 headless checks, no hardware
probe\                          what this machine actually reports
harness\                        drives the real desktop — read the warning below
run-checks.ps1
```

`ScrollInverter.cs` and `WheelInjector.cs` were renamed to `MouseFilter.cs` and
`MouseInjector.cs`: both now carry every mouse feature, not only the wheel, and a
file called `ScrollInverter` that also filters clicks is a file nobody will find.

---

## 1. Reversing the wheel but not the trackpad

### What Windows offers, and why it is not enough

Windows has exactly one switch: `FlipFlopWheel`, a `REG_SZ` under
`HKLM\SYSTEM\CurrentControlSet\Enum\HID\…\Device Parameters`, one per device. It
needs administrator rights, it needs the device re-enumerated before it takes
effect, and mapping it to the right device by hand is unpleasant. Islet does not
take administrator rights and does not install drivers, so that route is closed
regardless.

### The hard part

By the time a scroll reaches a `WH_MOUSE_LL` hook as `WM_MOUSEWHEEL`, a wheel
notch and a two-finger drag are the same message with the same fields. Windows has
already thrown the originating device away.

Raw input has not. A `WM_INPUT` carries the handle of the device that produced the
event, and `GetRawInputDeviceInfo` will say what that device is.

### What ships: device correlation

**Device correlation is what shipped**, with the delta heuristic as a labelled
fallback that is only consulted when raw input has said nothing at all.

Working out which handles are touchpads is the part that actually works well. A
Windows Precision Touchpad exposes several HID collections off one physical
device: a mouse collection (usage page 1, usage 2) that produces the pointer and
the synthesised wheel, and a digitizer collection (usage page 0x0D, usage 5) that
carries the contacts. They share a device instance path. So: find every digitizer
collection whose usage is Touch Pad, reduce its device path to something the
collections of one physical device share, and any mouse handle that reduces to the
same thing is a touchpad.

Measured on this laptop by `probe devices`:

```
hid      0x10062 usage 0D:05
         \\?\HID#ELAN0788&Col03#5&91c5dcf&0&0002#{4d1e55b2-…}
         key = HID#ELAN0788#5&91C5DCF&0
mouse    0x20050
         \\?\HID#ELAN0788&Col01#5&91c5dcf&0&0000#{378de44c-…}
         key = HID#ELAN0788#5&91C5DCF&0

Classified:
  0x20050  Touchpad   shares a device instance with a precision-touchpad digitizer collection
```

The reduction drops `&ColNN` from the hardware id and the last `&`-field of the
instance id, which numbers the collection again. `PointingDevices.DeviceKey`.

### The ordering problem, and what was measured

A low-level hook is a synchronous callback; raw input arrives through a message
queue. If both lived on one thread the question would be settled by the design —
while a hook callback is running, that thread is not pumping, so a `WM_INPUT`
could not possibly be read before the hook had already decided. `RawInputWatcher`
therefore puts its message-only window on a thread of its own, which makes
same-event correlation possible at all.

Whether it is *actually* in time is a fact about the machine. Measured here with
`probe watch`:

```
  time ms  source      detail
     0.00  raw input   device 0x0 delta -120 buttonFlags 0x0400
     1.29  hook        msg 0x20A delta -120 flags 0x01 INJECTED

Raw input arrived first for 1 of 1; median gap -1.29 ms.
```

**Raw input arrives about 1.3 ms before the hook callback**, so same-event
correlation works. Two caveats, stated plainly:

- That sample is of **injected** input, not a physical scroll — see "what is not
  verified" below. The ordering is a property of how Windows delivers input rather
  than of what produced it, so it is good evidence, but it is not the same thing.
- The same run shows something useful either way: **raw input is delivered for
  events a low-level hook swallowed.** The probe's own hook saw one event while
  raw input saw four, because the inverter was swallowing them. Raw input bypasses
  the hook chain, so a swallowed event still has its device reported.

The classifier is written so that **it does not matter which order they arrive
in**, because that is not something the module gets to choose:

1. a raw-input event with the same delta inside 80 ms, each spent only once;
2. otherwise, whichever device was scrolling in the last 1.5 seconds — right,
   because nobody lets go of a mouse and reaches for the trackpad between two
   notches of one scroll;
3. otherwise the delta heuristic.

If raw input happens to be late on some machine, the first notch of a session is
classified with no evidence and everything after it is attributed properly.

### The fallback, and how reliable it is

Used only when raw input said nothing at all — Remote Desktop, a virtual machine,
a mouse with no device path. Two signals, either sufficient:

- a delta that is not a whole number of notches, which a wheel cannot produce;
- four events in a row closer together than 25 ms, which is faster than a detent.

Anything else is called a wheel. That is the safe way round: a trackpad wrongly
inverted is obvious and one switch undoes it, whereas a wheel wrongly left alone
just looks like the feature is broken.

The settings page reports the split — "*n* of *m* identified by device" — so
nobody has to guess whether the feature is working off evidence or a hunch.

### Not re-processing our own injection

A low-level hook cannot edit an event, so inverting means returning 1 to drop the
original and sending the opposite with `SendInput`. Two guards, in this order:

1. **Every injected replacement carries `0x151E7001` in `dwExtraInfo`**, and an
   event carrying it is passed straight through. This is the guard that matters,
   because it recognises *our* injections specifically rather than injected input
   in general. Confirmed visible in the raw-input log:
   `delta 120 … extra 0x151E7001`.
2. **`LLMHF_INJECTED` is passed through too, by default.** Macro tools, on-screen
   keyboards and Remote Desktop all produce injected input, and second-guessing
   another program's wheel events is not this module's business.

### Why the replacement is not sent from the hook callback

It was, at first. Two reasons it is not now, and the second is not theoretical.

Windows removes a low-level hook whose callback overruns `LowLevelHooksTimeout`
(300 ms by default) and does so silently, so anything that can block does not
belong in the callback. `Islet.Modules.TextReplace` reached the same conclusion,
which is why its typing happens on `TextInjector`'s thread.

And `SendInput` genuinely can block. **Measured on this machine: calling
`SendInput` from the thread that owns a `WH_MOUSE_LL` hook while that thread is
not pumping deadlocks against its own hook, and the stuck thread survives
`TerminateProcess`.** Its hook then stays in the system's chain for ever, and from
that moment every injected mouse event on the machine blocks — for every process,
until a restart. See "state of this machine" below.

So the callback classifies, decides, drops the replacement into
`MouseInjector`'s bounded queue and returns. The replacement goes out a fraction
of a millisecond later; order is preserved because one thread drains the queue.

---

## 2. Cleaning mode

Swallows every key and every click for a set number of seconds behind a
full-screen countdown, so the screen can be wiped without typing into whatever is
in front of you.

### `BlockInput` does not work here

It is the API for this, and it was checked rather than assumed. `probe blockinput`:

```
BlockInput(true) returned FALSE, Win32 error 0.
```

From an ordinary process on this machine it fails, as the documentation implies it
will without UIAccess. So everything is swallowed in a low-level keyboard hook and
a low-level mouse hook instead, which need no rights at all.

### Four independent ways out

A bug here locks somebody out of their own computer, so there are four, and they
do not share a failure:

1. **The hooks check the deadline themselves.** Every swallowed event first asks
   whether the time is up, so the lock cannot outlive its deadline by more than
   one keystroke even if every timer in the process has stopped.
2. **A timer on the UI thread** ends it at the deadline in the ordinary case.
3. **A watchdog thread** that owes nothing to the dispatcher unhooks directly one
   second after the deadline if nothing else has.
4. **`try`/`finally`.** The whole locked period is lexically inside one `try`.

The fourth is why `InputLock.Run` blocks on a nested dispatcher frame instead of
returning and leaving a timer to clean up: a lock held across a method boundary
has no `finally` covering it, and one held inside a frame does. The thread goes on
pumping throughout, which it must — Windows removes a low-level hook from a thread
that stops pumping.

The crash path is tested on purpose, twice, in `tests\Checks.cs`: once thrown
before the frame is pushed and once from inside a timer tick, which is the harder
one because the exception has to travel out through `Dispatcher.PushFrame`. Both
pass — input comes back and the exception still reaches the caller.

### The escape sequence: Esc, three times, nothing else in between

Shown on the panel. The shape is chosen against the thing it has to survive, which
is a cloth. A chord — Ctrl+Alt+Shift+something — is the obvious answer and the
wrong one, because a cloth dragged over a keyboard holds down a dozen keys at once
and satisfies a chord easily. A repeated single key that any other key resets is
the opposite: a cloth presses neighbours, and every neighbour puts the count back
to nothing. There is no modifier state to get stuck and no dependence on key-up
events arriving, which a cloth lifting off can lose.

---

## 3. How scrolling feels

Two separate things, each switchable on its own.

### Linear scrolling

Windows has no setting for it. Spin a wheel fast and the driver inflates the
delta; every application then scrolls further per notch than it did when you
turned the wheel slowly. `ScrollShaper.Linear` reduces anything above one notch
back to one notch and leaves everything else exactly as it was. It only ever
reduces: a sub-notch delta from a precision touchpad is not rounded up to a notch,
because that would turn a smooth drag into a jump.

It applies only to events classified as `PointerKind.Wheel`. A touchpad's stream
of part-notches *is* the gesture, and flattening it would be flattening the
feature. This is why the live harness cannot exercise it on this machine — see
below.

### Smooth scrolling, and the measurement that changed its default

Smoothing means synthesising several small scrolls in place of one. It is
implemented as a **geometric drain**: there is one running total per axis, a wheel
event adds to it, and a fixed tick pays out a share. Two consequences fall out of
that shape rather than being coded:

* overlapping scrolls merge, because they add to the same total — a flick during a
  glide does not start a second glide;
* a scroll the other way *replaces* the total instead of being subtracted from it.
  Somebody who flicks up and then down wants the page to go down now, not to
  finish going up first.

The glide drains from a thread with its own message pump — never from the hook
callback. See §1 for why that distinction is not stylistic.

**What the live harness found, and what it cost.** Fine-grained smoothing — one
notch delivered as thirteen fragments — was the obvious implementation and it is
wrong in a large class of applications. A WPF `ScrollViewer` calls
`MouseWheelDown` once per wheel event and never reads the delta. Measured in the
harness: one notch delivered whole moved the window 48 px; the same notch
delivered as thirteen fragments, adding up to exactly 120, moved it **624 px —
thirteen times too far**. Office and several native controls work the same way.
This cannot be fixed from outside the application.

So the shipped glide pays in **whole notches**. One notch goes out as one notch,
immediately, exactly as if nothing were installed. A three-notch flick goes out as
three notch events spread over time instead of arriving at once, which is the part
that actually feels better. Every application sees the number of wheel events it
would have seen, so none of them can be made to scroll further than it was asked
to. Fine steps remain available as `SmoothFineSteps`, off, with the reason stated
on the settings page.

### Applications that smooth their own scrolling

Chrome, Edge, Firefox and the Office applications animate scrolling themselves.
Smoothing a smoothed scroll gives a floaty, lagging result — two curves composed.
`ScrollExclusions` holds a list of program names, defaulted to the browsers and
the Office suite, and a window under the pointer belonging to one of them is
passed through untouched. The window is resolved with `WindowFromPoint` →
`GetAncestor(GA_ROOT)` → `GetWindowThreadProcessId` →
`QueryFullProcessImageNameW`, with a pid-keyed cache, because this runs inside a
hook callback with a 300 ms budget before Windows removes the hook.

---

## 4. The pointer

### Acceleration

"Enhance pointer precision" is Windows's acceleration curve. The module does not
fight it per event — cancelling a curve by rewriting deltas is both inexact and a
fight you lose during the fight. It sets the system flag, with
`SPI_SETMOUSE`, and puts the previous three values back when the module stops.

### Focus follows mouse

`SPI_SETACTIVEWINDOWTRACKING`, the documented parameter, with
`SPI_SETACTIVEWNDTRKTIMEOUT` for the delay before a hovered window is raised and
`SPI_SETACTIVEWNDTRKZORDER` for whether it is raised at all. The timeout is set
*before* tracking is switched on, so tracking never runs for an instant with
somebody else's delay.

### Putting it back

These are machine-wide settings. A module that leaves somebody's acceleration off
is worse than one that never worked, so:

* the three values are read before anything is written, and the reading is saved
  into `input-settings.json` as `PointerRestore`;
* `Stop()` restores them and then clears the saved reading;
* `Start()` restores *first*, from any reading left behind by a run that crashed,
  before it changes anything itself;
* `SPIF_UPDATEINIFILE` is deliberately **not** passed, only `SPIF_SENDCHANGE`, so
  nothing is written to the registry and even a killed process heals at the next
  sign-in.

The headless checks prove this against the real machine, which is why
`run-checks.ps1` now carries a warning.

---

## 5. Buttons

### The side buttons

X1 and X2 can be bound to any Islet action. They do not become entries in
`ShortcutRegistry` itself, and this is a real limitation rather than an oversight:
`HotKey` is `(HotKeyModifiers, uint VirtualKey)` and is handed straight to
`RegisterHotKey`, which takes keyboard keys. Listing a mouse button there would
mean widening `HotKey` in `Islet.Core`, which this work was told not to touch.

What ships instead: the Input page lists every action in `ShortcutRegistry.Bindings`
plus the palette, and a side button **replays that action's shortcut chord**
through `KeyInjector` — Ctrl, Alt, Shift, Win, then the key. Rebinding the action
on the Shortcuts page moves the button with it, because the button follows the id
and not the keys. An action with no shortcut is listed but disabled, with the
reason, rather than hidden.

### Middle click on a trackpad

Not a three-finger tap. That needs HID digitizer parsing — usage page `0x0D`,
contact counts — and `RawInputWatcher` registers only for the generic mouse usage
page; adding a second device class to satisfy one gesture is a different piece of
work. A left+right chord is not producible on a Precision clickpad at all.

What ships: **hold a chosen modifier (Alt by default) and click, and it becomes a
middle click**. No delay anywhere, because it decides on the modifier that is
already down rather than waiting to see whether a second button arrives. It is a
deliberate substitution and it is labelled as one on the settings page.

### The extra-click filter

A worn microswitch bounces: one physical press, two electrical ones, a few
milliseconds apart. Windows has no filter for it. `ClickFilter` drops a press that
arrives within the threshold of the previous *release* of the same button — per
button, so a bouncing left button does not affect the right one. Default 25 ms,
range 1–200.

Two details that matter:

* a suppressed release does **not** update the last-release time, so a train of
  bounces cannot push the window forward indefinitely and swallow a real click;
* `SuppressedCount` counts presses only, so the number on the settings page is the
  number of clicks the user did not get.

### Keyboard debounce

The same, for a failing key, in `KeyDebounce`: 256 per-key states, default 20 ms,
range 1–100. Auto-repeat — a key-down while that key is already down — always
passes, because holding a key down is not chatter. Out-of-range virtual key codes
pass untouched.

### Programs to leave alone

One list, one program a line, for every mouse feature on this page: reversing,
smooth, linear and sideways scrolling, the side buttons, the middle click and the
extra-click filter. Games are the reason. It is separate from the shorter list under
smooth scrolling, which is for programs that smooth the wheel themselves and should
still have it reversed.

- What counts is the window **under the pointer**, not the one in front.
- For a button it is decided on the **press** and kept for the release, so a drag
  that starts in a game and ends outside it is let through whole.
- The super key still hears about the press. It has to, or a click made while the
  Windows key is held would look like a tap of that key on its own.
- Speed, acceleration and focus-follows-mouse are Windows' own settings for the whole
  desktop. They cannot be left alone for one program, and the list does not say so
  about them.

---

## 6. The Windows key on its own

The brief allowed for this being impossible. It is not, but the reason it works is
the whole design: **nothing is decided on the press**.

The Windows key's press is swallowed and held. Then one of four things happens:

| what happens next | what the module does |
|---|---|
| another key is pressed | injects Win-down, then lets that key through — the combination reaches Windows as itself |
| the key is released quickly, alone | fires Islet's action; Windows never sees the press |
| the key is held past the tap window | hands the whole press back — down and up — so the Start menu opens exactly as it always did |
| a mouse button goes down | hands it back and passes the click |

The third row is the escape hatch, and it is why this cannot leave the key feeling
broken: anything the module did not understand ends with Windows getting the key.
Every swallow queues its replacement **before** it swallows, and if the injector's
queue refuses, the original event is passed through instead. A full queue degrades
to "the Windows key behaves normally", never to a swallowed keystroke.

`SuperKeyWatcher` is a pure state machine with no Win32 in it, so every path
through it is checked headlessly; `KeyboardFilter` is the thin hook that calls it.

**Two residual costs, stated because they are real.** While the press is held
back, `GetAsyncKeyState(VK_LWIN)` reads as up, so an application polling for the
Windows key during those few milliseconds sees it unpressed. And Win+click leaves
a one-queue-hop race between the injected Win-down and the click.

### Driven against the real shell

`harness super` runs it on the real desktop with the real shell listening — the
only way to check that the Start menu does **not** open, which is the central
claim. It opens the Start menu once on purpose, in the escape-hatch case, and
closes it again: a hatch that has never been opened is a claim rather than a fact.
All 15 checks pass, including four letters typed with the feature on arriving as
four letters.

---

## What is **not** verified

Said plainly, because some of it is the central claim.

- **There is no mouse on this machine.** `Get-PnpDevice -Class Mouse` reports one
  device, the ELAN precision touchpad. So the actual discrimination — this event
  is a wheel, that one is the trackpad — **has never been exercised against real
  hardware**. What *is* verified is that the trackpad is correctly identified as a
  touchpad from its device path, and that the classifier produces the right answer
  for both devices when fed recorded sequences.
- **Nobody scrolled the trackpad.** A probe ran for 25 minutes with a hook and
  raw input watching; the only wheel events recorded in that time were injected
  ones, with device handle `0x0`. So the ordering measurement above is of injected
  input, and no physical trackpad scroll has been correlated end to end.
- **The side buttons have never been pressed.** X1 and X2 do not exist on this
  machine. The binding, the chord replay and the queue behaviour are checked
  headlessly; no physical side button has ever reached `MouseFilter`.
- **No switch has ever actually chattered here.** The click filter and the key
  debounce are checked at their boundary values with a synthetic event train. A
  genuinely worn mouse was not available, which is the thing they exist for.
- **The applications that keep their own smoothing were not driven.** Chrome,
  Edge and Word are in the default exclusion list because of what they are known
  to do, and the exclusion *mechanism* was measured live — an excluded window gets
  one event where an included one gets several. But no scroll was performed inside
  Chrome or Word with the module running and judged by eye. The live measurement
  was made in the harness's own WPF window.
- **Cleaning mode has not been driven by hand.** The checks install real hooks and
  prove the lock expires, cancels and survives a throw; the panel is rendered from
  the real window. Nobody has sat in front of it and pressed Esc three times.

### What the live harness now does cover

The wedge described in earlier versions of this file is gone — the machine was
restarted, `probe sendinput` reports `sent 1, error 0` in under 3 ms, and the
harness no longer calls `SendInput` from the hook's own thread. Three live runs
now pass end to end on the real desktop:

| run | checks | what it proves |
|---|---|---|
| `harness wheel` | 14 | swallow-and-replace inverts a real event, five times, re-entering five times rather than twenty-five |
| `harness scroll` | 21 | one notch out as one notch, a three-notch flick spread over 297 ms and arriving as three events totalling 360, an excluded program getting one event instead of several |
| `harness super` | 15 | a lone tap runs Islet's action and the Start menu does not open; Shift+Win+F14 still reaches Windows; a long press opens Start and Escape puts it back; typing is untouched |

`harness scroll` is also where the 624-pixel measurement in §3 came from, and it
still prints it on every run as a `--` note rather than a pass, because it is a
limitation of the approach and not something that was fixed.

---

## Running the parts

```powershell
.\run-checks.ps1                      # 601 headless checks — read its warning first
.\probe\…\Islet.Modules.Input.Probe.exe devices      # what Islet makes of each device
.\probe\…\Islet.Modules.Input.Probe.exe watch        # scroll, then press Enter
.\probe\…\Islet.Modules.Input.Probe.exe blockinput   # does BlockInput work here
.\probe\…\Islet.Modules.Input.Probe.exe sendinput    # is injection wedged
.\harness\…\Islet.Modules.Input.Harness.exe shots    # render the pages to PNG
.\harness\…\Islet.Modules.Input.Harness.exe wheel    # invert a real wheel event
.\harness\…\Islet.Modules.Input.Harness.exe scroll   # flatten and smooth a real scroll
.\harness\…\Islet.Modules.Input.Harness.exe super    # the Windows key, real shell
.\harness\…\Islet.Modules.Input.Harness.exe lock     # lock the real keyboard for 3 s
.\harness\…\Islet.Modules.Input.Harness.exe all      # wheel, scroll, then shots
```

`run-checks.ps1` blocks input for about a second and changes pointer acceleration
and focus-follows-mouse for about a second, restoring both; its own header says
why and exactly what it touches.

The harness injects input. Read `DESKTOP-SAFETY-WARNING.md` in the shared notes
folder first. It re-checks that its own window is both under the pointer and in
the foreground immediately before every injection, and aborts the whole run the
first time it is not. `super` is the exception to "nothing of Windows's own is
triggered": it opens the Start menu once, deliberately, and closes it again. It is
not in `all` for that reason.

---

## In the app

Registered in `App.xaml.cs`. Cleaning mode is also a shortcut, *Start cleaning mode*,
which has no key until somebody chooses one on the Shortcuts page.
`StartCleaning` does not return until input is unlocked. That is deliberate — see
`InputLock` — and it is safe from a shortcut handler, because the thread goes on
pumping inside the nested frame.

The module implements `IConfigurableModule`, so it gets a **Configure…** button in
the settings list with no further wiring. `EnabledByDefault` is `false`: it
installs system-wide hooks and changes which way the screen moves when you scroll,
and neither belongs in a first run nobody consented to.

Nothing else in the host needs changing for the side buttons or the super key.
They read `ShortcutRegistry.Shared.Bindings` and the palette's own `HotKeys` entry
at the moment the page is opened, so whatever the host has registered is what the
drop-downs offer. `Islet.Core` was not modified; the cost of that is the one
stated in §5 — a mouse button cannot appear *on* the Shortcuts page, only on this
one.
