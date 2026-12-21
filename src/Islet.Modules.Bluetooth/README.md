# Bluetooth on sleep

Disconnects the Bluetooth devices you choose when the machine goes to sleep, and
asks whatever was connected at that moment to come back when it wakes.

The problem is ordinary and annoying. A laptop sleeps with headphones connected.
The headphones stay attached to a machine that is not playing anything, so they
never fall back to the phone, and by mid-afternoon they are flat. Or the reverse:
the machine wakes, silently takes the headset back, and the call you were on goes
quiet.

---

## Registering it

**This module is not registered.** Another session owns the solution file and the
app's start-up, so the four lines below were deliberately not written by the session
that built this. They are the whole of what is needed. (Test projects are not listed
in `Islet.slnx` — none of the other modules' are — so there is nothing to add for
`tests\`.)

In `Islet.slnx`, beside the other modules:

```xml
<Project Path="src/Islet.Modules.Bluetooth/Islet.Modules.Bluetooth.csproj" />
```

In `src/Islet.App/Islet.App.csproj`, with the other module references:

```xml
<ProjectReference Include="..\Islet.Modules.Bluetooth\Islet.Modules.Bluetooth.csproj" />
```

In `src/Islet.App/App.xaml.cs`, with the other module usings:

```csharp
using Islet.Modules.Bluetooth;
```

and beside the other `Register` calls (around line 188, next to `AlertsModule`):

```csharp
_host.Register(new BluetoothModule());
```

Until then it builds and its checks run on their own:

```
dotnet build src\Islet.Modules.Bluetooth\Islet.Modules.Bluetooth.csproj
dotnet run --project src\Islet.Modules.Bluetooth\tests
```

---

## How Windows lets you disconnect a Bluetooth device, and how it does not

This was the part worth settling before any settings page was drawn, because a
switch that silently does nothing is worse than an admitted gap. **Windows has
never shipped a public "disconnect this device" function.** What exists is two
routes, and the choice between them is the most consequential decision in the
module.

### The route that was taken: `IOCTL_BTH_DISCONNECT_DEVICE`

An IOCTL from `bthioctl.h`, which ships in the WDK and not the SDK, so it is spelt
out in `BluetoothRadio.cs` rather than imported:

```
FILE_DEVICE_BLUETOOTH        = 0x41
IOCTL_BTH_DISCONNECT_DEVICE  = CTL_CODE(0x41, 0x03, METHOD_BUFFERED, FILE_ANY_ACCESS)
                             = 0x0041000C
input buffer                 = BTH_ADDR, a bare ULONGLONG
```

It drops the link and **stores nothing**. That is the property that won the
argument, and it is worth being explicit about why.

### The route that was not taken: `BluetoothSetServiceState`

Disabling a device's audio profiles is what most people reach for, and it works.
It was measured working on this machine, unelevated, on 22 Dec 2026 — a round trip
on the paired phone's phonebook profile, each step confirmed by re-reading the
installed-service list rather than assumed:

```
before   : PBAP installed = True   (12 services)
DISABLE  -> ERROR_SUCCESS
after    : PBAP installed = False  (11 services)
ENABLE   -> ERROR_SUCCESS
restored : PBAP installed = True   (12 services)
```

It is still the wrong mechanism here, and the reason is its crash behaviour. It
changes the device's **stored configuration**, so the device is only usable again
once something puts the configuration back. If Islet is killed, or the battery runs
out, or the machine never wakes from that sleep, the user's headset comes back with
its audio profiles uninstalled — which, from where they are standing, is a headset
that has stopped working, with nothing on screen connecting it to a switch they
ticked a fortnight ago. A feature meant to save a little battery should not have
"your headphones are broken" as its failure mode.

With the IOCTL, a process that dies between sleeping and waking leaves the device
reconnecting exactly as it would have if Islet had never been installed.

`BluetoothSetServiceState` is still used, but only in the **enable** direction, as
the reconnect nudge, and only on profiles the device already has. Nothing is ever
disabled by this module.

### It needs no elevation

Measured, not assumed. Running unelevated (`WindowsPrincipal.IsInRole(Administrator)`
→ `False`):

| call | result |
| --- | --- |
| `BluetoothSetServiceState(bogus GUID, DISABLE)` | `ERROR_SERVICE_DOES_NOT_EXIST` (1060) |
| `BluetoothSetServiceState(PBAP, DISABLE)` then `ENABLE` | `ERROR_SUCCESS` both ways |
| `DeviceIoControl(radio, IOCTL_BTH_DISCONNECT_DEVICE, <paired phone>)` | `ERROR_DEVICE_NOT_CONNECTED` (1167) |
| `DeviceIoControl(radio, IOCTL_BTH_DISCONNECT_DEVICE, <bogus address>)` | `ERROR_DEVICE_NOT_CONNECTED` (1167) |

The last two are the important ones. `ERROR_ACCESS_DENIED` is what a rights problem
looks like and it is not what came back; 1167 is an answer about the *device's
state*, which the driver could only have reached after letting us in.

**What this does not prove, and the README will not pretend otherwise:** that the
IOCTL drops a *live* link. No Bluetooth device was connected to this machine at any
point during the work — see "What was never tested" below. The success path of
`Disconnect` has never run.

---

## Where it lives, and why it is a module

Its own module rather than a service in `Islet.Core` with a settings section. Two
reasons, one principled and one practical. It owns a settings page with a device
list, an options file and a power hook, which is the shape of a module and not of a
Core helper. And a Core service would have needed its settings section adding to a
page another session owns, where a module needs three registration lines and no
edits to anybody's files.

| file | what it is |
| --- | --- |
| `BluetoothDevices.cs` | classification — pure, no radio |
| `BluetoothSleepPlan.cs` | who gets disconnected and restored — pure, no radio |
| `BluetoothSleepOptions.cs` | the options record, `bluetooth.json`, and what a file has to survive |
| `BluetoothRadio.cs` | the Win32 half: enumerate, disconnect, nudge |
| `BluetoothSleepService.cs` | the power hook and the orchestration |
| `BluetoothModule.cs` | `IModule` |
| `BluetoothSettingsView.xaml(.cs)` | the page |
| `tests/` | 77 checks, none of which need a radio |

The split between the pure half and the Win32 half is not tidiness. The machine
this was built on has one paired Bluetooth device and it was switched off the whole
time, so a check that went through the real radio would pass on an empty list for
ever and look like coverage.

---

## The power hook

`SystemEvents.PowerModeChanged`, which is the same mechanism
`ClipboardAutoClear` in the clipboard module already uses, and deliberately the same
one rather than a second. .NET's `SystemEvents` already keeps a hidden window
registered for power broadcasts; `PowerModes.Suspend` is `WM_POWERBROADCAST` /
`PBT_APMSUSPEND`, delivered. Registering our own would buy an identical event in
exchange for another window, another pair of P/Invokes and some unregister
bookkeeping to get wrong on shutdown.

Two things differ from the clipboard's handler, both on purpose:

- **No dispatcher hop.** The clipboard marshals to the UI thread because WPF's
  clipboard is STA-only. Nothing here is — the Bluetooth API is plain Win32 and is
  happy on any thread. So the work happens on the thread `SystemEvents` raised it
  on, which also means it cannot be defeated by a UI thread that is already shutting
  down, the one failure that handler has to defend against.
- **The budget is around the work, not the hop.** 1.8 seconds. Windows gives an
  application about two seconds' notice; past that the suspend proceeds without us,
  which is the right outcome. A machine that will not go to sleep is a far worse bug
  than a headset that stayed connected.

The hook is attached only when there is something to do, and detached when there is
not, so unticking the last device really does leave nothing registered.
`HookedForChecks` exists because a leaked `SystemEvents` subscription is invisible
from outside: the module looks stopped and goes on disconnecting devices for the
life of the process.

---

## What is remembered at sleep

**What was actually connected, not what was ticked.** This is the requirement that
shapes the whole design: a headset the user had already switched off before closing
the lid was never disconnected by us, is not in the list, and stays off tomorrow
morning.

The list lives in a field, not a file. Sleeping does not end the process — it
freezes it, and hibernation writes it to disk and brings it back — so the field is
still there on the other side. The case the field does not survive is Islet being
killed while the machine is asleep, and that case costs nothing *precisely because
the disconnect stored nothing*: the devices reconnect the way they always would. A
file would be a durability guarantee for a list that is worthless an hour later, and
one more place the user's hardware addresses are written down.

Only devices we actually dropped are remembered. One we failed to disconnect does
not need bringing back, and recording it would mean nudging something that never
left.

---

## Keyboards and mice

Disconnecting a Bluetooth keyboard on sleep is not a mild inconvenience: it is how
somebody ends up unable to wake their own machine with a keypress. Disconnecting a
mouse achieves nothing anybody wanted. So:

1. **Nothing is ticked by default** and the module is off by default
   (`EnabledByDefault => false`), separately. There is no sensible default here —
   the right answer is "my headphones" and nothing in Windows knows which of your
   devices those are.
2. **A bulk action can never reach one.** The button is called "Tick every audio
   device" rather than "Select all", because it is not a select-all with an
   exception bolted on. `BluetoothSleepPlanner.MayBulkSelect` is where that rule is
   written down.
3. **Ticking one records that you were warned.** `DeviceChoice.InputDeviceConfirmed`
   is set only when the row was showing the keyboard-or-mouse warning at the moment
   the box was clicked.
4. **The guard runs again at the moment of sleep**, against the live
   classification — not trusted from when the box was ticked.

Point 4 is the one that is easy to miss, and it comes from a measurement. **The
class of device is `0x000000` while a device is out of range.** The paired phone on
this machine reported exactly that, because Windows had nothing cached to report.
So a device ticked while it was switched off was ticked while it could not be
classified, and a guard that only ran at ticking time would wave it through for
ever. Checked by `a device that only turns out to be a keyboard later is dropped`.

What saves that case in practice is not the classifier but the **service list**,
which Windows keeps while a device is away — the disconnected phone still reported
all twelve of its profiles. A paired keyboard still reports its HID service from
across the house, and `IsInput` is a union rather than an intersection for exactly
that reason: a device is protected if its kind says input *or* it carries the HID
service. The cost of a false positive is one more warning to read; the cost of a
false negative is a keyboard that cannot wake the machine it is attached to.

---

## Reconnecting is a nudge, and the page says so

There is no "connect" counterpart to the disconnect IOCTL. What exists is
`BluetoothSetServiceState(..., ENABLE)`, which puts a profile back in service and
which does, in the normal course of things, make Windows attempt the connection.
Whether it brings a particular headset back across the room is between Windows and
the headset — and a headset that has since attached itself to a phone will stay
there, which is after all the outcome the user asked for at bedtime.

So it is a separate switch from the disconnect half, because the two have genuinely
different reliability, and somebody who wants the battery saving and is happy to
press the button on their headphones should be able to have the first without the
second. Only profiles the device **already has** are touched, and only from a fixed
list of ones that carry a connection; nothing is added, and a device that never
offered the headset profile does not acquire one here.

The nudge waits `ReconnectDelaySeconds` (6 by default) after the resume event,
because the radio is not ready the instant the machine is.

The settings page shows what the last sleep and wake actually did, and the last
error the driver gave. That is the answer to "a switch that silently does nothing":
it does not stay silent.

---

## Privacy

A device name is the user's own and a hardware address identifies a physical object
they own.

- **Nothing reaches the log but counts and kinds.** Every line this module writes
  is of the form `bluetooth: slept: 2 disconnected, 1 already off`. The skip line
  for a protected device names neither the device nor its address.
- **Addresses are in `bluetooth.json`** — they have to be, since the user's choice
  of devices must survive a restart and the address is what the IOCTL needs. That
  file is in `%APPDATA%\Islet\` and goes nowhere else.
- **Nothing here touches the network**, and no inquiry is ever issued: an inquiry is
  an active scan of the air for devices that are not yours, and this module's entire
  business is with devices you have already paired.

---

## What was proved, and what was not

### Proved on this machine

- `IOCTL_BTH_DISCONNECT_DEVICE` reaches the Bluetooth driver unelevated, with the
  error transcript above.
- `BluetoothSetServiceState` disables and re-enables a profile unelevated, each step
  confirmed by re-reading the service list.
- `BluetoothRadio.Paired(withServices: true)` — the shipped code path — enumerates
  the real paired device, with its real name, its real connection state and its real
  service list.
- The settings page renders offscreen against the real `Islet.App\Theme.xaml` at
  760 × 750, every `StaticResource` resolving.
- **77 checks pass**, and **fourteen deliberate mutations** of the guards each
  produced a red check naming the guarantee it broke — the keyboard guard dropped,
  the stored confirmation inverted, the connected test removed, bulk selection let
  loose on keyboards, the file de-duplication removed, a non-address id let through,
  the HID signal ignored, an unmatched name guessed at. **None was silent.**

### Never tested, because the hardware was not there

**No Bluetooth device was connected to this machine at any point during this work.**
The one paired device is the user's iPhone, last seen 20 Dec, two days before this
was written. There is no headset, no mouse and no keyboard paired. So:

- **The success path of `Disconnect` has never run.** Every call returned
  `ERROR_DEVICE_NOT_CONNECTED`. That the IOCTL is reachable and correctly formed is
  evidenced; that it drops a live link is reasoned from the IOCTL's documented
  purpose, not observed.
- **`NudgeReconnect` has never run at all**, on any device. Its effect is the least
  certain thing in this module and the README has said so twice on purpose.
- **Classic Bluetooth audio — the entire point of the feature — is untested.** No
  headset exists here to disconnect.
- **The keyboard and mouse arms of the classifier** are exercised only by rows
  written by hand. No real HID device has ever been through them. The class-of-device
  bit arithmetic is from the Bluetooth SIG's assigned numbers, not from a device.
- **No sleep-and-wake cycle was performed.** Several other Claude sessions were
  working on this machine at the time and the user was using it; sleeping it to test
  this would have interrupted all of them. The power handler has therefore never been
  raised by Windows, only reasoned about against the clipboard module's working one.

### The gap that is a gap, not an omission

**Bluetooth LE devices are not listed and cannot be disconnected by this module.**

The classic enumeration (`BluetoothFindFirstDevice`) is what gives a list including
devices that are switched off, which is when people set this up. An LE-only device
does not appear in it. On this machine the user's phone appears **twice** — once as
a classic device under its user-chosen name and once as an LE device named "iPhone",
with different addresses — and only the classic half is in the list.

The documented LE route is to release the `BluetoothLEDevice` and its GATT session,
which drops *your process's* connection. That is no use here: a device Windows
itself connected stays connected when we let go of it, because Windows has not. For
a device the user did not connect through Islet — which is all of them — there is
nothing to release.

So LE devices are left out of the list rather than shown with a switch that would do
nothing. Headphones and headsets are unaffected: A2DP and HFP are classic profiles,
so audio devices are classic devices and are listed. The "What is not covered" card
on the settings page says this in the user's words.

Whether `IOCTL_BTH_DISCONNECT_DEVICE` works on an LE link is **unknown** — it could
not be tested, since the LE device was also disconnected throughout. If somebody
later has an LE device to test against, that is the first thing to try, and listing
LE devices becomes a small change here rather than a redesign.
