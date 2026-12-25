<p align="center">
  <img src="assets/logo-256.png" width="128" height="128" alt="Islet">
</p>

<h1 align="center">Islet</h1>

<p align="center">
  <strong>A Dynamic Island for Windows — and the utilities Windows forgot.</strong><br>
  One small app. No account, no telemetry, no administrator.
</p>

---

Windows gives you a clock in the corner and a volume slider that stops at 100%.
Islet is what the rest of it could look like: a Dynamic Island at the top of the
screen, a macOS-style menu bar, a per-app volume mixer, text expansion, clipboard
history, file conversion, window snapping, and the settings Windows buries four
clicks deep — in one process that stays out of your way.

It is free, open source under the MIT licence, and runs entirely on your machine.


<p align="center">
  <img src="assets/screenshots/home.png" width="760" alt="Islet's Home page: processor, memory, disk and network meters, GPU, CPU and SSD temperatures, battery, and a switch for every module">
</p>

<p align="center"><em>Everything the machine is doing, and a switch for every part of Islet.</em></p>

<table>
<tr>
<td width="50%"><img src="assets/screenshots/upkeep.png" alt="Upkeep's disk space page, which measures where the disk went and explains what it will and will not delete"></td>
<td width="50%"><img src="assets/screenshots/shortcuts.png" alt="The Shortcuts page, listing every key Islet holds, each one rebindable"></td>
</tr>
<tr>
<td><strong>Upkeep</strong> — every path named and measured before anything is deleted, and an explanation of why there is no memory cleaner.</td>
<td><strong>Shortcuts</strong> — every key Islet holds in one list. Press one to rebind it; it tells you when another program already owns a combination.</td>
</tr>
<tr>
<td><img src="assets/screenshots/mouse-and-keyboard.png" alt="The Mouse and keyboard page: smooth scrolling, pointer acceleration, focus follows mouse, side buttons, click filter and key debounce"></td>
<td><img src="assets/screenshots/dynamic-island.png" alt="The Dynamic Island settings page: position, what it shows, auto-hide and clock format"></td>
</tr>
<tr>
<td><strong>Mouse and keyboard</strong> — the pointer behaviour Windows buries or lacks entirely. All of it off until you ask.</td>
<td><strong>Dynamic Island</strong> — where it sits, what it shows, and whether it gets out of the way.</td>
</tr>
</table>
## What it does

A Features page lists every part of Islet with a switch, and setups such as Essentials and Focus
switch on several at once, with an undo. The sidebar has a search box, pins and an icons-only width. That page,
the setups and the pins are from the next release.

| | |
|---|---|
| **App window** | One window with every tool and every setting in it: a dashboard of what the machine is doing, the tools you use, and a page per module. Opens from the tray or `Islet.exe --open`, and closing it only puts it away. From the next release, `Ctrl+F` finds a feature by what it does. |
| **Dynamic Island** | A pill at the top of the screen. Point at it for the time, battery, CPU and memory meters, fan speed, and what is playing with transport controls. Auto-hides if you want it to. From the next release it can also show other apps' notifications, and count down to your next meeting from the Windows calendar or an `.ics` file. Both are off until you turn them on. |
| **Menu bar** | A strip across the top with the readouts you choose — CPU, memory, GPU, free disk, network throughput, fans, battery, date, clock. It reserves its own height, so maximised windows stop below it. |
| **Volume mixer** | Per-app volume and mute from the tray, with live level meters. Honest about the one thing it cannot do: Windows caps per-app volume at 100%. |
| **Text replacement** | Type `omw`, get "On my way!". The macOS feature, on Windows — with case matching, multi-line expansions, and an importer for an Apple `.plist` list. |
| **Clipboard history** | Searchable history on `Ctrl+Alt+V`, with pinning. Honours the standard markers that password managers use to keep secrets out of clipboard tools. From the next release it can also collect several copies and paste them one after another, off until you ask. |
| **Text tools** | Select text in any app and press `Ctrl+Alt+J` for a small bar beside it: search the web, open a link, change capitals, tidy spaces, count words, copy without formatting, put in quotes. Or have it read aloud, offline, with the voices that Windows has. Your text is never saved. Off until you ask. Hindi has not yet been heard, for want of a Hindi voice here. From the next release. |
| **Convert** | Drop files in, pick a format. Images go through Windows' own codecs — HEIC, JPEG, PNG, WEBP, TIFF and whatever else your machine has. Audio and video if `ffmpeg` is on PATH. From the next release also for a whole folder of pictures at once: resize, make each fit under a size, turn and crop, watermark, take out the place and other private details, join into one PDF, or turn a PDF into pictures. The originals are never changed. |
| **Snap** | Window layouts beyond what Windows offers: halves, quarters, thirds, two-thirds, centre — on keyboard shortcuts. |
| **Window layouts** | Save where every window is under a name, and put them back with a click or a shortcut. It can do the same by itself when your monitors come back, which has not yet been tried with a real second monitor. Or make a set of apps, files, folders and web addresses, and open them all with one press. Off until you ask. From the next release. |
| **Hot corners and hide to tray** | Push the pointer into a corner of the screen to show the desktop, open Task view and so on. Hide any window behind an icon in the tray; a window left hidden by a crash is brought back at the next start. Keep any window on top of the others, with a coloured edge on Windows 11 so you can see which. All off until you ask. From the next release. |
| **At sign-in** | Everything that starts when you sign in, what each one cost at your last sign-in and since, and a switch for each. From the next release. |
| **Command palette** | `Ctrl+Alt+P`, or a shortcut you choose, for Windows' own switches, keeping the PC awake, finding what holds a port, and the Settings pages people hunt for. From the next release it also reaches Islet's other features: snapping, layouts, brightness, a focus block, and every module's page and switch. It also answers as you type: sums and percentages (`2400 + 18%`), units (`5 ft 7 in in cm`), dates (`days until 15 march`), time zones (`5pm london in india`), and a random password or UUID. Enter copies the answer. It finds installed apps by name or initials (`vsc`), and files and folders by name through the index Windows already keeps. Ctrl+Enter runs an app as administrator, or shows a file in its folder. Type `clip:` to search what you copied and paste it back; copies are never shown among other results. Other people can add commands with [plug-ins](samples/plugins/README.md): small programs of their own, off until you have seen exactly what will run and turned each one on. |
| **Quick panel** | Dark mode, desktop icons, hidden files, file extensions, taskbar auto-hide, keep awake, and the Recycle Bin — without the trip through Settings. |
| **Ports** | What is listening on which port, and whose it is. For when something already has 3000. |
| **Tray tidy** | Take charge of which icons are in the tray and which are hidden. |
| **Game mode** | High performance power plan, Do Not Disturb on, chosen apps closed. The power plan and Do Not Disturb are put back afterwards, even if Islet is killed mid-session. In 0.2.0 and earlier the notification switch does not work on current Windows 11; the fix is in the next release. |
| **Fans and temperature** | GPU, CPU zone and NVMe temperatures with no prompt at all. Fan readings on some HP laptops, through a separate helper that is the one part to ask for administrator — on the only laptop tried, that number barely moved under load, so treat it as unproven. Islet does not control fans. |
| **This machine** | What your computer is, what it can do, and why anything Islet cannot offer on it is missing. |
| **Connection** | Wi-Fi signal, band, channel and security, your addresses, router and DNS servers, and a speed test that runs only when you press Run. It uses Cloudflare's server and about 26 MB. From the next release. |
| **Pomodoro** | A focus timer in the island: a block of work, then a break, counting down in the pill. From the next release it also turns on Do Not Disturb while you focus. |
| **Alerts** | Tells you when the machine is in trouble — sustained CPU, a temperature that stays high, a disk filling up — instead of leaving you to notice. Every threshold is yours to set, and nothing fires on a brief spike. |
| **Display brightness** | Every screen on one page, including the external monitors Windows cannot dim at all. Uses the monitor's own DDC/CI control where it exists, and a software dimmer where it does not. |
| **Mouse and keyboard** | The pointer and keyboard behaviour Windows buries or lacks: smooth and linear scrolling, pointer acceleration off, focus follows mouse, side buttons bound to anything, a click filter for a worn switch, key debounce, and the Windows key opening the palette. All off until you ask. |
| **Upkeep** | A measured account of where your disk went — Windows' own housekeeping, caches, package managers, build output, folders whose program is gone — biggest first, with what each one costs to clear and whether it comes back. The parts only Windows can clear show its command rather than being faked. Plus a `winget` front end that updates apps, finds and installs new ones, and saves a list of yours to install on another PC, and an uninstaller that runs the publisher's own uninstaller first and then offers you the mess it left. Nothing is ticked for you; folders go to the Recycle Bin. |
| **Storage and memory** | What is using your disk, and what is using your memory, as a map you can click into and a list beside it. Links, files with two names, compressed files and files kept only in OneDrive are counted right, and nothing is downloaded to find out. Largest files, largest folders, files not touched for long. Anything you remove goes to the Recycle Bin, never further. For memory: each program with all its processes together, and a figure that adds up. Nothing about your files is kept. Clearing caches stays in Upkeep. Off until you ask. From the next release. |
| **Shelf and scratchpad** | Somewhere to put a file on its way between two places, and somewhere to put a thought. Drag files onto the shelf and off it again. |
| **Sound devices** | Mute every microphone with one shortcut, switch to your preferred speakers when they appear, and send one app's sound to a device of its own. Never yet heard playing out of two devices at once. |
| **Bluetooth on sleep** | Disconnects the Bluetooth devices you choose when the laptop sleeps, so your headphones go back to your phone. Not yet tried with real headphones. |
| **Screenshots and screen recording** | A picture of an area, a window or a screen, with arrows, boxes, text and numbered steps, and a way to cover part of it that really removes what was there. Copy text out of anything on screen, offline; pick a colour; read a QR code. Record an area, a window or a screen to a video, with the computer's sound or a microphone if you want them, then trim it or make a GIF. Off until you ask. The microphone has not yet been tried with a real one. From the next release. |
| **Presenter tools** | For lessons, calls and demos: draw on the screen with a mouse, a pen or a finger, zoom in round the pointer, dim everything but the window in use, and show clicks and shortcut keys, never what you type. Escape ends all of it. Off until you ask. Not yet tried with a real pen, a touch screen or a call. From the next release. |
| **Dictation** | Hold or press a shortcut you choose and speak, and it is typed where your cursor is. Your voice is turned into text on this computer and is never sent anywhere. English and Hindi were tried with recordings, not yet both in one sentence; its maker lists about thirty more languages. Needs a 514 MB download that starts only when you press its button. Off until you ask. Not yet tried with a real microphone. From the next release. |
| **Timers and reminders** | Several countdowns at once, a stopwatch with laps, and reminders at a time or on chosen days. One that came due while the laptop slept says that it is late. A running timer counts down in the Dynamic Island. From the next release. |
| **Eye breaks** | A small reminder to look away from the screen, 20 seconds after every 20 minutes of use, and a longer break if you want one. It waits during films, calls, full-screen apps and Do Not Disturb, and never takes the keyboard. Off until you ask. From the next release. |
| **Planner** | A to-do list you type into in your own words, such as "call the bank friday 4pm", sticky notes on the desktop, and a month with your to-dos and any calendar files (.ics) you choose, which it only reads. Something that came due while the PC was off is said once, and says that it is late. No account, and nothing leaves this computer. Off until you ask. From the next release. |
| **Focus guard** | Choose the apps that distract you. During a focus block, a small notice offers to put one away when it comes to the front, or to give you five minutes. It minimises and never closes, and leaves calls, presentations and full-screen apps alone. It cannot block single websites. Off until you ask. Not yet tried during a real call. From the next release. |
| **Automations** | "When this happens, do these things": when the laptop is unplugged, an app starts, a time of day comes, a monitor or a headset is connected, or nobody has been there for a while. Choose from lists what Islet should do, open an app or a file, or show a notice. It never answers a question for you, never runs anything as administrator, and stops a rule that goes round in circles. Off until you ask. From the next release. |
| **Time in apps** | How long each app was in front, by day and by week, with a gentle daily limit if you want one. The app's name only, never a title or a website, encrypted, and only on this computer. Off until you ask. From the next release. |
| **Files** | Rename many files at once and see every new name first, with an undo. Find files you have twice, and send the spare copies to the Recycle Bin. See which program has a file open. From the next release. |
| **Folder rules** | Rules that keep a folder such as Downloads tidy: move, rename or recycle files by type, name, size, age, or the site they came from. A rule shows you exactly what it would do before you switch it on, never replaces a file or deletes one for good, and every run can be undone. Off until you ask. From the next release. |
| **Quick preview** | Select a file in File Explorer and press Space to see it: pictures, PDF, text and code, Markdown, tables, sound, film, and what is in a zip. The arrow keys go to the next one. PowerToys Peek and QuickLook answer the same key, so use one of them. Off until you ask. From the next release. |
| **Battery mode and dark theme** | When the laptop is unplugged: a dimmer screen, another power plan, the Islet features you choose switched off, and everything put back when it is plugged in. Light and dark at times you pick. Off until you ask. Not yet tried by really pulling out the cable. From the next release. |
| **Camera preview** | A live picture of your webcam in a small floating window. Never records. |
| **Wallpaper** | A picture per screen, and a folder to rotate through. |
| **Watch** | Pin a corner of any window into the island and keep watching it after the window is buried — a build, a download, a long query. |
| **Coding agents** | Which AI coding agents are running, in which folder, for how long, and what they are costing in CPU and memory. Reads nothing but the process list. |
| **Radial menu** | Hold a chord and the commands you use most appear in a ring under the pointer. |
| **Backup and problem reports** | Your settings, shortcuts and text replacements in one file, to restore here or on another computer. Clipboard history is never in it. And a report to paste into a bug report, shown to you first. From the next release. |
| **Shortcuts** | Every keyboard shortcut in Islet, in one list, each one rebindable — and it tells you when another program already owns a combination instead of silently doing nothing. |

## Install

Get it from the [releases page](https://github.com/sahilxnahar/Islet/releases/latest).
There are two downloads and they contain the same program:

- **`Islet-Setup-<version>.exe`** — the installer. Puts Islet in your own user
  folder, offers to start it at login, and adds an entry to Apps & features so
  it uninstalls the way anything else does. This is the one to take if you are
  not sure.
- **`Islet-<version>-win-x64.zip`** — the portable copy. Unzip it anywhere and
  run `Islet.exe`. Nothing is written outside your own user folder, and nothing
  is registered, so deleting the folder removes it.

A `.sha256` sits beside each file if you want to check what you downloaded.

Where it runs:

- **Windows 11** — everything works.
- **Windows 10, 1809 and later** — everything works except the Windows 11 window
  effects, which are detected rather than assumed.
- **Windows 8.1 and earlier** — not supported.

The app needs the .NET 10 desktop runtime. Release builds are self-contained, so
there is nothing to install first.

## Updating

Settings → **Look for new versions** turns on a check that runs at most once a day,
never on a metered connection, and sends nothing but the word "Islet" as a
User-Agent. It is off until you switch it on. Either way the button below it checks
on demand and does the whole thing: download, check, restart.

An update is refusable. **Skip this version** is remembered and that release is
never offered again; the next one still is.

Two honest limits.

The downloads are **not code-signed** — Islet has no code-signing certificate, so
Windows warns about an unknown publisher. Islet checks each download against the
`.sha256` published beside it, which proves the file arrived whole and nothing more:
the checksum comes from the same server as the file, so it is not evidence that the
release is genuine. Islet is not in winget, so there is no independent second check
to offer you yet.

And Islet only replaces itself where it can tell how it got there. A copy Setup
installed gets the new installer; a copy you unzipped gets its folder swapped, with
the old one kept until the new one has started. Anywhere else — a build folder, a
read-only location, somewhere it cannot work out — it opens the release page and
writes nothing.

## What it does not do

No account. No sign-up. No telemetry of any kind. Islet uses the
network for three things, and only when you ask it to. It asks GitHub whether a newer
release exists, and fetches it if you say so; the automatic half of that is off until you
switch it on. It contacts `speed.cloudflare.com` while a speed test that you pressed Run on
is running. And it downloads the speech engine for dictation from GitHub and its model from
Hugging Face, once, when you press Download on that page. What you say is never sent.

Islet does not require administrator. The one exception is `Islet.Sensors.exe`,
a separate executable that asks your laptop's firmware about its fans. As Islet
starts it, it only reads, and it exits when Islet exits. If you never switch fan
readings on, it never runs.

That executable does contain unfinished fan control. It is switched off: Islet never
passes the flag that enables it, and no fan command has ever been sent to a real
machine. It stays off because the fan reading did not follow temperature on the one
laptop tried, so nothing could confirm that a change had worked.
[FAN-CONTROL.md](src/Islet.FanProbe/FAN-CONTROL.md) has the measurements.

## What it has not been tried on

Islet has only ever run on one computer: a single 1920×1080 display at 125%, one
drive, one battery, an NVIDIA GPU and an HP fan interface. Yours is probably not
that. [OTHER-MACHINES.md](OTHER-MACHINES.md) says plainly which parts handle a
desktop with no battery, a board with no fans, several drives or a second monitor
because they were **tested** that way, which parts handle them because the code
was **reasoned** that way and nobody has ever watched it, and which parts are
still wrong. If something looks broken on your hardware, start there — it may
already be on the list.

## Building it

You need the .NET 10 SDK. It does not have to be on your PATH.

```
dotnet build Islet.slnx -c Release
```

Most modules have a `run-checks.ps1` beside their code:

```
pwsh -File src/Islet.Modules.TextReplace/run-checks.ps1
```

[CONTRIBUTING.md](CONTRIBUTING.md) says which of them take over the desktop while they
run, and what a change needs before it is merged.

The icon is generated rather than committed as a binary blob you cannot audit:

```
powershell -File assets/make-icon.ps1
```

## Credits

Islet is inspired by [Vorssaint](https://github.com/vorssaint/vorssaint-utils),
which does this kind of thing beautifully on macOS. No code is shared between
them — Islet is written from scratch for Windows, and is MIT rather than GPL.

## Author

Islet is written and published by **Sahil Nahar**.

Every binary in a release carries that name in its file metadata — right-click
`Islet.exe`, Properties, Details — and so does every source file in this repository.

One honest caveat about what that does and does not mean. `Company` in file metadata
is a label, not proof: Windows will still say *"Unknown publisher"* on an elevation
prompt until a binary is signed with an Authenticode code-signing certificate from a
certificate authority. Islet is unsigned today. The only part of it that ever asks for
administrator is the optional fan-speed reader, so that is the only place the yellow
prompt appears.

## Licence

MIT. See [LICENSE](LICENSE). Copyright (c) 2026 Sahil Nahar.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
