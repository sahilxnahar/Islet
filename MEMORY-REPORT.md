# Where Islet's memory goes

Measured on 22 December 2026 on the machine Islet is developed on: HP Victus
15-fa1xxx, i5-13420H, 16 GB, one 1920x1080 display at 125%, Windows 11 Home
build 26300. Against the installed build, not a debug one.

## The short answer: it is lean, and the first measurement said otherwise

A process left idle for eight minutes, having had its window opened and closed:

| | |
|---|---|
| private bytes | **14.7 MB** |
| working set | **59.6 MB** |
| managed heap | **694 KB**, 8,598 objects |

Read three ways that agree — `Get-Process`, `Win32_Process` and the
`\Process(Islet)\Private Bytes` performance counter — and the heap figure comes
from a `dotnet-gcdump` of the live process. For a tray app running fifteen
modules, a Dynamic Island and a global key hook, that is a small footprint.

**An earlier version of this document said 62 MB idle and 121 MB with the window
open, and that closing the window never gave it back. That was wrong**, and the
mistake is worth recording because it is easy to repeat: every one of those
readings was taken within two minutes of the app starting or of pages being
built. Startup churn, jitting and page construction inflate the heap, and the
collector had not yet run. Sample at two minutes and Islet looks like it holds
120 MB; sample at eight and it holds 15.

The code comment in `MainWindow.ReleaseHiddenPages()` saying an ordinary gen2
collection reclaims the released page trees was closer to right than the
measurement that contradicted it. It is optimistic about *how long* — the dip was
not visible at two minutes — but not wrong about the outcome.

## What the window costs while it is open

| state | private | working set |
|---|---|---|
| tray only, shortly after start | 62.6 MB | 140.5 MB |
| window open, first page built | 94.0 MB | 180.0 MB |
| window open, all 26 pages visited | 121.0 MB | 238.9 MB |
| idle, eight minutes later | 14.7 MB | 59.6 MB |

So the window costs roughly 58 MB of private bytes *while it is in use*, and that
is the number to care about if you keep it open. It is not a permanent cost.

## What each page costs to build

Walking all 26 pages one at a time, timing each from the click to the moment the
control count under the window stops changing:

| page | build | private |
|---|---|---|
| Tray tidy | 1216 ms | +2.4 MB |
| Menu bar | 758 ms | **+21.8 MB** |
| Mouse and keyboard | 585 ms | +6.4 MB |
| Alerts | 533 ms | +2.4 MB |
| Text replacements | 523 ms | +3.7 MB |
| Home | 495 ms | +7.3 MB |
| *median of all 26* | **393 ms** | |

Opening the window and getting the first page on screen: 741 ms. Walking every
page once: 11.3 seconds.

Treat any single row of ±5 MB as noise — several rows are negative, which is a
collection landing mid-walk rather than a page handing memory back. The shape of
the table is reliable; individual small rows are not. Build times vary a great
deal between runs: Tray tidy measured 884 ms in one run and 1216 ms in the next.

**Tray tidy has since been fixed** — it was walking Explorer's notification area
through UI Automation synchronously on the UI thread, so the page could not be
drawn until the walk returned. It now appears in 224 ms and fills in afterwards.

The Menu bar page is the remaining one worth looking at: it builds its entire
interface imperatively in C#, a five-column `Grid` per readout, and costs both
the most memory and the second-most time.

## Hardware rendering would make this worse, not better

Islet sets `RenderMode.SoftwareOnly` process-wide. The reasoning recorded in
`Settings.cs` is that the island and the menu bar are layered windows which
Windows composites on the CPU whatever WPF is told, so turning the GPU on loads
the whole graphics driver stack for windows that never ask it for anything. That
reasoning only ever weighed those two surfaces — the main window pays for the
same process-wide setting — so it was worth measuring rather than assuming.

| | software | hardware |
|---|---|---|
| all 26 pages, private | 121.0 MB | **214.6 MB** |
| all 26 pages, working set | 238.9 MB | 348.8 MB |
| window open, first page built | 741 ms | 782 ms |
| median page build | 393 ms | 419 ms |
| worst page build | 1216 ms | 865 ms |

Hardware rendering costs about **94 MB more** and is not faster. The default
stands, now resting on a measurement of this window rather than of the island
alone.

Two caveats. The hardware run's tray-only baseline was contaminated — another
process opened the window during it — so no "cost of the window" row is quoted
for hardware. And the timing differences are inside the run-to-run noise, so
**no claim is made that either mode is faster**; what can be said is that
hardware rendering buys no speed worth 94 MB.

## Measuring this without being misled

Three traps, all of which caught this document at least once:

1. **`Islet.exe --open` starts a second process.** It signals the running copy
   through a named pipe and exits. `Get-Process Islet` may hand you the
   messenger, whose numbers are meaningless. Pin the process by id.
2. **Sample for minutes, not seconds.** Everything above that was wrong came
   from a two-minute horizon.
3. **One Islet at a time.** The single-instance mutex means a second copy
   signals the first and exits, so a measurement script that starts its own
   instance while another is running measures a corpse. A twenty-minute run was
   lost to exactly this and reported 0.0 MB at every sample.

The script is not in the repository: it drives the installed app through UI
Automation and is not a test.

## What is still worth doing

- **The page times above are mostly the measuring tool.** They were taken from
  outside through UI Automation, which walks the whole page each time. Timed from
  inside the process on 24 December 2026, a first visit takes 29 ms at the median of
  31 pages and 129 ms at worst. The memory figures are not affected.
- **The decay curve was never obtained**, only its endpoints: 121 MB shortly
  after a walk, 14.7 MB eight minutes later. Where it falls in between is
  unmeasured.
