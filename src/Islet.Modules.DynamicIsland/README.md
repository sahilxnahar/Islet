# The Dynamic Island

A borderless, always-on-top pill at the top of the screen. It shows the time and the
battery; point at it and it opens into a panel with the date, the CPU and memory
meters, the fans if the elevated helper is running, and whatever is playing.

Everything below the first two sections is about the two things the island learned to
notice on its own: **a finished download** and **a device whose battery is nearly
out**. Both are off until somebody turns them on, and both live in the island's own
settings page rather than a new one.

## What it costs to start

The island is the first window the process creates, so it pays WPF's first-window
tax for the whole app. That is most of its startup number and it is not going
anywhere.

Measured on this machine (one 1920×1080 display, Windows 11 build 26300), by reading
`dynamic-island started in N ms` out of `%APPDATA%\Islet\log.txt` over repeated cold
launches of the same build:

| | n | min | median | max | mean |
|---|---|---|---|---|---|
| Before this work | 6 | 480 | 503 | 551 | 511 ms |
| After, watchers off (the default) | 6 | 487 | 537 | 575 | 527 ms |

Those two were taken an hour apart, and in between the machine picked up three other
sessions building and running things on it. So they were taken again **interleaved**
— one launch of each build, alternating, so that drift slower than a pair cancels —
against two trees differing in nothing but this module's DLL:

| | n | min | median | max | mean |
|---|---|---|---|---|---|
| Before, interleaved | 8 | 485 | 510 | 549 | 512 ms |
| After, interleaved, watchers off | 8 | 484 | 495 | 538 | **500 ms** |
| Before, interleaved | 6 | 482 | 550 | 559 | 522 ms |
| After, interleaved, **both watchers on** | 6 | 486 | 506 | 596 | **519 ms** |

The after column is a hair lower in both pairs, which is not an improvement — it is
what "no measurable change" looks like when the run-to-run spread is 60 ms and the
difference you are hunting is smaller than that. **Startup is unchanged, whether the
watchers are on or off.**

That is not luck. `IslandExtras` is constructed during `Loaded` and then does
nothing for three seconds, on a one-shot timer at `ApplicationIdle` — a priority
that cannot run until WPF has emptied everything else it has queued. When it does
wake up, it reads its settings file on the thread pool rather than on the dispatcher,
because `System.Text.Json`'s first use in a process is tens of milliseconds and there
is no reason for the UI thread to be the one that pays it. By then `module.Start()`
returned long ago and the number in the log was written.

With both watchers off, the only thing that ever happens is one file read, three
seconds after login, on a background thread.

## The slot, and why the notices do not use it

`IslandSurface` is the island's one public extension point: one slot, which the Watch
module fills with a live capture of another window. The Watch module's notes say
plainly that two things wanting that slot is a product decision rather than a
data-structure problem, so this work did not take it.

A notice is a different shape. It belongs to the island itself rather than to another
module, it is transient, it is the *collapsed pill* that shows it rather than the
expanded panel, and nobody is pointing at the island when a download finishes. Going
through the slot would have meant evicting whatever a module had put there in order
to say that a file arrived, and handing it back eight seconds later.

So the island has three visual states instead of two — pill, open panel, and pill
saying something — and `IslandSurface` is untouched. `AnimateShell` reads the state
off two fields and computes width, height, corner radius and which of the three grids
fades in; `SetExpanded` is now a caller rather than the place the animation lives.
Watch's panel still occupies `ExtraSlot`, and a notice while a watch is up adds a row
below it.

---

# 1. A finished download

Watch a folder — the Downloads folder unless you pick another — and say so for a few
seconds when a file finishes arriving, with its name, its size and its own icon.
Point at the island while it is up and the panel offers **Show in folder** and
**Open**.

## "Finished" is the whole problem

A notice that arrives early is worse than one that arrives late and much worse than
one that never arrives, because a half-written file announced as finished looks
exactly like a correct announcement until somebody clicks it. Three things have to be
true before anything is said:

1. **The name is not a partial-download marker.** `.crdownload` (every Chromium
   browser), `.part` (Firefox), `.partial` (pre-Chromium Edge and IE), `.opdownload`
   (Opera), `.download`, `.tmp`, and a handful of download-manager and torrent
   markers. Also anything beginning with `.` or `~`. Checked against the *last*
   extension only, so `report.pdf.crdownload` is skipped and `report.crdownload.pdf`
   — a real file somebody named oddly — is not.

2. **The size and last-write time have not changed for at least a settle period**
   (two seconds). The settle clock restarts from every change, not from when the file
   was first seen, so a file that grows for ten minutes never passes this.

3. **The file can be opened with `FileShare.None`.** This is the test that actually
   decides. A browser holds its output file open from the first byte to the last, so
   while any other handle exists at all — not even a reader is allowed — this fails.

Neither 2 nor 3 is sufficient alone, and the module is built around that. A *stalled*
download has a size that is not moving, so 2 alone would announce it. A Chromium
browser closes and reopens its handle between chunks, so 3 alone would announce a
file mid-download if a check landed in that gap. Requiring both, with a settle period
wider than any chunk boundary, is what closes it.

There is deliberately **no grace path**. If a file settles but stays locked for ever,
it is never announced. That is a missed notice rather than a wrong one, which is the
right direction to fail in.

Nothing that was in the folder when watching began is ever announced — turning this
on does not replay a year of downloads. A file that is deleted and downloaded again
*is* announced again, because the alternative is silently swallowing the second copy.

## How often it looks

A `FileSystemWatcher` for latency and a directory scan for correctness. The watcher
is explicitly **not trusted**: its buffer overruns under load and it drops events
silently when it does, which is documented behaviour and not a bug to work around.
Here a dropped event costs nothing, because the scan is what decides and the watcher
only changes how often it runs.

The scan runs every two seconds while something is in flight — a partial file in the
folder, a candidate being watched towards completion, or a filesystem event in the
last minute — and once a minute otherwise. On a machine nobody is downloading
anything on, that is one `EnumerateFiles` a minute on a background thread. Nothing
here spins and nothing holds a thread.

## Clicking it

A click on the **pill** shows the file in Explorer. Opening is only ever reached
through the **Open** button in the expanded panel.

That asymmetry is deliberate. The file this is about arrived from the internet a
minute ago, and a readout that sits on top of every window on the machine should not
run one on a stray click. Explorer with the file selected does everything a click
could reasonably mean and nothing it could not.

## Browsers this was actually tested against

On this machine, Windows 11 build 26300. **Firefox is not installed here, so its
`.part` pattern was not exercised** — it is in the marker list on documentation, not
on evidence.

**Google Chrome** — two downloads, 22 MB and 26 MB, both from `www.python.org`.
Chrome wrote `<name>.crdownload`, grew it, renamed it at the end and released its
handle. Both were announced exactly once, after completion, with the right size, and
the harness confirmed at the moment of announcement that nobody had the file open:

```
04:22:30.439  file complete on disk
04:22:34.296  island: 'Python-3.13.1.tar.xz' finished downloading (22589692 bytes)

04:23:42.656  file complete on disk
04:23:46.314  island: 'Python-3.12.8.tgz' finished downloading (27078774 bytes)
```

Just under four seconds, both times: the FileSystemWatcher pulls the scan to two
seconds, one pass records the final size and the next one — a settle period later —
announces. The partial file was never announced at any point during either download.

**Microsoft Edge** — one download, 26 MB, same source. Edge wrote
`Unconfirmed 183061.crdownload`, finished writing all 26,521,757 bytes into it, and
then **left it there**, pending a "keep this file" decision. Desktop control was held
by another session throughout this work, so that button was never clicked and
**Edge's own final rename was not observed**. What was observed is the more
interesting half: a fully-downloaded file that Windows and the user do not yet
consider arrived sat in the folder for minutes and was correctly never announced,
because its name is still a marker. Renaming that exact file by hand, with the
watcher running, announced it once, four seconds later. So the rename path is proven
against a real Edge-produced file; Edge performing the rename itself is not.

Chromium browsers all use `.crdownload`, so Edge, Brave, Opera and Vivaldi share
Chrome's tested pattern. That is an inference, and it is written here as one.

---

# 2. A device battery about to die

Warn once, per device, per discharge, when an attached device reports a level at or
below the threshold. Mice, keyboards, headsets, controllers, phones — whatever the
machine has that will say.

## Which API actually returns a number here

Three were tried against the real hardware on this machine. **One returned a number.**

### DEVPKEY_Device_BatteryLevel, through SetupAPI — this is the one

`SetupDiGetClassDevs(DIGCF_ALLCLASSES | DIGCF_PRESENT)`, then one byte property per
device. **1 device out of 209 present devices carried it.**

```
 80%  iPhone   BTHLE\DEV_7BDC489D7F70\7&D7CBBA5&0&7BDC489D7F70
```

Read again an hour later it said **63%**, and again later **63%** — so it is a live
reading that tracks the device, not a value cached once at pairing. It needs no
connection to the device, no pairing dialog, no WinRT, no permissions and no elevation.
It is the same number Windows itself shows under Bluetooth & devices, because it is
literally the property Windows fills in. The whole walk costs **15.5 ms cold and
7.3 ms warm**, on a five-minute timer, on a background thread.

### The HID power device usage pages (0x84, 0x85) — nothing here

Enumerated every HID collection on the machine through the HID device interface GUID,
opened each one, read `HidP_GetCaps`, and looked for a feature report on the power
pages. **Nine collections, none of them on those pages, nothing to read:**

```
page 0x0C usage 0x01   page 0x01 usage 0x80   page 0x01 usage 0x02  (HIDI2C Device)
page 0x01 usage 0x06   page 0xFF00 usage 0x01 page 0x0D usage 0x05  (HIDI2C Device)
page 0x01 usage 0x0C   page 0x0D usage 0x0E   page 0x01 usage 0x0D
-> 9 HID collections, 0 with anything on the power pages.
```

This is an honest negative rather than a failure. This laptop's only HID is its
built-in ELAN I2C touchpad, which is wired into the chassis and has no battery to
report. The route is real and would work for a wireless receiver that exposes it —
it simply has nothing to say on this machine, and it costs a file handle per device
to find that out. **It is not in the shipped path**, because shipping a second
mechanism that returns nothing on the only hardware anyone has tested it against is
how you ship a bug nobody will notice for a year.

### Windows.Devices.Bluetooth and the GATT battery service — found it, could not read it

`BluetoothLEDevice.FromIdAsync`, then `GattServiceUuids.Battery` (0x180F). The
service was **found** — one paired BLE device, one battery service, lookup status
`Success`. The read then threw:

```
- iPhone  (BluetoothLE#BluetoothLE2c:7b:a0:9b:4e:83-7b:dc:48:9d:7f:70)
    connection: Disconnected
    battery service lookup: Success, 1 service(s)
    threw: TaskCanceledException: A task was canceled.
```

Reading a GATT characteristic forces a connection to a device that was sitting
disconnected. A background poll that wakes somebody's phone or headset every five
minutes to ask about its battery is a worse feature than not having the feature —
quite apart from dragging in the 24 MB WinRT projection that the island already goes
out of its way to load lazily for the media session.

Note that the device it could not read was reporting 80% through the SetupAPI
property *at the same moment*, while disconnected. Windows had already asked.

### So: one property, read with the cheapest call that can read it

The probe that produced all three results was a throwaway and is not in the
repository. `harness batteries` reproduces the first one.

## The three rules

**Two consecutive polls before anything fires.** This is what "never warn for a
device that has just been unplugged" comes to in practice: a device that has gone is
simply not in the `DIGCF_PRESENT` list, and a device that has just arrived gets one
quiet poll first. It also means a single bad reading cannot fire anything, which
matters because the number comes from a driver property a device is free to populate
badly.

**Once per discharge, not once per poll.** The warning latches, and un-latches only
when the device comes back up past the threshold **by ten points**, not at the
threshold itself. The margin is the whole trick: a battery sitting on twenty per cent
and wobbling by one would otherwise re-arm and re-fire on its own noise, which is
exactly the interruption pattern that makes people switch a feature off. The ledger
is written to the settings file, because Islet restarts every time the island's
settings are applied and a ledger that lived only in memory would mean a fresh
warning about the same mouse every time somebody ticked a box.

**A device that disappears is forgotten on the second consecutive miss, not the
first.** Bluetooth devices drop off the list for a poll and come back; forgetting on
the first miss would make every blip reset the latch and warn again. When one does
return it starts from nothing, which is right — it may well have been charged while
it was away.

Polled every five minutes, with the first poll fifteen seconds after the island
appears rather than during startup. A battery that is about to run out has been about
to run out for an hour.

## Why it is in the island and not in the Alerts module

`Islet.Modules.Alerts` owns threshold alerting for the processor, temperature and
disk, and the question of whether this belonged there was a real one. It does not,
for two reasons.

Alerts is about **this machine's health** — things that are the user's problem to
solve right now, raised as a tray balloon that interrupts. A peripheral's battery is
not a health problem and does not want a balloon; it wants to be mentioned in
passing. The island, which is already a glanceable readout sitting in the corner of
the eye, is the right surface for "by the way".

Second, Alerts' rules are all *sustained-reading* rules with a duration — the CPU
over 90% for six minutes. A battery level is a step function that moves a few times a
day. Expressing it as a sustain rule would have meant either a duration that means
nothing or a sixth rule shape in a file built around five identical ones.

The system battery is a different matter and is already in both places: the island
shows it, and Alerts can warn on it. Nothing here touches that.

---

## Settings

`%APPDATA%\Islet\island-extras.json`, its own file rather than a corner of
Islet.Core's shared settings — the same reasoning Alerts and tray tidy use. Both
watchers default to off.

```json
{
  "WatchDownloads": false,
  "DownloadFolder": "",
  "WatchDeviceBatteries": false,
  "DeviceBatteryThreshold": 20,
  "WarnedDevices": [],
  "SettleSeconds": 2,
  "BatteryPollMinutes": 5,
  "NoticeSeconds": 8
}
```

An empty `DownloadFolder` means "the Downloads folder, wherever it is now", resolved
through `SHGetKnownFolderPath` rather than `%USERPROFILE%\Downloads`. People move
that folder onto a second drive, and a settings file holding today's path would
quietly watch somewhere that no longer receives anything. Choosing Downloads in the
picker writes the empty string back rather than freezing the path.

`SettleSeconds` is not on the settings page. It is the one number that trades latency
against the risk of announcing a file still being written, and that is not a trade to
hand to someone through a slider. Everything read from the file is clamped, so a
hand-edited copy cannot turn a five-minute poll into a busy loop.

Switching either one on or off restarts the island, which is what starts and stops
the watchers: they belong to the window. The cost is that a download in flight across
a settings change is missed, because the new watcher re-seeds its baseline.

## Checks

`run-checks.ps1` — **106 checks**, about two seconds, no framework, no packages.

Nothing in them opens a window, downloads anything, walks the device list, writes to
`%APPDATA%` or goes near the network. The only writes are into a throwaway folder
under `%TEMP%`, which is deleted again. Safe to run while Islet is live.

They cover the two decisions, because both are wrong in ways nobody notices: the
Chromium rename, a file that grows for minutes, a stalled download whose size is not
moving, a browser letting go of its handle between chunks, every partial-download
marker; and once-per-discharge, the re-arm margin, the unplugged device, the one-poll
Bluetooth blink, and the ledger surviving a restart.

They found one real bug while being written: a device needed *three* consecutive
polls to warn rather than two, because a "have I seen this before" flag was carried
alongside the last reading and the two disagreed whenever a device went away and came
back. The flag is gone; a negative percentage now means "no reading yet", so there is
one fact where there were two that could contradict each other.

## Harness

`harness\` — a separate program, driven by hand, for the things the checks cannot
reach. It sends no keystrokes and clicks nothing; the only window it creates is its
own island. (`DESKTOP-SAFETY-WARNING` in the shared notes is about harnesses that
drive other applications. Nothing here does.)

```
harness downloads [seconds] [folder]   watch a real folder, print what finishes
harness batteries                      what the attached devices report, and how long it took
harness batterywarn [pct] [seconds]    the whole battery chain, threshold forced high enough to fire
harness island [seconds]               a real island with both watchers live
harness shot [file] [folder]           render the island with a notice on it
harness settings [folder]              render the settings page offscreen
```

`batterywarn` exists because the shipped settings file clamps the threshold to 50%
and the only device here that reports anything was at 63%. It builds the real
`DeviceBatteryWatcher` with nothing stubbed and a threshold the settings file would
not allow, which is the only way to exercise the whole chain — SetupAPI walk, thread
hop, warner, notice — against real hardware. It warned once over four polls and wrote
the ledger:

```
[  20.1s] WARNED #1  iPhone — Battery 63% — nearly out
[  20.1s] ledger now: [BTHLE\DEV_7BDC489D7F70\7&D7CBBA5&0&7BDC489D7F70]
[  95.1s] done. 1 warning(s) over roughly 4 poll(s).
```

`settings` is worth its own mode: a mistyped `StaticResource` in a settings page is
not a build error and not a warning — it is an exception thrown the first time
somebody opens that page, weeks later, in a published build. Merging the app's real
`Theme.xaml` and dark palette off disk and laying the page out resolves every one.

## What is not verified

**Nobody has seen this on a real screen.** Desktop control was held by another
session for the whole of this work — every request for it went unanswered — so the
island and its settings page were rendered offscreen with `RenderTargetBitmap`
against the app's real dark palette, loaded from `Islet.App\Theme.Dark.xaml` at
runtime. That proves the layout, the file icon and that every resource resolves. It
does **not** prove the animation between the three states looks right, which is the
one thing about this feature that can only be judged by watching it.

**The full app was never built with this in it.** For the whole of this work the
`Input` and `Snap` modules were mid-edit by other sessions and the solution would not
compile; later the repository's own `Islet.exe` output was locked by another
session's running copy. Every measurement and every live test above was therefore
done against `Islet.App` built into a separate output folder, and the island module
alone. The module, its checks and its harness all build clean.

**Edge's own rename was not observed**, as described above.

**Firefox was not tested** — it is not installed here.

**No device has actually run out of battery.** The warning rules are checked on
paper, where a battery can be made to do anything, and the chain between them is
checked against the real iPhone with the threshold forced. A genuine low-battery
mouse has never been near this code.

**Two notices arriving within the notice period** replaces the first rather than
queueing. The island is 340 pixels of pill, not a notification area. That is a
decision, not an omission, but nobody has seen it happen.

---

# 3. Reaching the island without a mouse

The island expands when you point at it. Someone who navigates by keyboard cannot
point, so until now the clock, the battery, the CPU and memory meters, the fan
line, the transport controls and every notice were unreachable — not awkward to
reach, unreachable. It is the signature feature of the suite and it was invisible
to a whole class of user.

## Why it is not simply focusable

The island carries `WS_EX_NOACTIVATE` for a reason written in the code: without
it, the pointer brushing a permanently topmost window pulls the keyboard out of
whatever is being typed into. Making the island focusable in any automatic way —
on hover, on click, on appearing — trades one group's problem for everybody's.

So the island is reachable only when somebody asks for it by name. The
`island.focus` shortcut ships **bound to nothing**, like every shortcut added
since the registry existed, and the shortcuts page is where it gets a key.
Pressing it:

* takes `WS_EX_NOACTIVATE` off, for exactly as long as the keyboard is here;
* brings the island back if auto-hide has slid it away, and expands it, which is
  the same state hovering produces;
* puts a visible ring on the shell, because keyboard-only is not the same as
  blind;
* puts focus on the shell itself, whose automation name is the whole island in
  one sentence.

Escape puts all of that back and returns the foreground to the window it came
from. **Returning it is the point.** A feature that takes the keyboard and does
not give it back is worse than one that cannot be reached.

`Deactivated` releases it too, without restoring the foreground: if something
else has taken the foreground already, handing it to a third window would be
taking it from whoever just got it.

## The tab ring

`KeyboardNavigation.TabNavigation="Cycle"` sits on the grid *above* the shell,
not on the shell. A container that cycles its own children never hands focus
back to itself, so with it on the shell the summary would have been reachable
once and never again. Cycling, rather than letting Tab walk off the end, is
because there is nowhere to walk to: the island is a tool window and is not in
Alt+Tab, so focus leaving it goes somewhere the person cannot see.

Six stops, in order, when everything is showing:

```
Border  Dynamic Island. Time 12:48. Date Sunday, 20 December. Battery 100
        percent. Plugged in. Processor 20 percent in use. Memory 13.1 GB in use
        of 15.6 GB. Press Escape to go back.
Button  Previous track
Button  Play                 (Pause while something is playing)
Button  Next track
Button  Show in folder       (only while a notice about a file is up)
Button  Open
```

The transport buttons had ToolTips and nothing else. A ToolTip is not an
accessible name — WPF derives no name from one — and the content of those
buttons is a private-use codepoint, which Narrator reads as nothing or as a
number. They are named now, and the play button's name follows its glyph: both
say what pressing it will do rather than what is happening.

## Readings, not numbers

Every readout carries its own name with the unit spelled out, because the
visible label is a separate element from the value and a screen reader reading
the value alone gets `63%` with nothing to attach it to:

| on screen | announced |
|---|---|
| `12:48` | Time 12:48 |
| `63%` | Battery 63 percent |
| `2h 10m left` | 2 hours 10 minutes left |
| `23%` under "CPU" | Processor 23 percent in use |
| `9.4 GB of 15.6 GB` | Memory 9.4 GB in use of 15.6 GB |
| `Fans 2400 / 2300 rpm · 54 °C` | Fans 2400 and 2300 revolutions per minute, 54 degrees Celsius |

The fan line is built twice on purpose — once with the symbols that read at a
glance, once with the words. `·` and `°C` are a shrug out loud.

## Live regions: two of them, and not the others

`AutomationProperties.LiveSetting="Polite"` is on the notice title and on the
track title, and the code raises `LiveRegionChanged` when either changes. Polite
rather than Assertive: the island is ambient, and interrupting somebody
mid-sentence is worse than silence.

It is deliberately **not** on the clock, the meters or the fan line. Those change
once a second. A polite live region still speaks at the next gap, and gaps come
often enough that a once-a-second region would talk over everything else on the
machine all day. The track title is guarded as well: `RefreshNowPlaying` runs
every second, so the announcement only fires when the sentence actually changes.

## What was checked, and how

`harness keyboard` builds a real island, puts up a notice and forces the media
row, then walks the tab ring with WPF's own focus traversal and prints the name
UI Automation would give each stop. It sends no input: the Escape at the end is
a routed WPF event raised on the window, so nothing goes near `SendInput`.

A clean run shows: the island takes the foreground, six stops all named, and the
keyboard goes back to the window it came from.

**What it cannot check.** `SetForegroundWindow` is a request. Windows grants it
to a process that has the foreground already or that received the last input
event — which, in the shipped path, is the hot key that got us here. The harness
has no hot key to press, so it only demonstrates the first of those two. If the
request is ever refused anyway the island is still expanded and still works with
the mouse, and `Log.Write` says so, which is the only way anybody would ever find
out.

**Nobody has heard this with Narrator.** The names, the control types and the
focus order are what the automation tree reports; how a screen reader chooses to
read them is one step further out than anything measured here.
