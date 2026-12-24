# Islet: where it stands

Written 20 December 2026, against commit `654ad31` plus the two changes after it.
Everything with a number beside it was measured on this machine — an HP Victus
15-fa1xxx, i5-13420H, 16 GB, RTX 2050, Windows 11 build 26300, single 1920×1080
display at 125%. Anything not measured says so.

---

## 1. Performance

### Startup

The complaint was that Islet takes forever to load. It does not, and the number
that looked bad had a cause worth finding.

| | |
|---|---:|
| Warm start, installed release, median of three | **1,081 ms** |
| …of which before Islet's own first line of code | 243 ms |
| …of which the twelve running modules | 832 ms |
| …of which the Dynamic Island alone | **481 ms** |
| At login, cold, measured from the boot log | ~5,800 ms |
| **First run from any newly written folder** | **12,000–21,000 ms** |

Three separate things, and only one of them is Islet's.

**The 481 ms island is WPF's first-window tax**, not the island's own work. Some
module has to pay it; the island pays it because it is first. Nothing else is
above 52 ms, so there is no hot spot to defer and deferring the island would
only move the cost to whatever came next.

**The ~5.8 s at login is cold pages and contention.** The same code is 1.1 s
warm. At login it competes with espanso, ShareX, Wispr Flow and OneDrive for the
same disk. Islet cannot fix that by being cleverer, only by being smaller.

**The 12–21 s first run is Windows Defender.** Real-time protection, behaviour
monitoring, cloud-delivered protection and block-at-first-sight are all on, and
a freshly written unsigned executable gets scanned with a cloud reputation
lookup before it runs. Three facts establish it rather than assume it:

- A 28 MB framework-dependent build took **18.7 s** on its first run. A 184 MB
  self-contained ReadyToRun build took **17.0 s**. Size is not the variable.
- Copying the identical bytes to a second folder cost **12.4 s** again, so it is
  per new file, not per path reputation.
- Rebuilding and running the same folder costs it again: **21.2 s elapsed before
  the first line of Islet's own code ran**, then 0.9 s for everything after.

The only real fix is an Authenticode signature. A known publisher short-circuits
the reputation check. No build flag touches this, and ReadyToRun bought about
60 ms warm — far less than the packaging notes claim, because those timings were
taken when the solution had seven projects and it now has nineteen.

### Memory

**85 MB private, 25 threads**, installed release, twelve modules, tray only. One
process for the whole suite, which is the structural decision that keeps this
from becoming PowerToys' several hundred megabytes. It is still five times what
espanso needs in Rust to do one of these jobs, and that is the honest price of
WPF plus WinForms.

### What was fixed

- **Islet was hijacking its own startup shortcut.** `IsStale()` treated "points
  at a different copy" as stale and silently repointed it at whatever had just
  run, so every launch from `bin\Release` captured it — which is why this laptop
  had been booting an unoptimised development build for a week. For anyone else
  the same bug is worse: run the portable zip out of Downloads once and the
  installed copy stops starting at login, then stops starting at all when
  Downloads is cleared. Stale now means the target is gone.
- **The release shipped with no `Islet.Sensors.exe`.** A global
  `-p:PublishReadyToRun=true` leaked into the fan probe's child build, whose
  RuntimeIdentifier is cleared on purpose, and NETSDK1191 failed it — so fans and
  temperatures would have silently never worked in a shipped build.
- **Brightness threw on startup in every published build.** `System.Management`
  ships as a portable stub at the root and the real Windows implementation under
  `runtimes\win\lib`; a framework-dependent run resolves the right one through
  deps.json and a self-contained publish does not. Found eight seconds after
  installing a real release for the first time.
- **Startup is now instrumented.** `Log.Phase` and a per-module timer in
  `ModuleHost.Start` mean the next person does not have to rediscover any of this.

---

## 2. Risk

Ordered by what would actually hurt.

### High

**Nothing is code-signed.** Every UAC prompt says "Unknown publisher", SmartScreen
warns on download, and first launch costs 12–21 seconds. This is simultaneously
the biggest trust problem, the biggest performance problem, and the one thing
money fixes: roughly $200–400 a year for a certificate, more for EV.

**The update path downloads and runs code.** It is done carefully — HTTPS to
`api.github.com`, a `.sha256` published beside each asset, refusal to run
anything unchecksummed, and zip entries validated on extraction. But the checksum
lives on the same release as the zip, so it proves the download arrived intact,
not that it came from you. Anyone who can publish a release controls both. Only
signing closes that.

**Three modules can do real damage if they are wrong.** Upkeep deletes files,
behind a hard-coded allowlist with 82 checks on the refusal logic. Game mode
changes the power plan and silences notifications, with a crash-recovery restore
point on disk. The fan helper runs elevated and talks to the BIOS. The guards are
deliberate and tested; the exposure is still real, and all three are off by
default for that reason.

### Medium

**The suite has never run anywhere but this laptop.** 1,872 checks across
thirteen suites pass, CI is written, and **no CI run has ever happened** because
there is no remote. One machine, one GPU, one display, one DPI, one locale. The
software-rendering default was chosen by measurement on an Intel iGPU and may be
the wrong default on a machine where the GPU path helps.

**Nineteen modules, and roughly a quarter have no automated coverage** — most of
the UI, the island, the menu bar, the tray, the quick panel.

**Several paths have never been exercised by a human hand**: dragging a file onto
the shelf, the radial ring chord, watch's picker, a physical keystroke through
text replacement, expansion inside a browser, the now-playing row with a real
track, the two new tray menu items, high contrast on a real high-contrast
desktop, a second monitor, and the Inno Setup installer, which has never been
compiled because Inno Setup is not installed.

**Editing `settings.json` while Islet is running loses.** The app holds settings
in memory and writes them out, so an external edit is overwritten. This bit me
during today's testing and left the Dynamic Island switched off on this machine
for about twenty minutes before I noticed.

### Low, but worth saying

**184 MB for a tray utility** is a lot to ask someone to download. It buys the
promise that it runs with no administrator rights and no runtime to install,
which is the right trade, but it should be stated on the download page rather
than discovered.

**Hooks and permissions read badly to a stranger.** Text replacement installs a
global keyboard hook; clipboard history watches the clipboard; the agents module
reads other processes' command lines. All of it is local, none of it is logged,
and there are three uses of the network in the entire codebase: the update check, off
by default, and since 24 December a speed test and a download of the speech engine for dictation, each of which runs when its button is pressed. Nobody will believe that without being told, and told early.

---

## 3. UI

### What is good

The shell is coherent: one window, a sidebar, custom chrome, and one question
answered per page. Home is genuinely informative — processor, memory, disk and
network as live meters, then GPU, CPU-zone and SSD temperatures, power state and
uptime. The light theme follows Windows live. The focus ring is visible. Every
interactive element but two scroll containers has an accessible name.

### What is wrong

**Two entries in the sidebar appear twice.** "Text replacements" and "Convert"
each sit under both TOOLS and MODULES. The distinction is real — TOOLS is the
tool's own page, MODULES is its on/off switch and settings — but the sidebar does
not say so, and the same word twice in one list reads as a bug.

**The module cards were cut off mid-sentence.** `MaxHeight = 34` clipped two
lines, and WPF does not ellipsize wrapped text when it runs out of height, it
simply chops it. The first screen of the app read "showing the time and",
"Windows caps this at", "notification banners off, and". Descriptions run 76 to
116 characters, so there was no window width at which this looked deliberate.
**Fixed** — the cards grow and every sentence finishes.

**The temperature card prints a raw device string.** "SAMSUNG MZVL81T0HELB-00BH1"
is accurate and unreadable. "SSD" with the model on hover would be kinder.

**The sidebar will not scale.** Nineteen modules already scroll; the next ten
make it unusable. It needs either collapsible groups or a filter box.

**The title bar is mostly empty space** with the app name tucked into the sidebar
rather than the chrome.

---

## 4. How presentable it is

Honestly: the engineering is further along than the presentation.

**Ready.** The code, the measurements, the test suites, the licence, the
publisher metadata, the CI definitions, the installer script, the update
mechanism, the logo.

**Not ready.** Eight module READMEs still read as session-handover notes —
"the user", "what I actually ran", "a harness that deleted the user's files".
Honest and useful to a maintainer; to a stranger they read as internal memos
accidentally published.

An earlier draft of this file said the top-level README had not been written for
someone who had never heard of Islet. That was wrong, and reading it again is
what showed it: the README opens by explaining what the thing is and who it is
for. What it actually lacked was a module table that matched the app — it listed
fourteen modules when there were twenty-three, so the eight newest were invisible
to anyone reading the front page. That is fixed.

What it still lacks is screenshots, and this is a product whose entire pitch is
visual. There is no download page either, and the first thing a download does is
trigger a SmartScreen warning and a twenty-second pause with no explanation.

**The order I would do it in:**

1. Sign the binaries. It fixes the slow first run, the scary warning and the
   "Unknown publisher" prompt in one purchase.
2. Take screenshots and write a README for a stranger.
3. Push, so CI runs for the first time and the updater's real-GitHub path is
   exercised against an actual release.
4. Rewrite the eight module READMEs as documentation.
5. Fix the duplicated sidebar entries and give the sidebar a filter.
6. Find a second monitor, a high-contrast desktop and an AMD machine.

Features are not on that list, and that is the point. Thirty more features on a
codebase nobody else has run will not make this adoptable; the six items above
will.

---

Islet is free and open source. Copyright © 2026 Sahil Nahar. MIT licensed.
