# Input module

Two things Windows will not do: reverse the wheel on a mouse without reversing the
trackpad with it, and switch the keyboard off for a minute so the screen can be
wiped.

Nothing outside `src\Islet.Modules.Input\` was edited. The module is **not** in
`Islet.slnx` and the app does not reference it; the lines to add are at the bottom
of this file.

```
Islet.Modules.Input.csproj      the module
  NativeMethods.cs              the whole Win32 surface, in one auditable place
  PointingDevices.cs            which raw-input device handles are touchpads
  WheelClassifier.cs            which device a wheel event came from
  RawInputWatcher.cs            WM_INPUT, on a thread of its own
  ScrollInverter.cs             the WH_MOUSE_LL hook, swallow and replace
  WheelInjector.cs              sends the replacements, off the hook thread
  InputLock.cs                  cleaning mode: four independent ways out
  CleaningOverlay.cs            the full-screen countdown panel
  Countdown.cs                  the countdown arithmetic, with no clock of its own
  EscapeSequence.cs             Esc three times, and why it is not a chord
  InputOptions.cs               %APPDATA%\Islet\input-settings.json
  InputSettingsView.cs          the settings page
  InputModule.cs                the IModule
tests\                          156 headless checks, no hardware
probe\                          what this machine actually reports
harness\                        drives the real desktop — read the warning below
run-checks.ps1
```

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
`WheelInjector`'s bounded queue and returns. The replacement goes out a fraction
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
- **The live wheel harness has not completed a clean run.** It got far enough to
  put a correctly signed inverted event into the raw-input log, which is real
  evidence that swallow-and-replace works, but the full run was never finished:
  mouse injection is wedged on this machine (below).
- **Cleaning mode has not been driven by hand.** The checks install real hooks and
  prove the lock expires, cancels and survives a throw; the panel is rendered from
  the real window. Nobody has sat in front of it and pressed Esc three times.

### The state of this machine

Four processes of mine are wedged — three harness runs and one probe — each with a
single thread stuck in the kernel's input path. They cannot be killed; they
survived `TerminateProcess` as husks and still hold their own DLLs open. While
they are there, **`SendInput` of a mouse wheel blocks indefinitely for every
process on the machine**, which `probe sendinput` will confirm in one second.

Real hardware input is unaffected — `GetLastInputInfo` kept advancing throughout —
and nothing else is damaged. **A restart clears it.** After restarting:

```powershell
.\probe\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Input.Probe.exe sendinput
```

should report a fast `sent 1`. Only then is the live harness worth running.

The cause was the first version of the harness calling `SendInput` from the thread
that owned the hook. That is fixed — the harness injects from a worker now, and so
does the module — but the fix does not undo the wedge.

---

## Running the parts

```powershell
.\run-checks.ps1                      # 156 headless checks, ~1 s of blocked input
.\probe\…\Islet.Modules.Input.Probe.exe devices      # what Islet makes of each device
.\probe\…\Islet.Modules.Input.Probe.exe watch        # scroll, then press Enter
.\probe\…\Islet.Modules.Input.Probe.exe blockinput   # does BlockInput work here
.\probe\…\Islet.Modules.Input.Probe.exe sendinput    # is injection wedged
.\harness\…\Islet.Modules.Input.Harness.exe shots    # render the pages to PNG
.\harness\…\Islet.Modules.Input.Harness.exe wheel    # invert a real wheel event
.\harness\…\Islet.Modules.Input.Harness.exe lock     # lock the real keyboard for 3 s
```

The harness injects input. Read `DESKTOP-SAFETY-WARNING.md` in the shared notes
folder first. It re-checks that its own window is both under the pointer and in
the foreground immediately before every injection, and aborts the whole run the
first time it is not.

---

## Wiring it into the host

None of these files were touched; add these lines.

**`Islet.slnx`** — beside the other modules:

```xml
<Project Path="src/Islet.Modules.Input/Islet.Modules.Input.csproj" />
```

**`src\Islet.App\Islet.App.csproj`** — in the `ProjectReference` group:

```xml
<ProjectReference Include="..\Islet.Modules.Input\Islet.Modules.Input.csproj" />
```

**`src\Islet.App\App.xaml.cs`** — the using, with the others:

```csharp
using Islet.Modules.Input;
```

and the registration, beside the other `_host.Register` calls:

```csharp
_host.Register(new InputModule());
```

**`src\Islet.App\App.xaml.cs`**, in `RegisterShortcuts()` — optional, and it ships
with no shortcut until somebody chooses one on the shortcuts page:

```csharp
Bind<InputModule>("input.cleaning", "Tools", "Start cleaning mode", m => m.StartCleaning());
```

`StartCleaning` does not return until input is unlocked. That is deliberate — see
`InputLock` — and it is safe from a shortcut handler, because the thread goes on
pumping inside the nested frame.

The module implements `IConfigurableModule`, so it gets a **Configure…** button in
the settings list with no further wiring. `EnabledByDefault` is `false`: it
installs system-wide hooks and changes which way the screen moves when you scroll,
and neither belongs in a first run nobody consented to.
