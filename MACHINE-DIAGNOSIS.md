# Why this laptop feels slow — measured, 22 December 2026

HP Victus 15-fa1xxx · i5-13420H (8C/12T, 2.1 GHz base) · 16 GB DDR4-3200 · RTX 2050 ·
Samsung NVMe 953.9 GB · Windows 11 Home SL 26300 · 1920×1080 @ 144 Hz @ 125 %

Everything below was measured on this machine over roughly 40 minutes while it was
doing its normal work (several Claude Code sessions, Edge, a .NET solution being
rebuilt by other sessions). **Nothing was changed.** No setting was altered, nothing
was uninstalled, no startup item was disabled, and Defender's real-time protection
was left on throughout. Two temporary folders were created for timing tests and both
were deleted; one of them lived under `C:\Users\sahil\Projects\.defender-probe-tmp`
and never touched the Islet repository.

---

## The short answer

The machine is not slow because of the disk, the power plan, the GPU, or the network.
All four are fine, and that is measured below rather than assumed.

It is slow because of three things, in this order:

1. **Microsoft Defender's real-time scanning is consuming roughly 40 % of all the CPU
   work this machine does**, and adds about **25 ms to the first read of every freshly
   written file**. On a machine that rebuilds a .NET solution all day, that is enormous.
2. **The machine is out of memory.** Commit charge sits at 92–95 % of its limit, the
   free page list is down to **2 MB**, 1.8 GB has been compressed, and hard page faults
   peak at 43,000 pages/sec. This is what makes app-switching stall.
3. **The CPU hits its thermal ceiling of 97.1 °C in about 20 seconds** of sustained
   load and stays pinned there. The clock loss is modest (~6 %), but there is no
   headroom at all.

Underneath those, the run queue tells the story plainly: over a five-minute sample the
**processor queue length averaged 11.3 and peaked at 74**. On 12 logical CPUs, an
average of 11 means there is essentially always a backlog of threads waiting to run.
That is the number that corresponds to "everything feels like it lags."

---

## 1. Defender real-time scanning — the single largest cost

### What it costs continuously

MsMpEng (the Defender engine) was the top CPU consumer in every sample taken, by a
wide margin:

| sample window | MsMpEng CPU | as % of one core | as % of *all CPU actually consumed* |
|---|---|---|---|
| 314 s | 385.6 core-sec | **122.6 %** | **39.7 %** |
| 45 s | 82.6 core-sec | **182.0 %** | — |
| 60 s | 89.3 core-sec | **147.5 %** | **42.6 %** |

In the 60-second confirmation run the whole machine consumed 209.8 core-seconds of the
726 available; Defender alone was 89.3 of them. It also generated **1,369,571 page
faults in five minutes** — about 4,350/sec, more than any other process on the system.

This is **not** a scheduled scan. The scheduled scan that started at 05:15 was stopped
before completion (event 1002, result 2) and nothing has run since. This is on-access
real-time scanning of live file activity.

### What it costs per file — measured with a control

1,500 freshly written 48 KB `.dll` files in a scratch folder:

| operation | time | per file |
|---|---|---|
| write 1,500 files | 787 ms | 0.52 ms |
| **first read of those files** | **38,874 ms** | **25.92 ms** |
| **re-read the identical files** | **102 ms** | **0.07 ms** |

The files were already in the filesystem cache when read — this is not disk I/O. The
first read costs **370× more than the second read of the same bytes**. The difference
is Defender scanning each file once and then trusting it. Measured directly, the CPU
attributable to scanning that batch was 37.9 core-seconds, i.e. **25.3 ms of Defender
CPU per file** — which matches the 25.9 ms of wall-clock delay almost exactly. The read
is essentially *all* scan time.

### `C:\Users\sahil\Projects` is not excluded

The same probe run inside the Projects folder (in a temporary directory, since deleted):

| | first read | second read |
|---|---|---|
| 600 fresh `.dll` files under `Projects\` | **25.22 ms/file** | 0.12 ms/file |

Identical behaviour. The development tree is fully scanned. A .NET build that touches a
few hundred assemblies is therefore paying somewhere between **10 and 50 seconds of pure
Defender latency per build**, on top of the compile itself.

I could not read the actual exclusion list — `Get-MpPreference` returns
`"N/A: Must be an administrator to view exclusions"` — so this was established
empirically instead. Tamper Protection is on, which matters for any change here.

### What changing it would cost

The standard fix is to exclude build output from real-time scanning. This is a genuine
reduction in protection and worth being precise about:

- **Narrow version (recommended):** exclude only `bin\` and `obj\` directories and the
  compiler processes (`dotnet.exe`, `MSBuild.exe`, `VBCSCompiler.exe`). Source files,
  downloads and NuGet/npm package extraction still get scanned. The hole is that
  anything written into a `bin` or `obj` folder would not be caught on access — and
  build folders are a known place for malware to hide precisely because developers
  exclude them.
- **Broad version:** exclude `C:\Users\sahil\Projects` entirely. Faster, and a
  materially bigger hole — that tree is also where cloned third-party code lands.

Both need an elevated prompt and Tamper Protection will be involved. **I am not
recommending disabling real-time protection, and did not disable it.**

Expected gain: most of the 25 ms/file first-read penalty on build output, and a large
share of the 12–15 % of total machine CPU that Defender is currently burning.

---

## 2. Memory exhaustion — why switching apps stalls

16 GB installed, and it is genuinely full:

| measure | value |
|---|---|
| Commit charge | **21,978 MB of 23,449 MB = 93.7 %** |
| Commit over 5 min | 92.5 % – 95.2 %, never below 92.5 % |
| Available memory | 1,429 – 2,722 MB (mean 2,047) |
| **Free & Zero page list** | **2 MB** |
| Standby cache | 1,911 MB |
| **Memory Compression working set** | **1,815 MB** |
| Memory Compression CPU | 68.7 core-sec / 5 min = 21.8 % of a core |
| Pages Input/sec (hard faults) | mean 5,499, **peak 43,083** |
| **Processor queue length** | **mean 11.35, peak 74** |

A peak of 43,083 pages/sec is about **168 MB/s being read back from disk purely to
service page faults**.

### The subtle part: it is not the pagefile

The pagefile is 7,424 MB allocated with only **447 MB in use** and a peak of 456 MB.
So the machine is *not* swapping anonymous memory in the classic sense. What it is doing
is evicting **file-backed code pages** — EXEs and DLLs — because there is no free memory
to hold them, and then re-reading them from disk the moment you click something. That is
exactly the symptom of "the app was open but took a second to respond." Windows is also
compressing 1.8 GB to avoid worse, and paying ~22 % of a core to do it.

### Where the memory goes

| application family | processes | private bytes |
|---|---|---|
| claude (Claude Code sessions) | 15 | 2,357 MB |
| msedge | 30 | 2,150 MB |
| **msedgewebview2 (almost all WhatsApp Desktop)** | 14 | **1,406 MB** |
| dotnet (builds) | 13 | 1,040 MB |
| Wispr Flow | 11 | 857 MB |
| svchost | 90 | 596 MB |
| MsMpEng (Defender) | 1 | 555 MB |
| **logioptionsplus + agent + LogiPluginService** | 8 | **773 MB** |
| copilotapp | 9 | 432 MB |
| NVIDIA Overlay | 5 | 340 MB |
| audiodg | 1 | 331 MB |
| dwm | 1 | 277 MB |
| GitHubDesktop | 4 | 273 MB |
| OmenCommandCenterBackground | 1 | 249 MB |
| NVDisplay.Container | 2 | 247 MB |
| Blip | 1 | 194 MB |
| Microsoft.CmdPal.UI | 1 | 184 MB |
| MicrosoftSecurityApp | 1 | 144 MB |
| nordsec-threatprotection-service | 1 | 125 MB |
| Flow.Launcher | 1 | 121 MB |

**395 processes and 6,540 threads** are resident.

Roughly **5.8 GB is work you chose** (Claude sessions, Edge, builds). That is the price
of what you run, and it is not a fault. But roughly **4 GB is background utilities**,
and that is the part worth looking at on a 16 GB machine.

### What changing it would cost

- **WhatsApp Desktop — 1,406 MB across 14 WebView processes**, the largest single
  reclaimable block. It has also accumulated 19,669 CPU-seconds (5.5 CPU-hours) since
  it started. Using WhatsApp in a browser tab instead would return most of that. Cost:
  no native notifications, no separate window.
- **Logitech Options+ — 773 MB and 23–30 % of a core** (14.1 core-sec per 60 s in the
  confirmation run; ~94 core-sec per 5 min earlier), plus ~500 MB of disk writes in five
  minutes and 855,000 page faults. That is a startling amount of work for mouse and
  keyboard software. Cost of removing it: per-app button mappings, smooth scrolling,
  Flow between machines, and the point-and-click customisation you presumably installed
  it for. A middle option is keeping the driver but stopping the updater and the agent.
- **copilotapp — 432 MB across 9 processes.** If you do not use Windows Copilot, this is
  free to reclaim. Cost: no Copilot.
- **NVIDIA Overlay 340 MB + Omen Command Center 249 MB + Blip 194 MB.** The NVIDIA
  overlay and Omen hub matter only for gaming and fan/lighting profiles. Note that the
  Omen fan control is already known not to work usefully on this board (see
  `src/Islet.FanProbe/FAN-CONTROL.md`). Cost: no in-game overlay, no Omen hub.
- **Raise the pagefile.** The commit *limit* is 23.4 GB and you are at 93.7 % of it.
  Raising the pagefile from 7.4 GB to, say, 16–24 GB would stop commit-limit pressure
  outright. With 746 GB free on a fast NVMe this costs almost nothing. It does **not**
  add physical RAM and will not stop the hard faulting — it removes a cliff, not the
  squeeze.
- **Add RAM — this is the real fix.** The machine has **two SODIMM slots, both occupied
  by 8 GB Nanya DDR4-3200 modules, and supports 32 GB**. Replacing both with 2×16 GB
  would take it to 32 GB in dual channel and would eliminate this entire category of
  problem. Cost: the price of the memory and opening the laptop.

For reference, and in fairness: **Islet itself is using 25 MB across two processes with
essentially zero CPU.** It is not part of this problem.

---

## 3. Thermal — pinned at the ceiling, but only mildly throttled

Applying a 12-thread load for 90 seconds and sampling the ACPI zone, clocks and the GPU:

| elapsed | CPU zone | % processor performance | throttle reasons |
|---|---|---|---|
| idle | 47.1 – 50.1 °C | 89 – 102 % | 0 |
| +5 s | 71.1 °C | 188.6 % | 0 |
| +20 s | **97.1 °C** | 184.0 % | 0 |
| +30 s … +80 s | **97.1 °C** (9 consecutive samples) | 183 → 177 % | 0 |
| cooldown | 53 – 66 °C | 112 – 179 % | 0 |

Readings:

- The zone reaches **97.1 °C in about 20 seconds and then stops dead there**, holding
  exactly 97.1 °C for the whole load. A plateau that flat is a firmware cap, not a
  coincidence. This independently reproduces what the fan-control session already found.
- **The clock loss is only about 6 %** — 188.6 % of base down to 177.4 %, i.e. roughly
  3.96 GHz down to 3.73 GHz. So the chip is sitting on its thermal limit but still
  holding most of its turbo. This is a real constraint, not a catastrophe.
- **Windows never sees it.** `throttle reasons` stayed 0 and `% passive limit` stayed
  100 % throughout. The capping is done below the OS, so Windows' own throttling
  telemetry reports nothing. Anyone trusting those counters would conclude, wrongly,
  that there is no thermal limit here.
- Separately, during the quieter 5-minute sample, `% processor performance` dipped to a
  **minimum of 76.9 %** — below base clock — so there are moments of deeper slowdown
  than the load test provoked.
- **The GPU is not involved**: 41–48 °C, 1,455 MHz, 7.6–8.0 W throughout.

### What I could not measure

**I cannot tell you whether the fans are working properly.** This board does not report
real fan RPM — the previous fan-control session established that HP BIOS WMI command
`0x2D` returns a constant that does not track temperature at all, and real RPM lives in
embedded-controller registers that need a ring-0 driver. So I cannot distinguish
"97.1 °C because the cooling is dusty or the paste is old" from "97.1 °C because that is
simply where this chassis runs a 45 W-class chip." If the machine is more than a year
old and has never been cleaned, that is the cheap thing to check, and the only way to
confirm it is by ear and by touch.

**Cost of acting:** cleaning the vents is free and reversible; repasting is physical work
and may affect warranty. An undervolt via Intel XTU (the `XTU3SERVICE` driver service is
already installed and running) could buy thermal headroom, but it needs careful testing
for stability and is not something to do blind.

---

## 4. The hypervisor is running for nothing

| | |
|---|---|
| VBS status | **2 = enabled and running** |
| Security services configured | **0** |
| Security services running | **0** |
| HVCI / Memory Integrity | **Enabled = 0 (off)** |
| VirtualMachinePlatform feature | **Enabled** |
| WSL installed | **No** (`wsl --list` → "not installed") |
| Docker | **Not present** |

So the Hyper-V hypervisor is loaded and the whole system runs as a guest on top of it,
but **neither Memory Integrity nor Credential Guard is switched on** — the protections
that would justify the overhead are not active, and nothing installed needs the
virtualization platform either.

**Honest limit on this one:** I did not measure the cost, because measuring it requires
disabling `VirtualMachinePlatform` and rebooting, which I was not going to do on your
daily driver. Published figures for VBS overhead on this class of workload are typically
3–8 %, but that is literature, not a measurement of this machine. Treat it as "probably
a few percent, worth reclaiming, not the main event."

**Cost of turning it off:** you lose the ability to run WSL, Docker Desktop, Windows
Sandbox or the Android subsystem without re-enabling it and rebooting again. If you
expect to want WSL soon, leave it alone.

---

## 5. What starts at login

Boot timings could not be read: **the `Microsoft-Windows-Diagnostics-Performance/Operational`
log does not exist on this machine**, so Windows has no recorded boot or logon durations
to report. Fast Startup (`HiberbootEnabled`) is on, and the last two boots were cold
boots (boot type 0x0). I am not going to estimate boot cost — I would be guessing.

What does start, from every source:

**Run keys (HKLM):** SecurityHealth · RtkAudUService · Everything
**Run keys (HKCU):** HP System Event Utility · **Wispr Flow** · **Google Chrome
(`--startup-foreground-launch`)** · Flow.Launcher
**Startup folder:** Islet · QuickLook · ShareX · **Wispr Flow**
**Scheduled tasks at logon (non-Microsoft):** OmenInstallMonitor · OmenOverlay ·
PowerToys Autorun · 8 Office tasks
**Services:** 92 set to Automatic, **87 running**

Two things stand out:

- **Wispr Flow is registered twice** — once in the HKCU Run key and once in the Startup
  folder. It is running as 11 processes using 857 MB. Worth removing one of the two
  registrations. Cost: none, it is a duplicate.
- **Chrome auto-launches at login**, and Edge is also running 30 processes. Two browser
  engines resident on a memory-starved machine. Cost of removing the Chrome autostart:
  you start Chrome yourself when you want it.

Also resident and worth knowing about: **NordVPN ships three services** (`nordvpn-service`,
`nordsec-threatprotection-service`, `NordUpdaterService`). Threat Protection is a second
content-scanning layer sitting on top of Defender. It was cheap during these samples
(0.2–0.3 core-sec/min, 125 MB), so it is not a headline cost, but it is duplicated
protection you are paying for twice.

`audiodg.exe` is running **205 threads and 331 MB**, which is well outside normal for the
audio engine — the Sonitude APO effects service and Realtek stack are the likely cause.
It cost almost no CPU while watched, so this is a curiosity rather than a finding.

---

## What is NOT wrong — measured, so it can be ruled out

These were all checked precisely because they are the usual suspects. None of them is
the problem:

- **Disk space.** 746.2 GB free of 952.4 GB = **78.4 % free**. Whatever you are being
  told elsewhere about caches eating space, it is not affecting performance.
- **Disk speed.** Samsung `MZVL81T0HELB` NVMe over PCIe, healthy. Average disk queue
  length **0.28** (peak 1.72) and average read latency **0–10 ms, mostly sub-millisecond**,
  across five minutes of real work. The drive is keeping up comfortably.
- **The power plan.** This was the obvious thing to blame and it is innocent. The plan is
  "Balanced", but the Windows 11 power-mode overlay is set to **High Performance Overlay**,
  which is what actually governs. **Maximum processor state is 100 %**, minimum 5 %, and
  **core parking status was 0 throughout** — nothing is parked. The machine is on AC.
- **GPU selection.** Correct hybrid behaviour. The desktop is driven by the **Intel UHD
  iGPU** at 1920×1080 @ 144 Hz; the **RTX 2050 is genuinely idle** — 0 % utilisation,
  0 MiB used, 7.4 W. Nothing is wrongly pinned to the discrete card, and nothing that
  should be on it is stuck on the iGPU.
- **Network.** 0.01 MB/s down, 0.02 MB/s up. Idle.
- **Pagefile thrashing.** Only 447 MB of the 7,424 MB pagefile is in use, peak 456 MB.

One borderline case: **dwm.exe used 58.4 core-seconds over five minutes (18.6 % of a
core)**. That is the compositor driving a 144 Hz panel at 125 % scaling on a weak iGPU
while the CPU is saturated. It is a consequence of the other problems rather than a
cause, but if the desktop still feels sluggish after the memory and Defender fixes,
dropping the panel to 60 Hz is a cheap thing to try. Cost: visibly less smooth motion.

---

## Ranked, by what it actually costs

| # | finding | measured cost | confidence |
|---|---|---|---|
| 1 | Defender real-time scanning of build output | ~40 % of all CPU consumed; 25 ms per first file read; 10–50 s per build | **High** — three CPU samples plus a controlled before/after timing with a 370× ratio |
| 2 | Memory exhaustion | commit 93.7 %, free list 2 MB, 1.8 GB compressed, 43k pages/s peak, run queue mean 11.3 / peak 74 | **High** — sustained over 5 minutes |
| 3 | Thermal ceiling at 97.1 °C | pinned within 20 s; ~6 % clock loss | **High** that it is pinned; the *impact* is real but mild |
| 4 | Logitech Options+ | 773 MB, 23–30 % of a core, 855k page faults / 5 min | **High** |
| 5 | WhatsApp Desktop WebView | 1,406 MB across 14 processes; 5.5 CPU-hours accumulated | **High** |
| 6 | Hypervisor running with HVCI off and nothing using it | likely a few % CPU | **Low** — state confirmed, cost not measured here |
| 7 | Duplicate Wispr Flow autostart, Chrome autostart, copilotapp, NVIDIA Overlay, Omen, Blip | ~1.2 GB combined | **High** on memory, low impact on CPU |

### If you only do two things

Exclude `bin\` and `obj\` from Defender, and get the machine to 32 GB of RAM. Those two
address findings 1 and 2, which together account for most of what you are feeling.

---

## What I could not measure, and why

- **Boot and logon timings.** The Windows boot-performance log does not exist on this
  machine, so there is no recorded data and I did not estimate.
- **Defender's exclusion list.** Requires administrator; established empirically instead.
- **Fan RPM, and therefore whether the cooling is degraded.** The board does not report
  it (see `src/Islet.FanProbe/FAN-CONTROL.md`). The 97.1 °C ceiling is confirmed; its
  *cause* is not.
- **True CPU package temperature.** Lives in MSRs and needs a ring-0 driver. Every
  temperature here is the ACPI `\_TZ.TZ01` zone, labelled "CPU zone" rather than
  "package" for that reason.
- **The real cost of VBS**, which would need a reboot to A/B.
- **Per-process disk latency under a real build.** The samples were taken during normal
  work, which happened to include builds by other sessions, but I did not drive a
  controlled full rebuild — other sessions are editing that repository concurrently and
  I was not going to perturb their work.

A caveat on all of it: this machine was busy with several Claude Code sessions
throughout, which is representative of how you actually use it, but it means every
absolute number here includes that load. The *ratios* — Defender's share of consumed
CPU, the 370× first-read penalty, the commit percentage — are the robust part.
