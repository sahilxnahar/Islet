# Menu bar

A strip across the top of the screen with the machine's vitals on it. It reserves
its own height from the desktop work area through `SHAppBarMessage`, so a
maximised window stops below it rather than hiding behind it.

## How it is put together

| File | What it is |
| --- | --- |
| `MenuBarWindow.xaml(.cs)` | The window and the appbar reservation. Knows nothing about what a readout means. |
| `Readouts.cs` | All the logic that is arithmetic: units, colour bands, formatting, and which readouts belong on the bar. Pure, static, and the only part worth testing. |
| `MetricSampler.cs` | Reads the machine. Cheap sources on the UI thread, dear ones on a background thread with their own cadences. |
| `Peripherals.cs` | Bluetooth: how many devices are connected, and the emptiest battery among them. |
| `ReadoutStrip.cs` | Draws the row, and redraws it without rebuilding it. |
| `MenuBarOptions.cs` | `%APPDATA%\Islet\menubar-settings.json`, plus the one-time migration out of the shared settings. |
| `MenuBarSettingsView.xaml(.cs)` | The settings page. The sixteen readout rows are built from the enum, not written out. |
| `tests\` | Headless checks. `run-checks.ps1`. |
| `preview\` | Development only: shows the real bar and renders it to a PNG. Ships with nothing. |

The split matters. The window is where the Win32 is, the sampler is where the
hardware is, and `Readouts.cs` is where the bugs are — so `Readouts.cs` is pure
and every bit of it is checked without a screen or a sensor.

## Settings, and the one-time migration

What is on the bar lives in `%APPDATA%\Islet\menubar-settings.json`, written
through `Islet.Core.AtomicFile`. Sixteen readouts with a display mode and two
thresholds each is a shape nothing else in the suite carries, and adding a
seventeenth should not change a file every other module reads.

`Islet.Core/Settings.cs` keeps only `MenuBarDisplay` and `MenuBarHeight` — the
window's geometry. Its other `MenuBar*` fields are now read exactly once:

> **An existing bar is preserved.** The first time `MenuBarOptions.Load` runs
> without a `menubar-settings.json`, `MigrateFrom` folds the old shared-settings
> switches into the new file — `MenuBarShowCpu`, `MenuBarShowMemory`,
> `MenuBarShowGpu`, `MenuBarShowDisk`, `MenuBarShowNetwork`, `MenuBarShowBattery`,
> `MenuBarShowDate`, `MenuBarShowClock`, `MenuBarShowLogo`, `MenuBarUse24Hour`
> and `MenuBarUpdateSeconds` (rounded to the nearest offered rate). The single
> old "fans and temperature" switch becomes two, `Fan` and `CpuTemp`. Readouts
> that did not exist before stay **off** — nothing is switched on behind the
> user's back. `Migrated` then records that it happened, so it happens once.

The old fields were left in `Settings.cs` rather than deleted: Core is not this
module's to edit, and Core's own checks assert their defaults.

## What a readout promises

A reading is either a number or nothing. Null never means zero and zero never
means null: a fan at 0 rpm, a network at 0 bytes and a battery at 0% are all real
readings, and a readout that cannot tell them apart from a missing sensor lies.

A readout whose sensor answered nothing is **left out of the row entirely**, not
drawn with a dash in it. That is why `Readouts.Build` returns a list rather than
filling in a fixed set of labels, and it is the single behaviour most worth not
breaking.

## What this machine can actually produce

Measured on the development machine — HP Victus, 12 logical cores, 16 GB,
RTX-class NVIDIA GPU, Samsung NVMe, Windows 11 — with `run-checks.ps1 -Probe`.

| Readout | Here | Source |
| --- | --- | --- |
| CPU load | yes | `GetSystemTimes` |
| CPU temperature | yes, 54 °C | ACPI thermal zone `\_TZ.TZ01` through PDH, unelevated |
| GPU load | yes | `nvidia-smi` |
| GPU temperature | yes, 40 °C | `nvidia-smi` |
| Memory, total in use | yes, 84% / 13.1 GB | `GlobalMemoryStatusEx` |
| Memory, application | yes, 78% / 19.1 GB | commit charge — note it exceeds the 16 GB installed, which is the point |
| Disk usage | yes | `DriveInfo` on the system drive |
| Network | yes | per-adapter IPv4 statistics |
| Fan speed | yes, 5300 rpm | **only while `Islet.Sensors.exe` is running**; it is not started by this module |
| Battery | yes, 100% | `GetSystemPowerStatus` |
| Battery time remaining | **no** | Windows reports −1 on mains; it appears on battery |
| Battery temperature | **no** | this firmware does not implement `BatteryTemperature`; see `Islet.Core/Temperatures.md` |
| Power draw | **no** | charge and discharge rates are both unknown on mains at 100%; it appears on battery |
| Peripheral battery | yes, 63% (iPhone) | `DEVPKEY {104EA319-…} 2` over `BTHENUM` / `BTHLE` |
| Connected devices | yes, 1 | `BluetoothFindFirstDevice` with `fReturnConnected` |

The three that answered nothing are the three that depend on the battery being
in use, plus the one this hardware genuinely does not have. All four stay off
the bar rather than showing a dash, which is the behaviour the checks enforce.

## What a tick costs

`run-checks.ps1` does not measure this; `preview` does:

```
dotnet run --project preview -c Release -- measure 1 120
dotnet run --project preview -c Release -- measure 10 120
```

Every readout switched on, 20 seconds of warm-up discarded, 120 seconds measured,
on the machine above (12 logical cores):

| Build | Rate | CPU time per 120 s | Of one core | Of the machine |
| --- | --- | --- | --- | --- |
| Release | 1 s | 1 281 ms | **1.07%** | 0.089% |
| Release | 10 s | 734 ms | **0.61%** | 0.051% |
| Debug | 1 s | 1 406 ms | 1.17% | 0.098% |
| Debug | 10 s | 906 ms | 0.76% | 0.063% |

A tenfold slower tick buys a 43% saving, not a tenfold one. That is worth
understanding rather than hiding: most of the cost is not the tick. The dear
sensors run on their own schedules — the thermal zone and the fans every two
seconds, the battery every five, the Bluetooth sweep every sixty — and Core
refreshes `nvidia-smi` by spawning a process on its own staleness timer. Slowing
the bar down slows the repaint and the cheap Win32 reads; it does not switch off
the hardware underneath.

So the honest advice in the settings page is that one second costs a little more
than ten, not an order of magnitude more, and that the real saving is switching
off readouts you do not look at.

## Checks

```
.\run-checks.ps1          # 164 headless checks — this is the CI form
.\run-checks.ps1 -Probe   # what this machine's sensors answer right now
```

**The two are separate on purpose, and CI wants the first.** With no arguments
the script runs the headless checks and nothing else: no window, no sensor, no
writes to `%APPDATA%\Islet`, no network, safe while Islet is live, and it exits
non-zero on a failure. The probe is behind the `-Probe` switch because it reads
real hardware and its output depends on what is plugged into the machine, so it
can neither pass nor fail — it is for a person, not for a build. A CI step
should be `pwsh -File src/Islet.Modules.MenuBar/run-checks.ps1` with no switch.

That step is not in `.github/workflows/build.yml` yet; the workflow lists each
module's checks by hand and this module's line still needs adding.

The checks cover the things that are wrong without looking wrong: Celsius and
Fahrenheit in both directions, megabytes and megabits in both directions, every
colour band at and either side of its threshold (on the threshold counts as
having reached it), formatting at zero and at absurd values, a battery estimate
Windows invented, and that an unavailable readout is excluded rather than
rendered empty.
