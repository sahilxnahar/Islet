# Temperatures on this machine

What this laptop will actually tell us about its own heat, measured rather than
assumed. Every number below was read on the target hardware — HP Victus 15-fa1xxx,
board 8BB2, BIOS F.23, Windows 11 build 26300, i5-13420H + RTX 2050 — on
2026-12-19, by the code in `Temperatures.cs`.

The short version: **three of the four temperature sources work with no
administrator at all**, including a CPU-ish one, and the fourth (battery
temperature) does not exist on this hardware at any privilege level.

## Summary

| Source | Works? | Needs admin? | Idle | Under load |
|---|---|---|---|---|
| GPU — `nvidia-smi` | yes | **no** | 38.6–42.0 °C | 50.9–54.8 °C |
| CPU zone — ACPI `\_TZ.TZ01` via PDH | yes | **no** | 47.1–50.1 °C | **97.1 °C** |
| NVMe composite — `StorageDeviceTemperatureProperty` | yes | **no** | 44–48 °C | 48 °C |
| Battery temperature | **no — hardware does not report it** | n/a | — | — |
| CPU package (on-die DTS) | **no — impossible without a ring-0 driver** | n/a | — | — |
| ACPI zone — `MSAcpi_ThermalZoneTemperature` | yes | **yes** | same zone as the PDH row | — |

Islet gains three live temperatures and a full battery panel without ever raising
a UAC prompt. The elevated helper remains useful only for fans.

---

## 1. GPU — nvidia-smi

Present at `C:\Windows\System32\nvidia-smi.exe` (the driver installs it there; the
old `C:\Program Files\NVIDIA Corporation\NVSMI` path does not exist on this
machine, but the code still checks it for older driver branches).

```
nvidia-smi --query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total,power.draw --format=csv,noheader,nounits
NVIDIA GeForce RTX 2050, 38.75, 0, 0, 4096, 6.44
```

Measured, idle: **38.6–42.0 °C**, 0 % utilisation, 0 of 4096 MiB VRAM, **6.25–6.57 W**.
Under load: **50.9–54.8 °C**, 7.2 W.

No administrator required. Confirmed from a plain, unelevated user token.

**Cost — this is the reason for the cache.** Measured wall time per invocation:

| run | ms |
|---|---|
| 1 (cold) | 1721 |
| 2 | 69 |
| 3 | 59 |
| 4 | 46 |

A cold start is **~1.7 seconds**. Spawning this from a once-a-second UI timer
would be indefensible, so `Temperatures.Gpu` returns a cached sample and never
blocks; a background refresh runs at most every 3 s, only one at a time, and
backs off to 30 s after a failure. `PrimeAsync()` exists so startup can absorb
the cold start once.

Fields this card does **not** report, which the parser turns into `null` rather
than 0:

- `temperature.memory` → `N/A` (no VRAM sensor on a 2050)
- `fan.speed` → `[N/A]` (the GPU fan is on the EC, not the card)

The parser also handles `[N/A]`, `[Not Supported]`, `[Unknown Error]` and bare
`N/A`, a short line, a non-zero exit code, and a hang (killed after 4 s).

## 2. CPU temperature

### What works, unelevated: the ACPI thermal zone through PDH

This is the find worth keeping. `MSAcpi_ThermalZoneTemperature` in `root\wmi`
exposes `\_TZ.TZ01` but refuses a non-administrator:

```
Get-CimInstance -Namespace root\wmi -ClassName MSAcpi_ThermalZoneTemperature
FAILED: Access to a CIM resource was not available to the client.
```

The **same zone**, via the performance counter `Thermal Zone Information`, is
readable by anybody:

```
Win32_PerfFormattedData_Counters_ThermalZoneInformation
Name                     : \_TZ.TZ01
Temperature              : 321          (whole kelvin)
HighPrecisionTemperature : 3212         (deci-kelvin -> 48.05 °C)
PercentPassiveLimit      : 100
ThrottleReasons          : 0
```

`Temperatures.cs` reads it through **pdh.dll**, not WMI, because `Islet.App`
deliberately does not reference `System.Management` (see the comment in
`Islet.App.csproj`). `PdhAddEnglishCounterW` is used so the path keeps working on
a non-English Windows.

**Is it actually the CPU?** It is not the on-die DTS sensor, so it should not be
labelled "CPU package". But it is not a chassis-skin sensor either — it tracks CPU
load closely and reaches temperatures only silicon reaches. Measured, with eight
busy threads:

| moment | zone °C | CPU load |
|---|---|---|
| idle | 67.1 (warm from a previous run) | 28 % |
| +10 s | 74.1 | 85 % |
| +20 s | **97.1** | 88 % |
| +30 s | 97.1 | 97 % |
| load ends, +15 s | 75.1 | 45 % |
| cold idle (separate run) | 47.1–50.1 | low |

From a cold idle of 47 °C to 97 °C under load and back. That is a usable CPU
temperature. Granularity is 1 K (the raw deci-kelvin value always ends in 2).

`ThrottleReasons` and `% Passive Limit` are on the same counter set and are
available for free if Islet ever wants to show thermal throttling.

Cost: ~136–280 ms for the first call (PDH opens its query and enumerates), then
effectively free. The code caches for 900 ms; 100 cached reads measured 0.02 ms
total.

### What is impossible: the real CPU package temperature

There is no unelevated path, and on this board there is no elevated WMI path
either:

- `Win32_PerfFormattedData_Counters_ThermalZoneInformation` — the ACPI zone above,
  not the package sensor.
- `MSAcpi_ThermalZoneTemperature` — same zone, needs admin, one instance only
  (`ACPI\ThermalZone\TZ01_0`).
- `Win32_TemperatureProbe` — **0 instances**. It is a CIM class almost no OEM
  populates, and HP does not.
- `HPBIOS_BIOSNumericSensor` (`root\HP\InstrumentedBIOS`) — **0 instances**.
- HP's `hpqBIntM` BIOS interface, command `0x23` (temperature) — returns **zero**.
  Fans work on this interface; temperature does not.

The genuine package temperature lives in the `IA32_THERM_STATUS` /
`IA32_PACKAGE_THERM_STATUS` MSRs, and reading an MSR is a `RDMSR` instruction,
which is ring 0. Every tool that shows it on Windows — HWiNFO, Core Temp,
LibreHardwareMonitor — ships a signed kernel driver to do it. **WinRing0 is on
Microsoft's vulnerable-driver blocklist and is out of scope for Islet**; so is
inpoutx64 and anything like it. Elevation alone does not help: administrator is
not ring 0.

So: the ACPI zone is the ceiling, and it is a good ceiling. Label it honestly in
the UI — "CPU zone", not "CPU".

## 3. Storage — NVMe temperature

Drive: **SAMSUNG MZVL81T0HELB-00BH1**, 1 TB, NVMe.

**The two WMI routes suggested for this do not work here**, elevated or not:

```
MSStorageDriver_ATAPISmartData       -> The requested operation is not supported.
MSStorageDriver_FailurePredictStatus -> The requested operation is not supported.
Get-StorageReliabilityCounter        -> Access to a CIM resource was not available.
Win32_DiskDrive                      -> works, but carries no temperature field at all
```

`MSStorageDriver_*` are ATA-passthrough classes; this is an NVMe drive, so they
have nothing to say regardless of privilege.

**What does work, with no administrator**, is `IOCTL_STORAGE_QUERY_PROPERTY` with
`StorageDeviceTemperatureProperty` (id 52). The trick is the access mask:

```c
CreateFileW(L"\\\\.\\PhysicalDrive0",
            0,                      /* <-- zero, not GENERIC_READ */
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            NULL, OPEN_EXISTING, 0, NULL);
```

Opening a physical drive for `GENERIC_READ` is privileged and is why most
drive-temperature code demands administrator. Opening it for **no access at all**
still permits metadata IOCTLs. Verified from an unelevated token.

Raw response, 72 bytes:

```
000: 28 00 00 00 48 00 00 00 55 00 55 00 03 00 00 00
016: 00 00 00 00 00 00 00 00 00 00 2C 00 55 00 00 80
032: 01 01 01 00 00 00 00 00 01 00 35 00 EE FE 00 80
048: 01 01 01 00 00 00 00 00 02 00 2C 00 EE FE 00 80
064: 01 01 01 00 00 00 00 00
```

- Version 40, Size 72, CriticalTemperature **85 °C**, WarningTemperature **85 °C**,
  InfoCount **3**
- sensor 0 (composite) = **44 °C**
- sensor 1 = 53 °C
- sensor 2 = 44 °C

**Struct-layout gotcha worth recording.** `STORAGE_TEMPERATURE_INFO`'s fields add
up to 10 bytes, but the driver returns them on a **16-byte stride**
(24-byte header + 3 × 16 = 72, and `Version` = 24 + 16 = 40 confirms it). Parsing
at a 10-byte stride silently yields garbage for sensors past the first — the first
pass of this work did exactly that and produced a plausible-looking `tempC=0` and
a `-32768`. The code therefore derives the stride from `(Size - 24) / InfoCount`
rather than assuming it, and rejects anything outside 10–64 bytes.

Only sensor 0, the composite, is reported. Sensors 1 and 2 are vendor-assigned and
not comparable between drives. `-32768` (`SHRT_MIN`) and `0` are the API's
"not reported" markers and become `null`.

Measured later, warmer: composite **48 °C**. Whole call: **4.75 ms**; cached 10 s.

## 4. Battery

### Temperature: this laptop does not report it

Asked three ways, all unelevated:

1. `root\wmi` class `BatteryTemperature` — the class **exists** but has **zero
   instances**.
2. `IOCTL_BATTERY_QUERY_INFORMATION` with level `BatteryTemperature` (2) —
   returns **`ERROR_INVALID_FUNCTION` (1)**. The battery class driver is saying
   plainly that this battery does not implement that level.
3. Nothing in `Win32_Battery` carries a temperature field.

This is not a permission problem and elevation would not change it: the ACPI
battery object (`ACPI\PNP0C0A\1_0`, HP, LION) has no temperature method to call.
The user asked specifically about **temperature while charging** — the honest
answer is that this hardware never reports battery temperature, charging or not,
and Islet will show nothing there rather than invent a number.

`BatteryReading.TemperatureCelsius` is still queried on every read, because the
one IOCTL is cheap and some batteries do answer it. On this machine it is
permanently `null`.

### Everything else about the battery: all unelevated

| class / API | unelevated | note |
|---|---|---|
| `root\wmi` `BatteryStatus` | **works** | charge/discharge rate, remaining capacity, voltage |
| `root\wmi` `BatteryFullChargedCapacity` | **works** | 47320 mWh |
| `root\wmi` `BatteryCycleCount` | **works** | 242 |
| `root\wmi` `BatteryStaticData` | **fails** | "A general error occurred…" — not implemented here |
| `root\wmi` `BatteryTemperature` | 0 instances | see above |
| `Win32_Battery` | works | but `DesignCapacity` and `FullChargeCapacity` are both **null** |
| `IOCTL_BATTERY_QUERY_INFORMATION` | **works** | **the only source of design capacity on this machine** |

That last row is the point. Design capacity is needed for a health percentage, and
neither `Win32_Battery` nor `BatteryStaticData` will give it up here. The battery
class driver does:

```
BatteryInformation: Capabilities=0x80000000 Chemistry=LION
                    Designed=52552 mWh  FullCharged=47320 mWh  Cycles=242
BatteryStatus:      PowerState=0x1 (on line)  Capacity=47320 mWh
                    Voltage=13085 mV  Rate=0 mW
```

Measured through `Temperatures.cs`:

```
cycleCount    = 242
design        = 52552 mWh
fullCharge    = 47320 mWh
remaining     = 47320 mWh
health        = 90.04 %
charge        = 100 %
volts         = 13.09 V
onAc=True charging=False discharging=False
```

`powercfg /batteryreport /xml` agrees exactly (design 52552, full 47320, 242
cycles) and also runs unelevated — but it spawns a process and writes a file, so
the IOCTL is the right call for a live UI.

**Charge and discharge rate.** `BATTERY_STATUS.Rate` is one signed figure in
milliwatts: positive charges, negative discharges, `0x80000000` means unknown.
`BatteryReading` splits it into two nullable fields so no caller has to remember
the sign. **Not observed non-zero during this work**: the machine stayed on AC at
100 %, where a rate of exactly 0 mW is correct rather than missing. The code
distinguishes the cases — an unknown rate yields `null` on both fields, while a
genuine 0 mW while charging yields `ChargeRateMilliwatts = 0`.

Cost: **32 ms** (SetupDi device enumeration dominates); cached 2 s.

## What Islet does with this

`Temperatures.ReadAll()` returns a list of `TemperatureReading`, each with a name,
a nullable `Celsius`, a `NeedsAdministrator` flag and an `Origin` string. On this
machine, unelevated:

```
NVIDIA GeForce RTX 2050      41.97 C    admin=False <- nvidia-smi
CPU zone                     50.05 C    admin=False <- ACPI \_TZ.TZ01 via pdh.dll
SAMSUNG MZVL81T0HELB-00BH1   48 C       admin=False <- StorageDeviceTemperatureProperty
Battery                      null       admin=False <- IOCTL_BATTERY_QUERY_INFORMATION
ACPI zone (elevated)         null       admin=True  <- MSAcpi_ThermalZoneTemperature via Islet.Sensors.exe
```

Rows with no value are kept, not dropped, so the UI can tell the two kinds of
silence apart: "needs administrator" versus "this hardware has no such sensor".
Pass a `FanReadings` from the elevated helper to `ReadAll` and the last row fills
in; nothing else changes.

No value is ever substituted with zero. `Islet.FanProbe` was not touched — nothing
discovered here needs elevation that the helper does not already provide.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
