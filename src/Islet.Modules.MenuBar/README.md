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
| `Peripherals.cs` | Bluetooth: how many devices are connected, and the emptiest battery among them. Also the USB enumeration, which is SetupAPI and wants keeping off the fast path. |
| `Drives.cs` | Per-drive free space, and per-drive read and write throughput through `IOCTL_DISK_PERFORMANCE`. |
| `ReadoutStrip.cs` | Draws the row, and redraws it without rebuilding it. |
| `MenuBarOptions.cs` | `%APPDATA%\Islet\menubar-settings.json`, plus the one-time migration out of the shared settings. |
| `MenuBarSettingsView.xaml(.cs)` | The settings page. The eighteen readout rows are built from the enum, not written out. |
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
| Disk space, per drive | yes, C: 21% used / 751 GB free | `DriveInfo`, fixed drives only — **one fixed drive on this machine**, so the multi-drive case is correct by construction and unverified here |
| Disk throughput, per drive | yes, C: R 64 KB/s W 338 KB/s | `IOCTL_DISK_PERFORMANCE` on `\\.\C:`, unelevated |
| Network | yes | per-adapter IPv4 statistics |
| Fan speed | yes, 5300 rpm | **only while `Islet.Sensors.exe` is running**; it is not started by this module |
| Battery | yes, 100% | `GetSystemPowerStatus` |
| Battery time remaining | **no** | Windows reports −1 on mains; it appears on battery |
| Battery temperature | **no** | this firmware does not implement `BatteryTemperature`; see `Islet.Core/Temperatures.md` |
| Power draw | **no** | charge and discharge rates are both unknown on mains at 100%; it appears on battery |
| Peripheral battery | yes, 63% (iPhone) | `DEVPKEY {104EA319-…} 2` over `BTHENUM` / `BTHLE` |
| Connected devices | yes, 0–1 | `BluetoothFindFirstDevice` with `fReturnConnected` |
| USB devices | yes, 2 (webcam, Bluetooth radio) | SetupAPI over the `USB` enumerator |

The three that answered nothing are the three that depend on the battery being
in use, plus the one this hardware genuinely does not have. All four stay off
the bar rather than showing a dash, which is the behaviour the checks enforce.

## Per drive, and the devices attached

"Disk 40%" on a machine with an NVMe system drive and a dock attached is the
wrong question answered confidently. Both disk readouts therefore answer **once
per drive**: `DISK` is used space and free bytes, `I/O` is read and write
throughput. With one drive the labels stay the words; with more than one the
label becomes the drive letter, and if labels are switched off the letter moves
into the text instead, because two unlabelled percentages side by side say
nothing about which drive is which.

A drive that stops answering is **not a drive at 0%**. `Drives.Read` skips a
drive that is not ready or that throws rather than substituting zero, so it is
absent from the sample and absent from the bar. The same holds one level down: a
drive whose space reads but whose `IOCTL_DISK_PERFORMANCE` is refused keeps its
`DISK` item and simply has no `I/O` item, and the first tick after start-up has
no rate yet because a rate needs two samples. All of this is in the checks.

**Nothing expensive hangs off the fast path.** The refresh rate the settings page
offers is already a weaker promise than it looks — several dear sensors run on
their own cadences underneath it — and these two readings were built not to make
that worse:

| Reading | Cost | When it runs |
| --- | --- | --- |
| Drive throughput | one `DeviceIoControl` per drive, microseconds | every tick, because a rate needs regular spacing |
| Drive free space | `DriveInfo`, a few hundred microseconds | cached 15 s |
| USB enumeration | SetupAPI, **4–17 ms measured** | event-driven: `WM_DEVICECHANGE` / `DBT_DEVNODES_CHANGED` marks it stale, a background thread rebuilds it, and it re-reads at most every 5 minutes otherwise |

So plugging or unplugging anything updates the count within a tick, and a machine
nobody touches enumerates USB twelve times an hour rather than 3 600.

Two details in `Drives.cs` are load-bearing and easy to undo:

- `CreateFile` on `\\.\C:` asks for **zero desired access**. `IOCTL_DISK_PERFORMANCE`
  does not need read access, and asking for it is what makes the call demand
  elevation.
- `[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]` on
  `DISK_PERFORMANCE`. Without `CharSet.Unicode` the `ByValTStr StorageManagerName[8]`
  field marshals as ANSI, the struct comes out 80 bytes instead of 88, and every
  call fails with `ERROR_INVALID_PARAMETER` (87).

USB enumeration skips hubs and interface collections, and a composite parent
named only "USB Composite Device" or "USB Input Device" borrows the name of a
child found through `DEVPKEY_Device_Parent` — otherwise the list behind the count
is a row of identical placeholders.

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
| Release | 1 s | 1 344 ms | **1.12%** | 0.093% |
| Release | 10 s | 891 ms | **0.74%** | 0.062% |
| Debug | 1 s | 1 047 ms | 0.87% | 0.073% |
| Debug | 10 s | 797 ms | 0.66% | 0.055% |

**Read that table with the spread in mind.** Debug came out *cheaper* than
Release here, which it should not be, and an earlier run of the same Release
measurement — before per-drive and USB existed — gave 1 281 ms and 734 ms. The
run-to-run spread on a laptop that is also doing other things is comfortably
±20%, which is wider than the gap between any two rows. What the measurement
supports is the order of magnitude and nothing finer: **about one per cent of
one core at a one-second tick, and well under a tenth of one per cent of the
machine**. Anyone quoting the third significant figure is quoting noise.

The two new readouts did not move that conclusion. Per-tick they are one
`DeviceIoControl` per drive; everything else about them is cached or
event-driven.

A tenfold slower tick buys roughly a third off, not a tenfold saving. That is worth
understanding rather than hiding: most of the cost is not the tick. The dear
sensors run on their own schedules — the thermal zone and the fans every two
seconds, the battery every five, the Bluetooth sweep every sixty, the USB
enumeration only when the hardware changes — and Core
refreshes `nvidia-smi` by spawning a process on its own staleness timer. Slowing
the bar down slows the repaint and the cheap Win32 reads; it does not switch off
the hardware underneath.

So the honest advice in the settings page is that one second costs a little more
than ten, not an order of magnitude more, and that the real saving is switching
off readouts you do not look at.

## Checks

```
.\run-checks.ps1          # 197 headless checks — this is the CI form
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

The per-drive and USB checks are the same promise in a new place: a drive
missing from the sample produces no item, a drive whose throughput could not be
read keeps its space item and grows no `I/O` item at zero, an idle drive
measured at zero does print, and a USB count of zero prints while a USB count
that was never taken does not.
