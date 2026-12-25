# What Vorssaint does, and what Islet should do about it

Vorssaint is the macOS menu-bar toolkit this project takes its ambition from. Its
README lists **66 features** in nine groups, as of 19 December 2026 (39.2k stars,
GPL-3.0-or-later, Apple Silicon and macOS 14+ only).

Islet shares **no code** with it. This is a list of what it does, so we can decide
what is worth building on Windows — several items make no sense here, several are
already in Windows, and a handful are the real opportunities.

**Status key:** ✅ built · 🔨 worth building · 🪟 Windows already does this ·
🚫 not applicable to Windows · ⚠️ possible but costly

> **Audited row by row on 22 December 2026**, against the tree and a running
> Islet: **52 of 66 built**, up from the 14 this column used to claim. Each
> built row now names the file or the setting, so the claim can be checked
> rather than taken on trust.
>
> Searching the tree for each feature's name was tried first and is not good
> enough on its own: "Switch" matches `switch` statements and "Ignore" matches
> `OrdinalIgnoreCase`, which makes unbuilt things look built; while microphone
> muting (`MicMuter.cs`), output priority (`OutputPolicy.cs`) and cleaning mode
> (`CleaningOverlay.cs`) all looked absent because the class is not named after
> the feature. Two rows survived into a draft of this table wrongly for exactly
> that reason - `PackageManager` is winget, not Homebrew, and the `OnSleep` that
> looked like Bluetooth was the clipboard clearing itself. Both are corrected
> below. Open the module before changing a row here.
>
> **On 24 December it is 57 of 66.** Screenshots, recording, copying text and the
> colour picker were left to ShareX and PowerToys until then, and are now built in. The
> command bar had been marked as searching apps, files and the clipboard before it did.
> It does now. What is left is four things Windows already does, four that do not apply
> to Windows, and the fan control, which is written but switched off: no write has ever
> been sent, because nothing on this board could confirm that one had worked.

---

## Sound (5)

| Feature | What it does | Islet |
|---|---|---|
| Volume mixer | Per-app volume, boost past 100%, pinned favourites, no driver | ✅ **Built.** Per-app volume and mute from the tray; Windows caps boost at 100% |
| Per-app output | Music to speakers while a call uses the headset | ✅ **Built.** `AppRouting` in the audio module, through the undocumented `IAudioPolicyConfigFactory`; proved unelevated on Windows 11 build 26300 |
| Output switcher | Switch outputs by shortcut; duck volume on unplug | ✅ **Built.** `OutputPolicy.cs` ranks outputs and restores the best one present; `DuckPlan.cs` ducks on unplug |
| Microphone tools | Preferred input, level, one-key mute with an indicator | ✅ **Built.** `MicMuter.cs` mutes every input on one key, `MutedBadge.cs` is the on-screen indicator |
| Music app blocker | Stops Music launching on media-key presses | 🚫 macOS-specific annoyance |

## Know what your Mac is doing (5)

| Feature | What it does | Islet |
|---|---|---|
| System monitor | CPU, GPU, memory, temps, battery health, history | ✅ CPU and memory · 🔨 GPU, temps, history |
| Fan control (beta) | Manual speeds or curves, live RPM | ⚠️ See the fan control note below |
| Menu bar readouts | Chosen readings in the menu bar | ✅ **Built.** `src/Islet.Modules.MenuBar`, and in the island |
| Network | Live traffic, totals, local IP, speed test | ✅ **Built.** Live throughput in the menu bar, from `MetricSampler`. Addresses, Wi-Fi details and the speed test in `src/Islet.Modules.Network`; the speed test was marked as built before it was |
| Alerts | Sustained load, heat, memory pressure, low disk, low battery | ✅ **Built.** `AlertRules.cs` thresholds, `AlertNotifier.cs` raises them in the island |

## Windows and the Dock (8)

| Feature | What it does | Islet |
|---|---|---|
| App switcher | Previews, search, display filters | ✅ **Built.** `SwitcherWindow.xaml.cs` with `WindowList.cs` and `WindowFilter.cs` |
| Window layout | Snap, move between displays, restore | ✅ **Built** anyway — 16 shortcuts, thirds and quarters Windows has no chord for, and named layouts that are saved and put back (`Islet.Modules.Layouts`) |
| Dock preview | Hover to preview windows | ✅ **Built.** `Thumbnail.cs` draws live window previews |
| Dock clicks | Click an active icon to minimise or cycle | 🪟 |
| Maximize windows | Green button fills the screen | ✅ **Built.** `WindowActions.cs` |
| Fixed Space order | Keep Spaces in order | 🚫 No Spaces on Windows |
| Quit on close | Quit an app when its last window closes | ✅ **Built.** `QuitOnClose.cs` |
| Quit/close protection | Guards against accidental ⌘Q/⌘W | ✅ **Built.** `CloseProtection.cs` and a confirm window |

## Keyboard and mouse (15)

| Feature | What it does | Islet |
|---|---|---|
| Text snippets | Expand triggers into text, with variables | ✅ **Text Replacements**, to be folded in as a module |
| Smooth scrolling | Fluid wheel glide | ✅ **Built.** Glide steps, notch gap and drain are all tunable; trackpad too |
| Pointer acceleration | Turn mouse acceleration off | ✅ **Built.** `DisablePointerAcceleration`, and it restores what it found |
| Linear scrolling | Same lines per notch | ✅ **Built.** "One notch, one distance" |
| Focus follows mouse | Raise the window under the pointer | ✅ **Built.** With a rest delay, and optionally raising the window |
| Scroll direction | Invert mouse independently of trackpad | ✅ **Built.** Wheel, trackpad, sideways and unknown devices separately |
| Horizontal scroll with a key | Vertical wheel to horizontal | ✅ **Built.** A held key (Shift by default) turns the wheel sideways, in every program |
| Side buttons | Back/Forward in more apps | ✅ **Built.** Back and forward buttons are bindable |
| Mouse button shortcuts | Bind extra buttons | ✅ **Built.** `What the mouse's back button does` |
| Middle click | Three-finger press as middle click | ✅ **Built.** A held key turns a click into a middle click |
| Apps to leave alone | Exclusions for mouse features | ✅ **Built**: one list for every mouse feature, and a shorter one for smooth scrolling alone |
| Extra click filter | Ignore accidental double clicks | ✅ **Built.** Ignores a second click within a set time, and counts what it ignored |
| Key debounce | Filter repeats from a worn keyboard | ✅ **Built.** Same, for a failing key |
| Super key | Caps Lock as a modifier combo | ✅ **Built.** A tap of the Windows key can open something else |
| Keyboard shortcuts | One place to manage them | ✅ **Built.** Every module with a shortcut has it on its own settings page |

## Clipboard, files and links (7)

| Feature | What it does | Islet |
|---|---|---|
| Clipboard history | Search text, images, files; pin | ✅ **Built** anyway — Ctrl+Alt+V, searchable, pinnable, skips password managers |
| Auto clear clipboard | Clear after a delay, sleep or lock | ✅ **Built.** `ClipboardAutoClear.cs`, on a delay or on sleep |
| Paste as plain text | Paste without the formatting it came with | 🪟 Ctrl+Shift+V does this in most apps |
| Shelf | Park files near the cursor while dragging | ✅ **Built.** `src/Islet.Modules.Shelf` |
| Finder shortcuts | Cut/paste to move, F2 rename | 🪟 Explorer already does |
| Clean URL | Strip tracking parameters | ✅ **Built.** `UrlCleaner.cs` strips tracking parameters |
| Disk image installer | Install from a mounted image | 🚫 No .dmg on Windows |

## Everyday tools (9)

| Feature | What it does | Islet |
|---|---|---|
| Dynamic Island | Music, notifications, timers around the camera cutout | ✅ **Built.** Notifications from other apps and the next meeting are off by default |
| AI agents | Follow Claude, Codex, Copilot, Cursor in the island | ✅ **Built.** `src/Islet.Modules.Agents` |
| Command bar | Search apps, files, clipboard; calculate; convert | ✅ **Built** in `src/Islet.Modules.Palette`. Finds installed apps, files and folders, runs every Islet feature, calculates and converts as you type, and searches the clipboard history after `clip:`. Other people can add commands with [plug-ins](samples/plugins/README.md), with no store, download or update on purpose. No currencies, which would need live rates |
| Quick panel | Floating palette of favourite tools | ✅ **Built.** Ctrl+Shift+Q, or `Islet.exe --quick` |
| Quick toggles | Appearance, desktop icons, eject, empty Trash, lock | ✅ **Built** into the quick panel |
| Quit apps | List open apps and quit them | ✅ **Built** into game mode — asks each app to close, never kills |
| Radial menu | Wheel of apps and shortcuts at the pointer | ✅ **Built.** `src/Islet.Modules.Radial` |
| Scratchpad | Autosaved tabbed notes with Markdown | ✅ **Built.** `ScratchpadWindow.xaml` |
| Cleaning mode | Lock the keyboard while wiping the screen | ✅ **Built.** `CleaningOverlay.cs` locks the keyboard and mouse for a set time |

## Capture and create (7)

| Feature | What it does | Islet |
|---|---|---|
| Screen capture | Screenshot, record, OCR, QR, colour picker in one | ✅ **Built** in `src/Islet.Modules.Capture` |
| Screenshot | Area, scrolling, annotate, redact, share link | ✅ **Built** in `src/Islet.Modules.Capture`. No scrolling capture, which cannot be made dependable without controlling other programs, and no sharing link |
| Screen recording | System audio, mic, trim, GIF | ✅ **Built** in `src/Islet.Modules.Capture`. A GIF is 30 seconds at most |
| Camera preview | Floating mirror | ✅ **Built.** `src/Islet.Modules.Camera` |
| Copy text from screen | Offline OCR | ✅ **Built** in `src/Islet.Modules.Capture`, in the languages Windows can read. Hindi is not one of them |
| Colour picker | HEX, RGB, HSL | ✅ **Built** in `src/Islet.Modules.Capture` |
| Media tools | Compress video, batch images, watermarks | ✅ **Built** in `src/Islet.Modules.Convert`. Pictures in batches: format, size, a limit in KB, turn, crop, watermark, private details out, one PDF, PDF pages to pictures. Audio and video change format and size through `ffmpeg`, with no limit in KB and no watermark |

## App management (6)

| Feature | What it does | Islet |
|---|---|---|
| App updates | One list across sources | ✅ **Built.** `UpdatesView.cs` over winget |
| Cleaner | Caches, logs, leftovers | ✅ **Built.** `CleanupCatalog.cs`, `FolderSize.cs`, `Recycler.cs` |
| Messaging downloads | Organise by retention rules | ✅ **Built.** Upkeep's Chat downloads tab: measure, preview, then the Recycle Bin and nothing else |
| Uninstaller | App plus its leftovers | ✅ **Built.** `UninstallRunner.cs`, plus registry, service and scheduled-task leftovers |
| Homebrew manager | Install packages without a terminal | ✅ **Built** on winget: search and install, updates, and a list of your apps to take to another PC |
| Port manager | Find and kill processes on ports | ✅ **Built.** Tray → Ports |

## Energy and display (4)

| Feature | What it does | Islet |
|---|---|---|
| Keep awake | Timer, lid closed, or while apps or power present | ✅ **Built.** Tray → Keep awake |
| Displays | Per-display brightness, software dimming | ✅ **Built** — WMI for the built-in panel, DDC/CI for external monitors, a capped software sheet for what neither can do |
| Extra brightness | Use XDR headroom | 🚫 No XDR displays on Windows |
| Bluetooth on sleep | Disconnect on sleep, restore on wake | ✅ **Built.** `src/Islet.Modules.Bluetooth`, by IOCTL rather than the service call, so a crash cannot leave a headset reconfigured |

---

## What Islet has besides

Not on Vorssaint's list, and each of them off until somebody switches it on.

| Feature | What it does | Where |
|---|---|---|
| Text tools | A small bar for the selected words: change the case, tidy the spaces, count, read aloud | `src/Islet.Modules.TextTools` |
| Paste in order | Copy several things, then paste them one after another | `PasteOrder.cs` in the clipboard module |
| Quick preview | Space on a file in File Explorer shows what is in it | `src/Islet.Modules.Preview` |
| Folder rules | Moves new files out of a folder by rules, after showing what it would do, and can undo it | `src/Islet.Modules.FolderRules` |
| Presenter tools | Draw on the screen, zoom in, dim it, show the keys that are pressed | `src/Islet.Modules.Presenter` |
| Eye breaks | A reminder to look away from the screen, which waits for a call or a full-screen program | `src/Islet.Modules.EyeBreaks` |
| Planner | To-dos typed in plain words, sticky notes, and a month with calendar files | `src/Islet.Modules.Planner` |
| Focus guard | Offers to put a distracting app away during a focus block | `src/Islet.Modules.FocusGuard` |
| Automations | When this happens, do that: an app, a time, a charger, a network | `src/Islet.Modules.Automations` |
| Setups | One click switches on what goes together, and one more puts it back | `Setups.cs`, on the Features page |

---

## Things you asked for that Vorssaint does **not** have

Worth saying plainly, because they were framed as ports:

- **Gaming mode.** Vorssaint has no gaming, performance or focus mode. The closest
  is "Cleaning Mode", which locks the keyboard so you can wipe the screen. A gaming
  mode is your own idea, not a port — which is fine, it just means there is no
  design to copy.
- **RAM cleaning.** Not in Vorssaint either, and for good reason: see the README.
- **A taskbar button.** Windows has blocked programmatic taskbar pinning since
  Windows 10, deliberately, to stop apps pinning themselves. Islet can ship a
  shortcut and tell you to right-click → Pin to taskbar; it cannot do it for you.
  That is a Windows restriction, not a gap in Islet.

---

## Fan control on this machine, specifically

I was wrong in an earlier conversation when I said this needs WinRing0, a
blocklisted kernel driver. There is a cleaner route: HP exposes a **BIOS WMI
interface**, and several projects drive Omen and Victus fans through it with no
driver at all — [victus-ctl](https://github.com/cumalibilgic/victus-ctl) (Rust,
Victus 16-r1xxx), [OmenFanPlus](https://github.com/C1nderC0ated/OmenFanPlus)
(.NET, no WinRing0) and [OmenMon-Reborn](https://github.com/seakyy/OmenMon-Reborn).

What is actually on this laptop, checked rather than assumed:

| | |
|---|---|
| Model | Victus by HP Gaming Laptop 15-fa1xxx |
| Board | **8BB2** |
| BIOS | **F.23**, 30 March 2026 |
| `hpqBIntM` in `root\wmi` | **Present** — the method interface those projects use |
| `HPBIOS_BIOSNumericSensor` | **Present** — where fan RPM lives |
| Reading either without admin | **Refused.** "Access to a CIM resource was not available" |

So three things are true at once. The driver-free path exists. It needs
administrator even to *read* a fan speed. And board 8BB2 is not one of the boards
those projects report as working — they target Victus 16-r1xxx and 15-fb0xxx — so
whether the commands do anything here is unknown until tried.

**The plan that followed from that:** a separate, opt-in `Islet.FanProbe.exe`
marked `requireAdministrator`, launched only when you ask for it and accept the UAC
prompt. Islet itself stays `asInvoker` forever. Anyone who never touches fan
control never sees a prompt, and the no-admin promise holds for them.

### The probe has now been run on this machine

Elevated, read-only, no BIOS method invoked. Verbatim from the report:

| Check | Result |
|---|---|
| `HPBIOS_BIOSNumericSensor` | **the class exists but has no instances** |
| `HPBIOS_BIOSStateSensor` | **none** |
| `MSAcpi_ThermalZoneTemperature` | `ACPI\ThermalZone\TZ01_0` — **49.1 °C** |
| `hpqBIntM` methods | `hpqBIOSInt0`, `…Int4`, `…Int128`, `…Int1024`, `…Int4096`, each taking `Object InData` |

So the safe route is exhausted. **On board 8BB2 there is no read-only source of fan
speed at all** — the sensor class HP publishes is empty. One temperature is
available, and even that needs administrator.

The opcode interface is present, which is how the projects above do it: they post
command bytes at `hpqBIOSInt128` and read the reply. That is the only remaining
route, and it is a different kind of risk. An opcode that means "report the fan
table" on a Victus 16 is not guaranteed to mean that on an 8BB2, and the component
on the other end is the embedded controller of a laptop with a discrete GPU.

### The read commands were then tried, and the board answered everything

Run elevated with `--read-opcodes`. Wire format from
[OmenHwCtl](https://github.com/GeographicCone/OmenHwCtl): class `hpqBDataIn` with
`Sign` = `53 45 43 55` ("SECU"), `Command` = `0x20008`, a per-operation
`CommandType`, invoked on `hpqBIntM` via `hpqBIOSInt<size>`.

| Command | Reply | Meaning |
|---|---|---|
| `0x10` fan count | `02 00 00 00` | **2 fans** |
| `0x2C` fan type | `01 00 00 00 …` | type 1 |
| `0x2D` fan level | `35 33 00 00 …` | 53 and 51 — first read as 5300 and 5100 rpm, since doubted; see below |
| `0x2F` fan table | `01 0C 18 00 …` | a table is present |
| `0x26` max fan status | `01 00 00 00` | max-fan flag set |
| `0x23` temperature | `00 00 00 00` | zero — see below |
| `0x35` throttling | `00 04 00 00 …` | answered |
| `0x28` system design | `87 00 00 00 00 D2 00 02 …` | answered |

**8 of 8 succeeded.** So board 8BB2 does speak the published command set, even
though no project lists it — which could not have been known without asking.

Two caveats on the numbers. `0x23` returns zero where the ACPI thermal zone
reports a real temperature, matching OmenMon's own note that the BIOS temperature
reading is unreliable; the thermal zone is the better source. And `0x2D` returning
`0x35`/`0x33` is being read as hundreds of rpm because that is how OmenMon reads
it. **That reading did not survive a load test:** the CPU zone went from 52 to
97 °C and the level stayed between 52 and 54. It is not a live fan speed here.

Writes remain untried, but they are no longer impossible in the code.
`BiosCalls.AllowedWrites` permits set-fan-level (`0x2E`) and set-max-fan (`0x27`);
set-fan-table (`0x32`) and set-fan-mode (`0x1A`) are still refused. The control loop
sends nothing unless the helper is started with `--allow-fan-control`, and Islet
never passes it. [FAN-CONTROL.md](src/Islet.FanProbe/FAN-CONTROL.md) says why.

What would make *writing* defensible, in order:

1. ~~Send only documented **read** opcodes, one at a time, logging each reply.~~ Done.
2. Never write a fan speed without a watchdog that hands control back to the
   firmware if Islet stops — because the failure mode of a half-finished fan
   controller is a laptop whose fans are off.

The board **answers** the fan query, whatever the number is worth. Showing it in Islet is a
separate architectural problem, though: every read needs administrator, and Islet
itself must stay `asInvoker`. That means a small elevated helper running
alongside, started once with one UAC prompt, feeding readings back to Islet over a
named pipe. That is a real design — it is how several Windows monitoring tools do
it — but it is a background process with administrator rights, and it should not
be built without the user understanding that.

---

# What is missing that is not a feature

Vorssaint's list is about what an app *does*. These are the things that decide whether
anyone else can use what Islet already does. Checked on 23 December 2026.

| Gap | Where it stands |
|---|---|
| **Unsigned binaries** | No Authenticode certificate, so SmartScreen warns on the first run of a download and the fan helper shows the yellow elevation prompt. A certificate costs money and is issued to a verified identity; nothing in the code can substitute. |
| **Not in winget** | The manifests are written and have not been submitted. |
| **Mostly English** | Islet can now speak other languages (`src/Islet.Core/Languages`), and the setting is there. Only Pomodoro has been translated so far, into Hindi that no native speaker has read yet. Everything else is still in English. |
| **One machine, one configuration** | Everything has been run on one HP Victus: 1920×1080 at 125%, Windows 11 build 26300. Not an AMD machine, a 4K screen, Windows 10 or a non-English Windows. [OTHER-MACHINES.md](OTHER-MACHINES.md) says what was reasoned about instead. |
| **A second monitor** | The island and the menu bar can be put on any display, and the shelf and scratchpad follow the pointer. No second display has ever been connected to check. |
| **Module READMEs are session notes** | They read as engineering handovers to a stranger. |
---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
