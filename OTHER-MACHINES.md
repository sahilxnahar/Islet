# Islet on a machine that is not this one

Written 21 December 2026.

Islet has only ever run on one computer: an HP Victus 15, i5-13420H, 16 GB,
RTX 2050, Windows 11 build 26300, **one 1920×1080 display at 125%**, one fixed
drive, a battery that answers every question put to it, two fans behind a vendor
BIOS interface, and a paired iPhone reporting its charge over Bluetooth LE.

Every reading Islet takes, every window it opens and every default it ships was
validated against that. Some of those things were then reasoned about carefully
for other hardware and some were not, and from the outside the two look alike.
This file is the difference between them.

It is in three parts: **what was fixed**, **what is reasoned but has never been
observed**, and **what is still wrong**. The last part is the point. A list of
known faults is more use to somebody downloading this than a page saying it all
works.

---

## The rule the fixes follow

A reading that is absent must never be drawn as a zero.

A dash is honest and looks broken. A confident zero looks fine and is a lie, and
it is the worse of the two because nothing — not the user, not a screenshot, not
a check — can tell it from a real measurement. "0% used on C:" is what a drive
that would not answer looked like, and it is also what a brand-new drive looks
like. "0 KB/s" is what a machine with its Wi-Fi switched off looked like, and it
is also what a quiet network looks like. "Charging" is what a desktop PC with no
battery used to say, because the byte meaning *the firmware cannot tell you* has
the charging bit set.

So, in order of preference:

1. **Leave the thing out.** A machine with no battery gets no battery tile; the
   line at the foot of the dashboard says "on mains, no battery" instead. A
   temperature nothing reports is not a row with a dash in it.
2. **Say what is missing, in words.** "No drive answered." "No network."
   "This board reports no fans." One short line where the number would be.
3. **Never** print a zero, a dash that stays forever, or a stale number.

A module with nothing to report still appears in the sidebar, greyed, with
`UnavailableReason` under it. That rule was already in `IModule`'s own comment
and it is the right one: a feature that silently vanishes reads as a bug in the
install, and the person then has no way to find out why.

---

## Part one: what was fixed

### Readings

| | was | now |
|---|---|---|
| A drive that will not answer | `0% used`, `0 MB free on ` — with nothing after the word "on" | the tile says **No drive answered**, and the headline sentence drops the storage clause rather than making one up |
| A machine with no network adapter up | `0 KB/s`, same as a quiet network | `NetworkSnapshot.HasLink`; the tile says **No network** |
| A machine with no battery | `PercentRemaining` 100 and, on a 255 flag, the word "Charging" | `Power.Describe()` asks about the battery's existence first and returns an empty string, which collapses the whole line |
| A battery estimate over 24 hours | `TimeSpan.Hours` wrapped, so 27h 46m printed as 3h 46m | `(int)TotalHours` |
| More than one drive | only the Windows drive, ever | `DiskAndNetwork.AllDrives()`, fixed drives only, system drive first |
| No audio output device | `MasterVolume()` returns 0, identical to muted | `AudioMixer.HasOutput()` exists for callers to ask first — **the mixer window does not yet ask**, see part three |

`DiskSnapshot.HasReading` and `NetworkSnapshot.HasLink` are the whole mechanism.
They are the question every caller now asks before printing anything, and the
reason the old divide-by-zero guard was not enough on its own: guarding the
division stops a crash and still produces a confident zero.

### Shapes

`Screens.Fit(window, workArea, minWidth, minHeight)` is new: pure rectangle
arithmetic in physical pixels, so any screen shape can be posed to it. The live
version, `Screens.FitToWorkArea(hwnd, …)`, runs at `OnSourceInitialized` — the
first moment at which "which monitor, and how big is its work area" has an
answer — and does nothing on a screen with room.

It is applied to `MainWindow`, `PortsWindow`, `ConvertWindow` and
`ReplacementsWindow`. `WelcomeWindow` gets a `MaxHeight` from the work area
instead, because `SizeToContent="Height"` re-runs on every layout pass and would
undo a resize; its body is now in a `ScrollViewer` with the two buttons in a row
of their own, so capping it scrolls rather than hiding "Get started".

Here is what the check suite measures, by transcribing each window's size from
its XAML and posing it against seven screens. Every row is a window that opened
with its bottom edge, and its resize grip, under the taskbar:

| window | screen | wanted | work area |
|---|---|---|---|
| MainWindow | 1920×1080 at 150% | 1620×1080 | 1920×1020 |
| ConvertWindow | 1920×1080 at 150% | 900×1170 | 1920×1020 |
| ReplacementsWindow | 1920×1080 at 150% | 1470×1050 | 1920×1020 |
| QuickWindow | 1920×1080 at 150% | 600×1080 | 1920×1020 |
| ConvertWindow | **1366×768 at 100%** | 600×780 | 1366×728 |
| ConvertWindow | **1280×800 at 100%** | 600×780 | 1280×760 |

The two in bold are the worst: an ordinary laptop panel at the scaling Windows
itself recommends. 150% on a 1080p screen is what Windows recommends on most
14-inch laptops, so the first four are not exotic either.

On this machine's own screen at 125% the work area is about 1536×784 and every
one of those windows fits with room to spare. That is the whole problem in one
sentence.

### The menu bar

Measured, not reasoned: a real WPF measure pass over the real `ReadoutStrip`
with the real caption font, in `src/Islet.Modules.MenuBar/tests`.

- The **shipped** set of readouts wants **263 DIU**. It fits every screen tested,
  including a 1366×768 panel at 125% where only 1093 DIU exist. No problem.
- **Every readout switched on** wants **1366 DIU**, and the window's grid puts
  them in a column that overflows to the right rather than wrapping. It is 90 DIU
  too wide for a 1366×768 panel at 100%, 176 too wide for this very machine at
  150%, and 376 too wide in portrait. What falls off the right-hand edge is the
  clock, because the clock is last.

So the bar is fine out of the box and a person who ticks everything loses the one
readout they look at. See part three.

---

## Part two: reasoned, never observed

Everything here is written to handle a case, is believed to handle it, and has
**never been watched doing so**. Nothing in this section is a known fault. It is
a list of claims whose evidence is an argument rather than a measurement, and
half an hour on the right machine would move most of them into part one.

### No second monitor has ever been plugged into this computer

`Screens.cs` was written for several monitors and all of it is reasoned. In
particular:

- An island or a menu bar **actually appearing on a secondary screen**. The
  rectangle is what tells `SHAppBarMessage` which monitor to take the strip from,
  and that is documented behaviour, but it has not been watched.
- The `SetWindowPos` hand-off **between two monitors of different scales**, and
  the single repeat pass that follows it. The arithmetic runs at 125% every day;
  the *crossing* never has.
- The unplug → fall back to primary → replug → return cycle **as a live
  sequence**. Each half is checked separately (an absent id resolves to primary, a
  present one to itself) and all three display events are wired and debounced, but
  no monitor has ever been pulled out of this machine.
- `Screens.FitToWorkArea` picking the right monitor when a window straddles two.
  It uses `MONITOR_DEFAULTTONEAREST`, which is the right rule; it has only ever
  had one monitor to be nearest to.

**Would a display being added or removed while Islet is running survive it?**
Reading the code, yes, and for a specific reason: nothing is cached.
`Screens.All()` enumerates every time, HMONITORs are never stored across calls,
and no module writes a window position into settings — so there is no saved
coordinate that can point at a monitor that has gone. The island and the menu bar
both listen for `WM_DISPLAYCHANGE`, `WM_DPICHANGED` and
`SystemEvents.DisplaySettingsChanged`, debounced 300 ms because plugging a
monitor in is a burst of events with half-rearranged work areas in the middle of
it, and `DisplaySettingsChanged` is marshalled back to the UI thread because it
is raised on SystemEvents' own. A saved monitor that is absent resolves to
primary and **the setting is never written back**, so it returns when the dock
does. That is the design. It has not been observed.

### Hardware this machine does not have

- **A machine with no NVIDIA GPU.** `nvidia-smi` is simply absent, `HasNvidiaGpu`
  is false and the GPU row is not added. Reasoned. Not observed. The in-between
  case — the NVIDIA driver installed but the GPU disabled or absent, so
  `nvidia-smi` exists and answers nothing — adds a row with a null value, which
  the dashboard filters out. Also not observed.
- **A board with no fan interface**, which is almost every board. The BIOS calls
  fail, the readings arrive as nulls and `HasFans` is false. Reasoned, and now
  checked against fabricated readings, but never run on such a board.
- **A machine with no Bluetooth radio, or nothing paired.** The accessory sweep
  finds no device nodes carrying the battery property and reports an empty list.
  The pure half is checked against a fixture of the exact 23-node shape the real
  phone produced; the *empty* path has been observed only in the sense that a
  check against an empty list passes, which proves nothing about what the UI does
  with it.
- **An accessory that is not a phone.** `Communication.Phone` is the only
  category arm ever matched against real hardware. Mouse, keyboard, headset and
  controller are classified by code that has never seen one.
- **A drive that is nearly full.** Now exercised with a fabricated 2 TB drive at
  99.95%, which is how the dashboard's "nearly full" and "out of space" wording
  is reached at all. No real drive here has been above 21%.
- **A desktop PC.** Every no-battery path is now driven by `Power.FromRaw` with
  the bytes a desktop answers. No desktop has run this.
- **A machine with no audio output device.** See part three.
- **A high-contrast theme, a 4K panel, a portrait monitor, an ultrawide.** The
  fit arithmetic is posed against all of them; no pixel has been drawn on any.

### Windows this machine has not drawn

The window table in part one is a **transcription of XAML sizes**, not a
measurement of real windows. If somebody changes a size in XAML and not in
`AbsenceChecks.Windows`, the check will cheerfully compare the old number. It
says so where it is written. The honest version of that check would read the
XAML; it does not.

---

## Part three: still wrong

These are faults, not uncertainties. They are listed rather than fixed because
each lives in a file another session is working in, and a change made across
somebody's open edits is how work gets lost in a shared checkout.

**1. Fan speeds are a BIOS level multiplied by 100 and called rpm.**
`SensorServer.Sample` reads `hpqBIntM` command `0x2D` and reports `data[0] * 100`
as `Fan1Rpm`. The fan-control work measured `0x2D` on this board while applying
and removing an eight-thread load: the thermal zone moved 45 °C and the level
moved three counts, jittering rather than tracking. Whatever `0x2D` is on board
8BB2, it is not a live fan speed. The island, the dashboard and the menu bar all
print it with the word "rpm" after it. On this machine that is a confident wrong
number; on another HP board it would be a differently wrong one. Pinned as a
`Known` defect in the Core checks, so a fix shows up there by itself. Full
measurements in `src/Islet.FanProbe/FAN-CONTROL.md`.

**2. The mixer shows 0% on a machine with no audio device.** `MasterVolume()`
returns 0 when there is no default endpoint, which is the same answer it gives
for a machine turned all the way down — and the slider then does nothing when
dragged. `AudioMixer.HasOutput()` now exists; `MixerWindow.Refresh` needs to ask
it and show a line instead of a slider. One line in a file the hot-key sessions
own.

**3. Five windows place themselves on the primary monitor only.** `MixerWindow`,
`QuickWindow`, `ShelfWindow`, `ScratchpadWindow` and TrayTidy's `RevealWindow`
all position with `SystemParameters.WorkArea`, which describes the primary screen
and nothing else. For the three that hang off the tray that is defensible —
Windows 11 keeps the notification area on the primary monitor — but Shelf and
Scratchpad are "stick to the edge of the screen you are working on" windows and
should follow the cursor's monitor. `Overlay.cs` in Snap and `PaletteWindow` both
already do this correctly and are worth copying: find the monitor under the
cursor, fall back to `SystemParameters.WorkArea` only when there is none.

**4. `QuickWindow` and `MixerWindow` can grow past the work area.** Both are
`SizeToContent="Height"` with a `MaxHeight` written in XAML — 720 and 620 — which
at 150% is 1080 and 930 physical pixels against a 1020-pixel work area. Their
positioning already clamps the *top* edge, so the overflow goes off the bottom.
The fix is the one `WelcomeWindow` uses: set `MaxHeight` from the monitor's work
area at `SourceInitialized` rather than writing a number in XAML.

**5. Turning on every menu bar readout pushes the clock off the right-hand
edge** on any screen narrower than about 1456 DIU. Measured: 1366 DIU of
readouts plus roughly 90 of furniture. The settings page could say so — it knows
how many are ticked and the strip knows how wide it wants to be — or the strip
could drop readouts from the left when it does not fit, the way a macOS menu bar
does. Neither exists.

**6. A UAC prompt to be told there are no fans.** On a board with no vendor
interface the dashboard shows "Fan speeds need administrator" and a button; the
person elevates, and then reads "This board reports no fans." There is no cheap
way to know the answer in advance — asking is what finds out — but the button's
wording could be honest that it may come back with nothing.

---

## Running the checks

```
src\Islet.Core\run-checks.ps1                    1013 checks
src\Islet.Modules.MenuBar\run-checks.ps1          205 checks
src\Islet.Modules.TextReplace\run-checks.ps1      199 checks
```

The absence work is `src\Islet.Core\tests\AbsenceChecks.cs` and the
`Fitting a narrow screen` section of the menu bar's checks. All of it is safe to
run while Islet is live: nothing registers a hot key, opens a window, reserves an
appbar or touches the network.

The seams it drives:

| seam | what it fakes |
|---|---|
| `Power.FromRaw` | the five bytes `GetSystemPowerStatus` answers with |
| `DiskAndNetwork.ReadDriveOverride` | what Windows says about one drive, including failing |
| `Screens.Fit` | any screen shape, in physical pixels |
| `Readouts.Build` + a WPF measure pass | how wide the bar wants to be |

**These checks can fail.** Each guard was broken on purpose and the suite went
red before being put back:

| break | result |
|---|---|
| `ChargingFrom` stops excluding the 255 "cannot say" flag | 2 failures, including *255 is not a set of flags, so it is not charging* |
| `HasReading` uses `>=` instead of `>` | 6 failures, including *a drive that will not answer gives no reading* |
| `Screens.Fit` stops clamping the height | 11 failures across the screen-shape and window tables |

One of those breaks was not deliberate. The first version of the drive seam let
an exception out of `DiskAndNetwork.Disk()` — which runs on a once-a-second UI
tick — and the check caught it before it was written down as working.
