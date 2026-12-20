# Fan speed control

**Status: built, tested, and deliberately not switched on.**

The percentage slider, the max-fans toggle, the watchdog, the temperature
override, the floor and the crash recovery are all written and all covered by
checks. What has not happened is a single BIOS write. No write opcode has ever
been sent to this machine.

That is not caution for its own sake. It is because of one measurement, below.

---

## The finding that stopped it

Three of the five safety properties are read back through BIOS command `0x2D`,
"get fan level": the watchdog proves the fans recovered by watching the level
return, the floor learns what the firmware does by watching the level against
temperature, and the bring-up confirms a commanded level was reached by reading
it back.

On this board, `0x2D` does not report a live fan speed.

Watched for three minutes while an eight-thread load was applied and removed
(`--fan-bringup 0`, full log in `%APPDATA%\Islet\fan-bringup.txt`):

| CPU zone (ACPI TZ01) | GPU | reported fan level |
|---|---|---|
| 52.1 °C | 40.4 °C | 54 / 52 |
| 71.1 °C | 42.6 °C | 53 / 52 |
| **97.1 °C** | 46.7 °C | 54 / 51 |
| **97.1 °C** | 53.4 °C | 53 / 52 |
| 79.1 °C | 52.4 °C | 53 / 52 |
| 55.1 °C | 45.4 °C | 53 / 51 |

The CPU zone moved **45 °C**. The reported fan level moved **three counts**, and
jittered rather than tracked — 52, 53 and 54 were the only values seen in
thirty-four samples. `0x26` "max fan status" answered `01` throughout, which
taken literally says the firmware's maximum-fan flag was set the whole time,
including at idle. Neither reading is a reading.

The most likely explanation, and it fits OmenMon's source: OmenMon gets live fan
rpm from **embedded-controller registers**, not from BIOS WMI. The BIOS
`0x2D`/`0x26` pair looks like static or set-point data on board 8BB2. EC register
access needs a ring-0 driver, WinRing0 is on Microsoft's vulnerable-driver
blocklist, and that is out of scope — so there is no second opinion available on
this machine.

**The consequence: a fan write here is an open loop.** It cannot be confirmed to
have done anything, the recovery after a kill cannot be observed, and the units
of the level byte cannot be checked. Holding a laptop's fans low next to a
discrete GPU with no feedback is the thing everyone was worried about, so the
write path is built and closed rather than built and used.

### It is not a hypothetical problem — it already bit

With the floor learning from `0x2D`, a live run went like this:

```
hold 30   →   {"holding":true,"level":54,"reason":"holding level 54, raised to the automatic floor"}
```

A request for 30 % came back as level 54 — 98 % — reported as a success. The
floor had dutifully learned "the firmware runs at 54 at every temperature" from a
constant, and then raised every request to meet it. A feature that looks like it
is working and does nothing is worse than one that is plainly off, so
`FloorTable.IsCredible` now refuses to use observations until they look like a
curve: the level must move by at least 3 counts across at least a 15 °C span.
After that change the same request logs `Taking the fans: holding level 20`.

---

## What was built

| file | what it is |
|---|---|
| `FanPlan.cs` | The whole decision, pure. No firmware, no clock, no files. Percentage conversion, the limits, the override, the lease, the floor. |
| `FanController.cs` | The loop: re-asserts, watches, logs, writes and clears the restore point, hands back on exit. |
| `Thermals.cs` | The two temperature sources that work here, with staleness handling. |
| `FanRestore.cs` | The restore point and the learned floor, written atomically; plus `fan-control.log`. |
| `FanBringUp.cs` | The staged first conversation with the firmware, stages 0–6. |
| `BiosCalls.cs` | The allowlist, now split into reads and writes. |
| `tests/Checks.cs`, `run-checks.ps1` | 81 checks, no firmware. |
| `run-live-checks.ps1` | 15 checks against the real helper over the real pipe. |

### The allowlist

Widened from "nothing" to **two** opcodes, each because a named feature needs it:

- **`0x2E` set fan level** — the percentage slider. Four bytes:
  `[cpuLevel, gpuLevel, 0, 0]`. `0xFF, 0xFF` is OmenMon's own reset and is how
  this program lets go.
- **`0x27` set max fan** — the max-fans toggle. `[1|0, 0, 0, 0]`. HP's own flag,
  so "maximum" is the firmware's definition rather than ours.

Refused, by name, in `BiosCalls.AllowedWrites`:

- **`0x1A` set fan mode** — plausibly needed to make the EC accept a manual level,
  but OmenMon ships that as an option that is **off** by default, so most boards
  do not need it. It is out because nothing demonstrated this board needs it, and
  because there is no read opcode for the fan mode: writing one changes a
  performance profile — power limits included — with no way to learn what it was
  beforehand and no way to put it back. A fan slider does not get to quietly
  change a CPU power limit.
- **`0x32` set fan table** — would rewrite the firmware's own curve, which is the
  thing the floor rule exists to defer to. OmenMon's source says of it:
  *"Updating the table yields no error but takes no effect … This appears to be a
  desktop-only functionality"*. A write that reports success and may or may not
  have altered a persistent curve is the worst kind to allow.
- **`0x29` set CPU power limit** — not fans.

The gate was split, not removed. `Read` takes only the eight reads, `Write` only
the two writes, and neither will send the other's list — so the 0x2D/0x2E
confusion now needs two mistakes rather than one. A sweep of all 256 opcodes
through both entry points is in the checks.

---

## The five safety properties

### 1. A watchdog — **works, tested**

Three layers, in order of how little they trust this program:

- **The lease.** `hold <percent>` is also a renewal. Islet must keep sending it;
  stop for 15 s and the fans go back to the BIOS. Islet crashing, hanging or
  being killed all look the same to the helper and all end the same way.
- **The restore point.** Written before control is taken, deleted after it is
  handed back. Its presence at startup *means* the last run died holding, and the
  next start hands the fans back before anything else.
- **The exit hook.** `ProcessExit` and `UnhandledException` both hand back.

Tested for real in `run-live-checks.ps1`: the helper is held at a level, killed
with `taskkill /F` (no handler runs), the restore point is confirmed still on
disk, and the next start is confirmed to find it, log it and clear it. Then the
lease is left to expire untouched and the hand-back is confirmed. 15/15 pass.

**What could not be tested: that the fans physically recover.** That needs
`0x2D`, and `0x2D` does not report fan speed here.

**The firmware's own countdown** — the EC restores automatic control by itself
after a period of silence — would be the best layer of all, because it does not
depend on this program being correct. It could not be measured: OmenMon reads and
extends that countdown through an EC register, which needs the ring-0 driver that
is out of scope, and the only way to observe it expiring is `0x2D`.
`--fan-bringup 6` is written and will measure it on a board where `0x2D` works.

### 2. A temperature override that cannot be switched off — **works, tested**

Checked **before** anything the user asked for, including before max fans, and
there is no pipe command, setting or code path that disables it. The limits are
compile-time constants in `ThermalLimits.Hardware`.

**GPU 87 °C.** `nvidia-smi` reports for this RTX 2050, verbatim:

```
GPU Target Temperature Specification : 87 C
GPU Slowdown Temp                    : 97 C
GPU Shutdown Temp                    : 100 C
```

87 is the temperature NVIDIA says this part's cooling is supposed to hold, so
above it the fans are, by the vendor's own definition, not keeping up — with
10 °C still in hand before anything throttles.

**CPU zone 95 °C.** Measured, not published. **This board exposes no ACPI trip
points at all** — `MSAcpi_ThermalZoneTemperature` gives a live
`CurrentTemperature` but no `_PSV` and no `_CRT` — so there was no firmware
number to defer to. Under load the zone was watched reaching **97.1 °C and
stopping there**, twelve samples in a row, then falling back; a second session
measured the same 97.1 °C ceiling independently. The i5-13420H has a 100 °C
Tjmax. 95 sits just under the ceiling the BIOS itself defends, 5 °C from Tjmax.

**Say this plainly in the UI:** on this machine a sustained all-core load reaches
97 °C under the BIOS's *own* fan curve. So during one, the override will fire and
the chosen percentage will not apply. That is the feature working as specified,
not failing — but a user who is not told will think it is broken.

A 30 s latch and an 8 °C hysteresis stop it oscillating across the limit.

### 3. Revert on exit, and recover after a crash — **works, tested**

Covered above and in both check scripts. The restore point is written through the
same temp-write / flush-to-device / rename dance as `AtomicFile`, copied rather
than referenced — the precedent is `PipeNaming.cs`: this process runs as
administrator and its dependency list is kept short enough to read in one go.
The flush is the part that makes it survive a power cut rather than merely a
crash. A half-written restore point is tested, and still means "it was holding".

### 4. Never below the firmware's own floor at load — **built, cannot be learned here**

`FloorTable` learns what the firmware chooses at each temperature by watching it
while the fans are under automatic control, and raises any request to meet it.
It keeps the *highest* level seen in each bucket, is monotonic in temperature, and
ignores observations taken within 15 s of handing back, so it cannot learn its own
output as the firmware's idea.

On this board it will never become credible, because the input is a constant — so
it falls back to a seed curve that rises with temperature and is never below
level 20. That is an honest floor, but it is not *this* firmware's floor. On a
board where `0x2D` works, it becomes one.

### 5. Maximum is always available — **works, tested**

`max on` ignores the percentage entirely, commands `FanPlan.MaxLevel` and sets
HP's own max-fan flag. It beats every percentage from 0 to 100 and is not pulled
down by the floor. It does **not** beat the temperature override — and does not
need to: handing the fans to the BIOS at 90 °C is never worse than max, because
the BIOS will run them at least as hard and can also throttle.

It is still on the lease. Nothing is held for ever.

---

## What it would take to switch on

**It requires a person listening to the fans. There is no software substitute on
this board.** Nothing this program can read — not `0x2D`, not `0x26`, not
HP's sensor classes, which have no instances here — will confirm that a fan write
landed. The only remaining instrument is somebody's ears, and that is a
prerequisite for enabling this, not a nicety.

Pass `--allow-fan-control` to the helper. That is the only change — one flag,
greppable, read in `Program.cs`. But before anyone does:

1. Run `--fan-bringup 2` **while listening to the fans**. It writes the level back
   that `0x2D` already reports, which is as close to a no-op as a write gets. If
   the fans audibly change, `0x2D` is a set-point and the write landed.
2. Run `--fan-bringup 3` (a change upward — the safe direction to be wrong in).
   If the fans get louder, the opcode and its units are understood.
3. Run `--fan-bringup 5` and confirm by ear that `0xFF 0xFF` hands them back.
4. Run `--fan-bringup 6` to find out whether the firmware takes the fans back on
   its own after silence, and how long it takes.

Every stage writes to `%APPDATA%\Islet\fan-bringup.txt`, refuses to start above
75 °C, and hands the fans back when it finishes or throws. **A person who can hear
the fans is the instrument this machine is missing** — that is the one thing I
could not supply, and the reason these are stages to run rather than results to
read.

If step 1 shows nothing happens, the next thing to try is adding `0x1A` back to
`AllowedWrites` and sending a fan mode first. Do that with the evidence attached,
and read the note about power limits above before doing it.

---

## Wiring it into Islet

Nothing in `src/Islet.App/` or `src/Islet.Core/` was touched. These are the lines
to add. **Do not add the UI until the bring-up above has been done** — until then
the slider would move and nothing would happen.

### `src/Islet.Core/Sensors.cs`

The client already connects to the pipe; it needs the new verbs. Alongside
`Read()`:

```csharp
/// <summary>
/// Asks the helper to hold the fans at a percentage — and renews the lease by
/// asking. This MUST be called at least every 5 seconds while a hold is wanted:
/// the helper gives the fans back after 15 seconds of silence, on purpose.
/// </summary>
public static FanControlStatus? Hold(int percent) => Request($"hold {percent}");

/// <summary>Max fans, independent of the percentage. Also renews the lease.</summary>
public static FanControlStatus? MaxFan(bool on) => Request($"max {(on ? "on" : "off")}");

/// <summary>Hand the fans back to the BIOS.</summary>
public static FanControlStatus? Automatic() => Request("auto");

/// <summary>Where things stand. Does NOT renew the lease.</summary>
public static FanControlStatus? ControlStatus() => Request("status");
```

`Request` is the existing `Read()` plumbing with a different verb — **but create
the `StreamWriter` with `new UTF8Encoding(false)`**. A default `StreamWriter`
emits a byte order mark before its first line, the helper sees `"\uFEFFstatus"`,
and the request is rejected. The helper now trims it, but do not rely on that.

The record to deserialise into, mirroring `FanStatus` in the helper:

```csharp
public sealed record FanControlStatus(
    bool Supported, bool Holding, int RequestedPercent, int Level, bool MaxFan,
    bool ThermalOverride, string Reason, double? GpuC, double? CpuZoneC,
    double GpuLimitC, double CpuZoneLimitC, int LeaseSecondsRemaining,
    string FloorEvidence, string? Error);
```

`RequestedPercent` and `Level` are deliberately separate: the floor and the
max-fan toggle both raise the level above the request, and a UI showing only the
level would tell a user their 30 % was 98 %.

### `src/Islet.App/GeneralSettingsView.cs`

The existing fans block is `Card("SENSORS", _showFans, _fanNote, …)` at line 165.
Add a second card below it, in the same style:

```csharp
_fanControl = Check("Choose a fan speed",
    "Sets a ceiling on how hard the fans run, as a percentage. Above 87 °C on the "
    + "GPU or 95 °C on the CPU zone, your choice is dropped and the BIOS takes the "
    + "fans back — that limit is not adjustable. On this machine a long all-core "
    + "load reaches 97 °C under the BIOS's own curve, so expect the percentage to "
    + "stop applying during one.");
_fanControl.Click += (_, _) => OnFanControlChanged();

_fanSlider = new Slider
{
    Minimum = 0, Maximum = 100, Value = _settings.FanPercent,
    TickFrequency = 10, IsSnapToTickEnabled = true,
    Margin = new Thickness(0, 12, 0, 0),
};
_fanSlider.ValueChanged += (_, _) => OnFanPercentChanged();

_maxFans = new Button
{
    Content = "Max fans",
    Style = (Style)Application.Current.FindResource("GhostButton"),
    HorizontalAlignment = HorizontalAlignment.Left,
    Margin = new Thickness(0, 16, 0, 0),
};
_maxFans.Click += (_, _) => OnMaxFansClicked();

_fanControlNote = new TextBlock
{
    Style = (Style)Application.Current.FindResource("Hint"),
    Margin = new Thickness(0, 10, 0, 0),
};

stack.Children.Add(Card("FANS AND TEMPERATURE",
    _fanControl, _fanSlider, _maxFans, _fanControlNote));
```

Three things the UI must do, none of them optional:

1. **Renew the lease.** A timer, every 5 seconds while the tick-box is on, calling
   `Sensors.Hold(percent)`. Not on slider movement only — the hold expires.
2. **Show the override when it fires**, from `ThermalOverride` and `Reason`.
   Otherwise the fans change on their own and nothing says why.
3. **Call `Sensors.Automatic()`** when the tick-box is cleared and from
   `App.xaml.cs` beside the existing `Sensors.Stop()` at line 434.

Settings needs one `int FanPercent` and one `bool FanControlOn`.

---

## Running the checks

```powershell
.\run-checks.ps1        # 81 checks, no firmware, no elevation, safe any time
.\run-live-checks.ps1   # 15 checks, starts the real helper, raises a UAC prompt
```

Neither sends a BIOS write. `run-checks.ps1` deliberately *calls*
`BiosCalls.Write` with every opcode outside the allowlist, because the throw
happens before any WMI connection exists — if one ever stopped throwing it would
reach firmware, so each is asserted individually.
