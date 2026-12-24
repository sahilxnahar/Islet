# The Dynamic Island

A borderless, always-on-top pill at the top of the screen. It shows the time and the
battery; point at it and it opens into a panel with the date, the CPU and memory
meters, the fans if the elevated helper is running, and whatever is playing.

Most of what follows is about the things the island learned to notice on its own: **a
finished download**, **a device whose battery is nearly out**, **a notification from
another app** and **the next meeting**. All are off until somebody turns them on, and
all live in the island's own settings page rather than a new one.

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
 80%  iPhone   BTHLE\DEV_AABBCCDDEEFF\7&1A2B3C4&0&AABBCCDDEEFF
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
  "ShowTrackProgress": true,
  "ShowLevelBars": false,
  "LevelBarsHertz": 10,
  "DeviceBatteryThreshold": 20,
  "WarnedDevices": [],
  "WatchNotifications": false,
  "NotificationNameOnly": false,
  "NotificationLeaveOut": [],
  "WatchMeetings": false,
  "CalendarFile": "",
  "MeetingLeadMinutes": 10,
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

Switching downloads or device batteries on or off restarts the island, which is what
starts and stops those two: they belong to the window. Notifications and meetings
start and stop in place. The cost is that a download in flight across
a settings change is missed, because the new watcher re-seeds its baseline.

## Checks

`run-checks.ps1` — **348 checks**, about two seconds, no framework, no packages.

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
harness keyboard                       walk the tab ring and print what each stop announces
harness level [seconds] [tone]         what the endpoint meter reads, and what polling it costs
harness music [seconds] [folder] ...   a real media session, with the progress row and the bars
harness offthread                      fill the media row from off the UI thread
harness listen <what> [seconds]        notifications and meetings on a real island, and the cost
harness price [looks] [always]         what waiting for a notification costs
harness quiet [toggle]                 whether Windows says to be quiet now
```

`batterywarn` exists because the shipped settings file clamps the threshold to 50%
and the only device here that reports anything was at 63%. It builds the real
`DeviceBatteryWatcher` with nothing stubbed and a threshold the settings file would
not allow, which is the only way to exercise the whole chain — SetupAPI walk, thread
hop, warner, notice — against real hardware. It warned once over four polls and wrote
the ledger:

```
[  20.1s] WARNED #1  iPhone — Battery 63% — nearly out
[  20.1s] ledger now: [BTHLE\DEV_AABBCCDDEEFF\7&1A2B3C4&0&AABBCCDDEEFF]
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

---

# 4. What the music row learned: a clock, and bars

Two things were added beside the track title: **how far through it you are**, and
**bars that move with the sound**. A third — what is playing next — was investigated
and is not here, because Windows does not have it. A fourth — lyrics — was refused.

## "Up next" does not exist in this API

This was established first, by reflection over the loaded `Windows.Media.Control`
projection rather than by reading documentation. The whole namespace is twelve public
types:

```
CurrentSessionChangedEventArgs                      MediaPropertiesChangedEventArgs
GlobalSystemMediaTransportControlsSession           PlaybackInfoChangedEventArgs
GlobalSystemMediaTransportControlsSessionManager    SessionsChangedEventArgs
GlobalSystemMediaTransportControlsSessionMediaProperties
GlobalSystemMediaTransportControlsSessionPlaybackControls
GlobalSystemMediaTransportControlsSessionPlaybackInfo
GlobalSystemMediaTransportControlsSessionPlaybackStatus
GlobalSystemMediaTransportControlsSessionTimelineProperties
```

No queue, no playlist, no next item, on any of them. `MediaProperties` carries Title,
Artist, AlbumTitle, AlbumArtist, Subtitle, Genres, TrackNumber, AlbumTrackCount,
PlaybackType and Thumbnail — a description of the **current** track and nothing
further. A search across the whole WinRT projection for anything named Queue,
Playlist or UpNext turns up `Windows.Media.Playlists.Playlist`, which reads and writes
M3U and WPL **files** and has no connection to a running player;
`Microsoft.UI.Dispatching.DispatcherQueue`; `StoreQueueItem`; and
`LampArrayEffectPlaylist`. None of them is a live queue.

So the media session API cannot tell you what is playing next. It is not a
permissions problem and not a per-player problem — the information is not in the
contract. Anything the island showed under "up next" would be invented, so there is
nothing there.

The time that would have gone into it went into the clock below instead, which is
real, which comes from the same session, and which the island did not show.

## The clock: a position and a timestamp, not a ticking number

`TimelineProperties` gives `StartTime`, `Position`, `EndTime`, `MinSeekTime`,
`MaxSeekTime` and `LastUpdatedTime`. **`Position` does not advance.** It is a value
the player pushed at `LastUpdatedTime` and left there; players update it every few
seconds, some of them less often. Reading it once a second and printing it gives a
counter that sits still and then jumps.

`TrackClock.Read` is the whole of the arithmetic and is a pure function —
`(TrackTime, playing, now) → TrackProgress?` — which is why it can be checked
exhaustively without a player in the room. It adds `now - LastUpdatedTime` to the
position, and the rules around that addition are where all the mistakes live:

* **Only while playing.** Extrapolating a paused track makes the counter run on
  while the music does not, which is the one failure a user notices instantly.
* **Capped at ten minutes.** A session that stopped updating — a player that was
  killed, a machine that slept — would otherwise show an elapsed time that climbs
  for ever. Ten minutes is longer than any real gap between updates and short
  enough that a stuck session looks stuck rather than plausible.
* **Clamped to the track end.** Drift past the end reads as a negative remaining
  time, which is nonsense on screen.
* **No drift at all when `LastUpdatedTime` is `default` or is in the future** —
  both of which real players produce.
* A session with no length *and* no position returns null, and the row stays
  hidden. A session with a position but no length shows the elapsed time with no
  remaining time and no bar, because there is nothing to be a fraction of.

The row is `0:42` on the left, a progress bar, `−2:51` on the right. Both numbers
carry spoken automation names — "2 minutes 51 seconds remaining", not "−2:51", since
U+2212 followed by a clock is not a sentence. The row adds 17 pixels to the expanded
island when it is showing and nothing when it is not.

**On by default.** It costs one extra property read inside a refresh that was already
happening once a second.

## The bars: a peak value, not a recording

This is the part that had to be built carefully, because the obvious way to animate
something to music is to capture the audio, and capturing the audio on a machine
where the promise is that nothing leaves it — and nothing is listened to — is not
acceptable even if the buffer is discarded immediately.

`IAudioMeterInformation::GetPeakValue` on the default **render** endpoint is not a
capture. There is no buffer, no stream, no format, nothing to read samples out of and
no microphone anywhere near it: the endpoint keeps a single float of the loudest
sample it has played since you last asked, and you ask for it. `AudioLevelMeter` is
sixty lines and declares its own three COM interfaces with one or two slots each,
rather than borrowing `Islet.Core.Audio.CoreAudio`'s, which is deliberately truncated
for the volume path and would be a hazard to extend from a distance.

What it measured here:

```
GetDefaultAudioEndpoint   hr=0
Activate(IAudioMeterInformation)  hr=0, channels=2, hardwareSupport=0x7
GetPeakValue   median 100–107 µs, p99 204–315 µs   (one 5.5 ms outlier on a loaded machine)
reopening the endpoint   0.55–0.85 ms
silence   exactly 0.0000
```

The same from an MTA thread and from an STA thread, so the island's dispatcher thread
is a fine place to call it from.

**The meter follows the volume slider.** With the same tone playing, the loudest peak
over a few seconds read 0.2928 at 67% volume, 0.2464 at 25% and 0.0479 at 5%. (The
volume was put back to its exact starting value afterwards.) Bars driven from the raw
peak would therefore be a volume meter rather than a music meter, and would flatten
to nothing for anybody who listens quietly. `LevelBars` keeps a slowly-decaying
ceiling and scales against it, with a floor of 0.22 so that near-silence is not
amplified into a light show — there is a check for exactly that, because without the
floor every assertion still passed.

The rest of `LevelBars` is a pure model too, and checked the same way: a decibel
map against a −60 dB floor rather than the linear peak, since a linear peak barely
moves across the top half of its range; **asymmetric smoothing** — fast attack, slow
decay — so a transient reads as a hit rather than as noise; and seven bars filled
from a ring of past values at a stride, so the row reads left-to-right as about a
second of history rather than as seven copies of the same number.

The attack, decay and stride are all derived from the frame rate against a 20 Hz
reference, so **ten frames a second and twenty frames a second settle to the same
place after the same half-second** and the row spans about a second either way.
There is a check for that, too; it was written because the first version simply used
the same coefficients at every rate and looked visibly sluggish at 10 Hz.

### What it costs

Measured in-process against an identical baseline phase, same machine, tone playing
throughout both phases so the measurement is not paying for its own test signal.

Broken down in a plain WPF window at 20 Hz:

| | cost, as a share of one core |
|---|---|
| reading the meter | 1.82% |
| smoothing it | +0.13% |
| drawing the bars by setting `Height` | **+4.30%** |
| drawing the bars by setting `ScaleTransform.ScaleY` | ≈0% |

That fourth row is the whole result. `Height` is a layout property: changing seven of
them at 20 Hz runs measure and arrange over the island's visual tree twenty times a
second, and on a window with `AllowsTransparency="True"` — a layered window, which
repaints its whole surface every frame — that costs three times more than the thing
the feature is actually for. A `ScaleTransform` is applied at render time and skips
layout entirely. The island's bars are drawn with a scale transform, anchored at the
bottom.

Inside the real island, bars on versus a paused session, interleaved runs:

| | run 1 | run 2 |
|---|---|---|
| 20 frames a second | 7.55% | 6.25% |
| 10 frames a second | **1.69%** | **2.87%** |

Ten is the shipped default, so roughly **two to three per cent of one core** — and
only while the island is expanded *and* something is playing.

### When it costs nothing

The timer does not exist unless both of those are true. `SetExpanded(false)` stops it
outright; so does the session pausing, the session going away, and the island
closing. After three seconds of silence from a session that claims to be playing the
timer stops itself and the row fades out, which covers a player that reports playback
while actually outputting nothing. Collapsed, or with nothing playing, there is no
timer, no COM call and no meter object — `Forget()` releases the endpoint, and the
next start reopens it in under a millisecond.

**Off by default.** Islet sits at about 56 MB idle and a few per cent of a core for a
decoration is a few per cent too many for somebody who did not ask for it.

## Lyrics: not built, on purpose

Fetching lyrics means sending the track title to somebody else's server. The title of
what a person is listening to is their data, and "nothing leaves this machine" is the
load-bearing promise of this project, not a marketing line. **No network lyrics
fetcher was written and none should be.**

The local-only version — lyrics out of the file's own `USLT`/`©lyr` tag, read from
disk — was looked at and cannot be reached, for a flat reason:
`GlobalSystemMediaTransportControlsSessionMediaProperties` **exposes no file path.**
It has the ten fields listed at the top of this section and none of them is a
location on disk. There is nothing to open. Guessing a path from the title and artist
would mean walking the user's music folders looking for a match, which is both
unreliable and a worse privacy story than the one it was meant to avoid.

So: no lyrics. The two that were built are better for the time.

## The seam the harness uses

`IslandWindow` takes an optional `MediaOptions` in its initialiser. When it is set,
the window uses it instead of reading `%APPDATA%\Islet\island-extras.json`. This
exists so the harness can turn the bars on without writing to the user's real
settings file — nothing in `harness` or `tests` has ever touched it.

**It also hid a crash for a day**, which is worth writing down. `harness music`
always set `MediaOptions`, and the line that reads the file is
`MediaOptions ?? await Task.Run(IslandExtrasOptions.Load)` — so with the seam set,
the `await` behind it never ran, and the harness never once exercised the path the
app takes. `harness music realopts` now leaves it unset and reads the real file, and
`harness offthread` goes at the underlying question directly. A seam that keeps a
test out of the user's data is right; a seam that also skips the code is a hole.

## Touching the window from a continuation

The media row is filled by `InitialiseNowPlayingAsync`, which nobody awaits. It was
written assuming that `ConfigureAwait(true)` would carry the continuation back to the
dispatcher, which is true exactly as long as there is a `SynchronizationContext` to
capture, and that turns out not to be something this window can count on. When there
is not one, `Refresh()` reaches into the visual tree from the thread pool and WPF
throws:

```
System.InvalidOperationException: The calling thread cannot access this object
  at System.Windows.DependencyObject.SetValue(DependencyProperty dp, Object value)
  at IslandWindow.RefreshClock()
  at IslandWindow.Refresh()
  at IslandWindow.InitialiseNowPlayingAsync()
```

Two things make this nastier than it looks. The stack names nothing but the framework
and the line that paid for it, so it reads as a WPF problem rather than a threading
one. And **it is intermittent** — in the run that found it, the island initialised
cleanly twice and threw on the third. A clean run is not evidence.

The fix is to stop depending on the ambient context at all: both awaits are
`ConfigureAwait(false)`, and the one line that touches the window hops back
explicitly with `Dispatcher.InvokeAsync`, guarded by `HasShutdownStarted` because a
settings change closes and rebuilds the island while WinRT may still be thinking.

`harness offthread` is the check. It starts the initialisation on a plain
`Thread` — no dispatcher, no context — and then reads the log for the exception
rather than reading the window, because the island's one-second tick calls the same
`Refresh` and would fill the row a moment later either way. Reading the window would
have been a check that could not fail. Taking the `Dispatcher.InvokeAsync` back out
turns it red with the identical stack; putting it back turns it green.

## Proven with a real media session, because this machine had none

There was nothing playing on this machine and nothing safe to start: Chrome and Edge
were already running and belong to the user, `wmplayer.exe` exits immediately on this
build, and audio played in an embedded browser pane produced neither an endpoint peak
nor a media session.

So `harness/FakePlayer.cs` publishes a **real** SMTC session — not a stub — through
`ISystemMediaTransportControlsInterop::GetForWindow`, which is the documented way for
an unpackaged desktop app to appear in Windows' own media controls. Two things about
it are worth writing down for whoever needs it next:

* `Marshal.GetObjectForIUnknown` throws `PlatformNotSupportedException` on an
  `IInspectable`-derived interface, so the interop pointer is dispatched by hand —
  `GetForWindow` is vtable slot 6.
* `GetForWindow` returns `E_NOINTERFACE` for
  `typeof(SystemMediaTransportControls).GUID`. The ABI interface ID
  `99FA3FF4-1742-42A6-902E-087D41F965EC` is the one it wants.

Against that session, `harness music` showed the progress row visible and counting in
real time (`0:03 / −3:33` through to `0:11 / −3:25`) and the bars moving with a played
tone, rendered with the app's real dark palette.

## What is not verified here

**Nobody has watched the bars on a real screen with real music.** They were driven by
a generated sine tone through the real endpoint meter and captured with
`RenderTargetBitmap`. The numbers are real and the motion is real; whether it *reads*
as music over three minutes of something with a chorus is a judgement nobody has made
yet.

**Only one audio endpoint was tested** — this laptop's built-in speakers. The meter is
read from whatever is default at the time, and a device change mid-playback is handled
by reopening on the next failure rather than by listening for the change.

**The threading fix has not been seen in the shipped app.** It is proven by
`harness offthread`, red and green, against the same stack the app produced — but
nobody has run a full `Islet.exe` with the fix in it and watched the island open.
The condition is intermittent, so a single clean run would not have settled it
anyway; the deterministic check is the stronger evidence of the two.

**Only one player was tested**, and it was the harness's own. Real players differ in
how often they update `Position` and whether they set `EndTime` at all; the clock is
built for that and checked for it, but it has not met Spotify.

**`harness keyboard` is flaky**, and it was flaky before this work: on some runs
WPF's focus traversal walks one stop instead of six. Running it against a pristine
build of this module at `HEAD`, interleaved, gave 6/1/1 for this tree and 1/6/6 for
`HEAD` — the same intermittency in both, so it is not a regression. The harness was
changed to notice: it now checks what `MoveFocus` returns and compares the walk
against a count of focusable, visible descendants, and prints INCONCLUSIVE rather
than a pass it has not earned. The underlying flakiness is untouched and is a real
open question about the island's tab ring.

Neither of the new elements is focusable, so the ring is still the same six stops.

---

# 5. The focus timer, and the open that stopped doing two things

## A second seam, because the first one is the wrong shape

`IslandSurface` is one slot holding somebody else's visual tree, and whoever is in it
draws whatever they like. A focus timer is four fields and three buttons that have to
look like the rest of the island, in the pill as well as the panel. Handing a module a
`UIElement` for that would have meant it owning a piece of this window's typography,
its palette and its collapsed-pill layout — and it would have evicted the Watch module
from the one slot there is.

So `IslandTimer` passes a value instead of a visual. A module owns the clock and says
what it reads; the island owns every pixel and draws it. Commands go the other way,
which is what lets the island's own buttons start a block without the island knowing
what a Pomodoro is.

```
module  ──  seat.Publish(state)        ──▶  island draws it
island  ──  IslandTimer.Send(command)  ──▶  the one on show acts on it
module  ──  IslandTimer.Announce(...)  ──▶  the notice pill, as above
module  ──  seat.SetAvailable(..)      ──▶  island offers a Start button
```

A seat is an `IslandTimerSeat`, and every timer has its own. See
[More than one timer](#more-than-one-timer).

Static, like `IslandSurface`, and for the same reason: this window is rebuilt whenever
its settings are applied, so anything a module hands it has to outlive the window.
`OnClosed` takes both handlers off again — a forgotten one would pin every island ever
built for the life of the process.

`SetAvailable` is what keeps the offer honest. With no timer module running — and
nothing in this project references one — the state is idle, `IsAvailable` is false,
and the island draws no row and reserves no height. It is exactly the island that was
there before.

The state is a `readonly record struct` so that a reading which has not moved compares
equal and costs nothing: a held block publishes the same four fields every second and
the island does not redraw.

### What the pill does with it

The middle of a 196-pixel pill takes one thing. A countdown somebody started on
purpose beats a music note saying something is playing, so the note stands down while
a block runs. A stopwatch in the accent colour means work, a cup in the battery's
green means a break — the two read as the same four characters and are opposite
instructions, so the glyph has to say which without a word, and the colour is a second
signal rather than the only one.

Nothing at all when the block is held or over. A pill that keeps saying "5:00, paused"
has stopped getting out of the way.

### More than one timer

Pomodoro has a seat, and so has every timer set in the Timers module. There is room for
one, so:

- **the one that ends first is shown**, then one that is held, then the offer to start a
  focus block. Two that end within half a second of each other do not take turns;
- **a button is told to the timer on show and to no other.** "Carry on" beside a tea timer
  cannot start a focus block, because Pomodoro never hears of it;
- **an arrow goes round them**, and is there only when there is more than one. Without it a
  break that is ready to start could not be reached for as long as the washing takes;
- the one somebody went to, or pressed a button of, stays until the panel closes. Otherwise
  Pause would hand the row to another timer and take Carry on away with it;
- **when another timer moves in by itself the buttons are dead for 0.6 seconds.** Stop,
  pressed twice, would otherwise end the tea and then the focus block behind it.

A timer of somebody's own is a bell in the second accent colour, and has no Skip, because
nothing comes after it. Its name is in the panel and never in the pill. From ten hours the
pill gives hours alone; the seconds would run into the battery.

A seat can be given a way to be read. The island then asks once a second, on the tick it
has for its own clock, so the module needs no tick, and with no island nobody asks. The
figure can be up to a second behind. Pomodoro has a tick of its own, and pushes.

The switch in the settings file is still called `ShowPomodoro`. It hides all of them.

### Heights

`ExpandedHeight` claims 57 for a running row and 47 for the idle one; the difference is
the progress bar and the eight above it. Both came off `harness measure`, which grew
four cases for this and now covers running, held, idle and more than one:

```
  with a focus block running         measures  202.0   claims  203.0   ok, 1.0 spare
  with a block held                  measures  202.0   claims  203.0   ok, 1.0 spare
  with a timer and a focus block     measures  202.0   claims  203.0   ok, 1.0 spare
  with the timer idle                measures  191.6   claims  193.0   ok, 1.4 spare
```

---

## The settings stopped rebuilding the window

Every change on the island's settings page used to answer by closing this window and
opening another one. That is a blunt instrument and visibly so: tick a box and the
pill vanishes, a new one fades in, and anything that was on it — a notice half read,
the Watch module's live region, a focus block's countdown — went through a teardown to
come back looking the same.

`IslandWindow.ApplyLive()` now takes the settings in place: the readouts, the island's
own file re-read from disk, the placement, and the panel's height. Two things still
rebuild, because both are decided in the constructor and cannot be changed in place:
auto-hide, which is a cursor poll that either exists or does not, and the two watchers,
which hold a `FileSystemWatcher` and a device poll. The settings page knows which is
which; everything about *what the island draws* is live.

`harness applylive` is the claim, checked. It writes the island's own settings file,
calls `ApplyLive`, and reads what the panel then draws — then puts the file back
exactly as it found it, or deletes it again if it was not there, which on most machines
it is not.

```
  ok    the focus timer off takes the row off the panel
  ok    and on puts it back
  ok    the same window did all of it
  ok    the file on disk reads back what was written
```

---

## The open was doing two moves

This is the one that was worth finding.

The rows on the panel — what is playing, whether the player publishes a timeline, the
fan line — were reconciled only by the once-a-second tick. `SetExpanded` did not
refresh them. So an island opened in the gap between a track starting and the next tick
opened to the wrong height, and then, when the tick came round, a row appeared and the
panel sprang open again by another fifty-six pixels. Two moves where there should be
one, and the second one unprompted, a beat after the person had stopped moving the
mouse. That gap is up to a second wide, and the first hover after anything starts
playing lands in it.

The fix is one line in `SetExpanded`: bring the panel's rows up to date *before*
telling the shape how tall to become. The refresh is the same work the tick does — a
clock, two counters and one read of the media session — and it costs under a
millisecond. A `_settling` guard stops a row appearing during it from starting its own
height animation microseconds before `AnimateShell` starts the real one.

`harness staleopen` publishes a real media session and opens the island before the tick
can notice:

| | at the instant the open starts | once everything has caught up |
|---|---|---|
| with the fix | 202.0 | 202.0 |
| with the fix removed | 146.0 | 202.0 |

> TWO MOVES: the panel opened 56.0 short and had to grow again.

## What the open actually looks like, now that somebody has looked

The damped spring was written and never seen. `harness frames` photographs the move,
and the numbers back the claims that were made for it:

```
     0 ms   196.0 x  33.6   panel 0.00   pill 1.00
    40 ms   253.6 x  60.8   panel 0.00   pill 0.10
    80 ms   387.2 x 121.6   panel 0.00   pill 0.00
   120 ms   444.0 x 148.0   panel 0.46   pill 0.00
   170 ms   441.6 x 147.2   panel 0.93   pill 0.00
   240 ms   440.0 x 145.6   panel 1.00   pill 0.00
```

The overshoot is real and small: 4.0 pixels on a 440-pixel width and 2.4 on a
145.6-pixel height, back inside a pixel by 240 ms. That is the "a spring you can only
feel" the code claims, measured.

The order is right — the pill is gone by 55 ms, the shape is at its target by 120 ms,
and the panel arrives into a box that has stopped. The cost of that order is visible in
the 80 ms frame: **for about 65 milliseconds the island is an empty box.** Four frames
at 60 Hz. It is a deliberate trade — the alternative is a pill's clock and a panel's
clock cross-fading on top of each other — and it is left alone, because changing it by
feel without being able to watch it at speed would be guessing. It is named here so the
next person does not have to find it with a stopwatch.

The close needs nothing: the panel is at 0.42 by 30 ms while the shell has not started
moving, the shape is two thirds closed by 60 ms, and the pill is back by 170 ms.

A row arriving *while* the shape is already moving — `harness midmove` — retargets the
spring rather than fighting it: width and height arrive together at 314 ms instead of
240, with no backward step.

## The tab ring grew three stops

`PomodoroPrimary`, `PomodoroSkip` and `PomodoroStop` are focusable and named:

```
      Button         Pause
      Button         Skip to the break
      Button         Stop the focus timer
```

The island's spoken summary names the block too — *"… Focus, 18 minutes left. 2 done.
Press Escape to go back."* The figure is renamed only when the minute or the phase
moves, never with the seconds: a name that changed every second would be read out every
second. `harness keyboard` now stands in for a timer module so the walk covers the row;
it gave 9 stops on two runs out of three, and 1 on the third — the same pre-existing
flakiness documented above, in both directions.

## What is not verified here

**The expanded panel has not been photographed on the real screen.** The pill has —
mid-block and mid-break, in the real palette, with the countdown counting — but every
picture of the open panel in this work is an offscreen render. Desktop screenshots on
this machine mask windows belonging to apps that are not in the session's allowlist,
and the lower two thirds of the panel fell inside one of those masks.

**Nobody has hovered the island with a real mouse since this changed.** The open was
driven through `DriveExpanded`, which is the same call the `MouseEnter` handler makes,
and photographed frame by frame — but synthetic pointer moves did not reach the window
on this desktop, so the hover itself is unexercised.

**The two-move open was only ever proven for the media row.** The fan line and the
progress row take the same path and are fixed by the same line, but only the media row
has a harness that can make it appear on demand.

---

# 6. Notifications from other apps, and the next meeting

Two more things that go through the same notice as a finished download. Each has its
own switch and both are off. Everything here was measured on Windows 11 build 26300,
from an unpackaged program without administrator.

## What Windows allows

| Asked | Answer |
|---|---|
| `UserNotificationListener.GetAccessStatus` | `Allowed` |
| `RequestAccessAsync` | `Allowed`, with no prompt, because it already was |
| `GetNotificationsAsync` | works |
| `NotificationChanged` | refused: `COMException 0x80070490` on subscribing |
| `AppointmentManager.RequestStoreAsync(AllCalendarsReadOnly)` | works, no prompt |
| What was in that calendar | one calendar, no events in five years |

So notifications can be read but not listened for, and the Windows calendar can be
opened but on this machine has nothing in it. The Mail and Calendar app that used to
fill it has been retired, and Outlook and Google Calendar usually keep their own. That
is why the island also reads an `.ics` file, and why the settings page says so.

What a prompt looks like is not known, since none appeared. Islet asks in one place, when
the switch is turned on, and puts the switch back if the answer is no.

## Waiting without listening

Reading the notification centre costs up to 90 ms of processor time with nineteen
notifications in it. Doing that every five seconds came to 1.8% of a core, all day.

So the island asks a cheaper question first: when did Windows last write to its
notification database? `NotificationStamp` opens the file for its attributes only, with
a handle that cannot read what is inside. That takes 0.1 ms, so it can be asked every
two seconds.

| | Processor time |
|---|---|
| Reading every five seconds | 1.81% of one core |
| Asking the file every two, nothing arriving | **0.16% of one core** |

Three things about that file are worth knowing:

- **A `FileSystemWatcher` on it hears nothing.** Three notifications raised no event at
  all. The time has to be asked for through a handle.
- **It moves before the notification can be read**, by about 50 ms. Every change is
  looked at twice, on two ticks, or one that arrived in between would be missed.
- **It is not a documented interface.** If the file is not there, the island reads the
  notification centre every ten seconds instead.

In a live run a notification was on the island about 1.5 seconds after it was sent.

## When it says nothing

`QuietMoment` covers Do Not Disturb, a full-screen program, a presentation and the lock
screen. No single call answers all of them: `SHQueryUserNotificationState` went on saying
"accepts notifications" with Do Not Disturb on. That is read from `NotificationMode`,
through the raw interface, because the build targets a version of Windows from before it
existed. Older versions fall back to the shell's own setting.

A notification that arrives during the quiet is not shown afterwards. It is in the
notification centre. A meeting is different: if the quiet ends before it starts, the
island still says so.

## Privacy

What a notification says is held for as long as it is on the island. It is not written to
the log or to disk, and neither are meeting titles. Failures are logged by type and code,
never by message. Two checks and `harness listen` look for leaks in the log.

`island-extras.json` does hold the names of apps somebody chose to leave out, and the
path of the calendar file.

## Meetings

Said once ahead of time, ten minutes unless changed, then counted down through the last
minute. If something else speaks over the countdown, it comes back afterwards.

`CalendarFile` reads what decides when an event starts: daily, weekly, monthly and yearly
rules with everything that modifies them, dates taken out or added, and single dates that
were moved or cancelled. Time zones are matched to the ones in Windows by any of the names
calendar programs use, and otherwise read from the file's own description. All-day events
are left out.

It does not read hourly rules or rules by week number. **Check calendar** on the settings
page counts what could not be read. The first date of such an event still works.

The file is a copy. It is read again when it changes, and nothing is ever downloaded.

The repeat rules were compared with a separate brute-force version, written in Python,
that tests each day against the rule: 3,000 random rules, 395,583 dates, no differences.

## Memory

Private memory of `harness listen` after 45 seconds:

| | Private | WinRT projection loaded |
|---|---|---|
| Both off | 70.9 MB | no |
| Notifications | 74.7 MB | yes |
| A calendar file, counting down | 79.1 MB | no |
| Both | 79.6 MB | yes |

The Windows calendar was measured separately: 74.0 MB, against 71.8 MB with both off in
the same run. One run each, so read these to the nearest few megabytes. The runs with a
notice also include drawing it.

## What is not verified here

- **The permission prompt, and being refused.** Windows had already allowed it.
- **A real event from the Windows calendar.** There was none to read, and adding one
  would have meant writing to somebody's calendar.
- **A real full-screen program.** The rule is checked on paper only.
- **A calendar exported by a real program.** The checks use files written by hand to
  match what Outlook, Google and Thunderbird produce.
- **Windows 10, and Windows 11 before 22H2.** The older way of reading Do Not Disturb
  works on this build, which is all that is known about it.
- **A screen reader.** The names are there and the events are raised. Nobody has listened.
