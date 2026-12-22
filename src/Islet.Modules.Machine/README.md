# This machine

Islet shows the same switches to everyone, and on any given computer several of
them cannot work. This laptop has one display, so every "which screen?" setting
has exactly one answer. Nothing that plays sound is paired to its Bluetooth
radio. Its board answers the fan call with a number that is not a fan speed. A
desktop would have no battery at all.

A switch that silently does nothing is worse than one that is absent — and a
switch that is absent with no explanation is worse than both, because it reads as
a bug in the install. This module is the two halves of the fix: a service in
`Islet.Core` that works out what the machine can do, and a page that shows what
it found and why.

---

## The two pieces

**`src/Islet.Core/Capabilities/`** — the service. Four files:

| file | what is in it |
|---|---|
| `MachineFacts.cs` | the records: `Support`, `Finding`, `FirmwareIdentity`, `ChassisFacts`, `MachineCapabilities` |
| `Hardware.cs` | the four probes nothing in Islet already had: firmware identity, physical core count, lid and battery bay, display adapters |
| `MachineQuestions.cs` | pure derivation — facts in, answers and feature verdicts out |
| `FanReportSummary.cs` | parsing the elevated fan probe's report |
| `Capabilities.cs` | probe once, cache, cheap re-probe, the two seams |

**`src/Islet.Modules.Machine/`** — the page, plus `MachineProbes.cs`, which fills
the two seams Core cannot reach on its own.

### Where the answers come from

Almost nothing here is a new way of asking. The battery is `Power`, the displays
are `Screens`, memory is `SystemStats`, the drives and the link are
`DiskAndNetwork`, the fans are `Sensors` and the report the elevated probe left
behind, the GPU tool is `Temperatures`, the accessories are `AccessoryBattery` —
every one of them a probe Islet already ran once a second. Four questions had no
answer anywhere and `Hardware.cs` adds them, through two registry keys and two
Win32 calls:

| question | how |
|---|---|
| what the firmware calls this machine | `HKLM\HARDWARE\DESCRIPTION\System\BIOS` |
| how many cores, really | `GetLogicalProcessorInformationEx(RelationProcessorCore)` |
| is there a lid, is there a battery bay | `CallNtPowerInformation(SystemPowerCapabilities)` |
| which display adapters are installed | the display driver class key |

No WMI. WMI answers all four and costs tens of milliseconds a query, holds a
connection, and on a machine with a damaged repository throws from a call that
cannot be made not to throw. The Display module does use WMI for the built-in
panel's brightness, which is exactly why that answer arrives through a seam
rather than being asked a second time here.

**Every `Finding` names the probe that produced it.** That is the point of the
whole exercise: "not supported" with no reason is the thing this replaces.

### Why two seams

`Islet.Core` cannot see a module — modules reference Core, not the other way
round. Two answers already have a careful implementation inside a module: the
classic-Bluetooth enumeration in `Islet.Modules.Bluetooth`, and the WMI and
DDC/CI brightness paths in `Islet.Modules.Display`. Asking again in Core would
mean a second copy of each to keep true. So `Capabilities` exposes two delegates
and this module fills them:

```csharp
Capabilities.BluetoothProbe  = MachineProbes.ReadBluetooth;
Capabilities.BrightnessProbe = MachineProbes.ReadBrightness;
```

Until something registers them the answer is `Support.Unknown` — *not asked* —
and emphatically not `Absent`. A feature hidden over a question nobody put is a
feature that vanished for no reason, and there would be no way to find out why.
That is pinned by a check.

`MachineProbes.Register()` is called from `MachineModule`'s **constructor**, not
from `Start`. The app constructs every module at startup whether or not it
enables it, so the answers exist for the whole process even when this page is
switched off. If registration happened in `Start`, turning this page off would
quietly turn two other modules' answers into Unknown.

---

## What a module calls

One line. The service caches, so asking is cheap after the first time.

```csharp
if (!Capabilities.Current.Answer(MachineQuestion.Battery).IsUsable) { /* no battery tile */ }
```

Richer, for a settings page that wants to grey a row rather than hide it — which
is what `IModule.UnavailableReason` already asks for:

```csharp
var finding = Capabilities.Current.Answer(MachineQuestion.SecondDisplay);
row.IsEnabled = finding.IsUsable;
row.ToolTip   = finding.Detail;     // "One display is attached, so every …"
```

`Capabilities.Rescan()` is the cheap re-ask, for a module that already listens
for `WM_DISPLAYCHANGE` or a dock: it re-reads the displays, the battery, the
drives, the link, the fans and the brightness, and leaves the firmware, the
cores, the lid and the installed adapters alone, because none of those can change
without a reboot. `Capabilities.Refresh()` asks everything again and is what the
page's **Check again** button does. Neither ever raises a UAC prompt.

The call each module would make:

| module | what it would gate | call |
|---|---|---|
| `island` | the battery tile | `Answer(MachineQuestion.Battery)` |
| `island` | the fan readout and its UAC button | `Answer(MachineQuestion.FanReadings)` |
| `island` | the accessory battery tile | `Answer(MachineQuestion.AccessoryBattery)` |
| `island` | the "which screen?" picker | `Answer(MachineQuestion.SecondDisplay)` |
| `island` | rounded corners and Mica | `Answer(MachineQuestion.RoundedCorners)`, `Answer(MachineQuestion.MicaBackdrop)` |
| `menubar` | the battery readout | `Answer(MachineQuestion.Battery)` |
| `menubar` | the network readout | `Answer(MachineQuestion.Network)` |
| `menubar` | the disk readout | `Answer(MachineQuestion.DriveReadings)` |
| `menubar` | the "which screen?" picker | `Answer(MachineQuestion.SecondDisplay)` |
| `display` | the brightness slider, as opposed to the dimming sheet | `Answer(MachineQuestion.AdjustableBrightness)` |
| `bluetooth` | disconnect-before-sleep | `Answer(MachineQuestion.BluetoothRadio)` |
| `bluetooth` | the headphone-wake guard | `Answer(MachineQuestion.BluetoothAudio)` |
| `watch` | the GPU temperature row | `Answer(MachineQuestion.GpuTemperature)` |
| `mixer` | — | nothing here yet; `AudioMixer.HasOutput()` is the existing seam |

**None of those modules has been changed.** Those files belong to other sessions;
this module builds the service and the page, and the hiding comes later. One rule
for whoever does it: `Support.Unknown` is not a no. Hide on `Absent`, grey with
the reason on `NeedsAdministrator` and `Unreliable`, and leave the switch alone on
`Unknown`.

---

## Registering the module

Four places. Two of them — `App.xaml.cs` and `Islet.App.csproj` — are files
several sessions are editing at once, so the exact lines are here rather than
applied.

1. `Islet.slnx` — **done**:

```xml
<Project Path="src/Islet.Modules.Machine/Islet.Modules.Machine.csproj" />
```

2. `src/Islet.App/Islet.App.csproj`, with the other module references:

```xml
<ProjectReference Include="..\Islet.Modules.Machine\Islet.Modules.Machine.csproj" />
```

3. `src/Islet.App/App.xaml.cs`, with the other usings:

```csharp
using Islet.Modules.Machine;
```

4. `src/Islet.App/App.xaml.cs`, in the registration block. Late in the list: it is
   a reference page, not a tool, and it belongs near Upkeep rather than near the
   island.

```csharp
_host.Register(new MachineModule());
```

It needs no hot key, no settings file, no tray entry and no first-run prompt.

---

## Running it

```
src\Islet.Modules.Machine\run-checks.ps1                      191 checks
```

Nothing is probed, no window is opened, nothing is written to `%APPDATA%` and
nothing goes near the network. Safe to run while Islet is live.

The harness shows the page without registering it in the host:

```
dotnet run --project src\Islet.Modules.Machine\harness -- --dump
dotnet run --project src\Islet.Modules.Machine\harness -- --shot page.png --height 1400
dotnet run --project src\Islet.Modules.Machine\harness -- --shot low.png --scroll 2100 --light
```

`--dump` prints every fact and every verdict as text, and is how the service was
checked against this actual laptop.

---

## What was observed, and what was only reasoned

In the spirit of `OTHER-MACHINES.md`, because from the outside the two look alike.

### Observed on this machine

Read back from the real hardware through `--dump` and matched against what the
registry, `powercfg`-adjacent calls and the existing modules say:

- The firmware identity: `HP` / `Victus by HP Gaming Laptop 15-fa1xxx` / board
  `8BB2` version `63.43` / BIOS `F.23` (AMI) dated `03/30/2026`. Confirmed
  against the registry directly.
- The de-duplicating model line. "HP Victus by HP Gaming Laptop" is what the
  naive version prints, and the real value is why that rule exists.
- `8 cores (12 threads)` — four performance cores with hyper-threading and four
  efficiency cores. `Environment.ProcessorCount` is 12 and halving it gives 6,
  which is not a number this machine has anything to do with.
- Lid present, battery bay present → laptop.
- One display; the second-display answer is correctly `Absent`.
- The built-in panel **does** give up a brightness range over WMI, so
  `AdjustableBrightness` is `Present` here.
- Two display adapters, `Intel(R) UHD Graphics` and `NVIDIA GeForce RTX 2050`,
  classified integrated and discrete. Only the Intel one appears as a *display
  device*, which is why the adapters are read from the driver class key rather
  than from `EnumDisplayDevices`.
- `nvidia-smi` is present, so a GPU temperature is readable.
- A battery, at 100%, on mains.
- A Bluetooth radio with one classic pairing, **none of it audio** — the answer
  the page was asked to get right.
- One accessory reporting its own charge.
- One fixed drive, answering.
- The elevated fan probe's real report parsed: ran `2026-12-19 04:21:59`,
  elevated, and the vendor's fan sensor class present but **empty**.

### Reasoned, never observed

Everything below is driven by a `MachineCapabilities` written out by hand in the
checks. It is believed to be right and it has never been watched happening:

- **A desktop.** No battery, no lid, no bay, no Bluetooth, two monitors that will
  not talk DDC/CI. Nothing with no battery has ever run this.
- **A laptop in a dock**, three screens, battery removed — the one case where
  "no battery" and "there is a bay" are both true and the sentence has to change.
- **A board with no fan interface**, which is almost every board.
- **A board nobody has measured**, which must get the benefit of the doubt and a
  UAC prompt rather than a verdict.
- **Windows 10 and Windows 11 21H2**, for the corner and backdrop answers.
- **An AMD or Intel Arc machine.** The whole discrete-versus-integrated
  classification beyond this laptop's two adapters is name matching, checked
  against twenty-two names and zero pieces of hardware.
- **A drive that will not answer.** Fabricated, and the check insists the row
  never prints a zero or a percentage.
- **Nobody registering the seams**, which is the regression the Unknown rule
  exists to stop.

### Known gaps

1. **The discrete/integrated classification is a judgement, not a measurement.**
   Everything else in the service is something a call returned. This one reads a
   driver's name and decides. It is pure and heavily checked, and it will still
   be wrong about some adapter nobody has thought of — which is why an
   unrecognised name is `Unknown` rather than quietly integrated.
2. **"Can the embedded controller accept a fan write" is not answered, because
   nobody has ever sent one.** `FAN-CONTROL.md` is plain that no write opcode has
   been sent to this machine. So `FanControl` reports `Absent` with a reason about
   Islet's own decision rather than claiming the hardware refused. If the brief
   you were working from said "writes are refused", it was wrong in Islet's
   favour: the truth is that reads answer with something untrustworthy and writes
   have never been tried.
3. **Only classic Bluetooth pairings are counted.** A device that has only ever
   paired over LE does not appear. The Bluetooth module's README has the whole
   story; the number reported here is deliberately the one a module could act on.
4. **The board list in `FanLevelIsCredible` has one entry.** Marking a board's
   readings untrustworthy needs somebody to have measured that board. Anything
   unmeasured gets the benefit of the doubt, because the alternative is calling
   every board a liar.
5. **Nothing is hidden yet.** The page tells you what cannot work; the switches
   that cannot work are still drawn. That is the next piece of work and it belongs
   in each module's own files.
