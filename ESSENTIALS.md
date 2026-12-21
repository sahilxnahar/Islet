# What Islet still needs, in the order it needs it

Three sources went into this: Vorssaint's GitHub README (66 features), the
vorssaint.com landing page (76 — ten the README never mentions), and Islet's own
code, checked function by function rather than from memory on 19 December 2026.

Vorssaint is macOS 14+, Apple Silicon only, GPL-3.0, 39.2k stars. Islet shares no
code with it and is MIT. Where Windows already does something well, the right
answer is to say so and not build it.

---

## The ten features on the website that the README left out

Eight of the ten are now built. This table went stale three times in one day —
each time it listed as missing something that had shipped hours earlier — so it
now carries where each one lives, and the date it was last checked against the
repository rather than against memory.

Last checked against the tree: 22 December 2026.

| Feature | State | Where |
|---|---|---|
| **Watch** | Built | `src/Islet.Modules.Watch` |
| **Downloads watch** | Built | `DownloadWatcher.cs`, `DownloadDetector.cs` in the island |
| **Accessory battery alerts** | Built | `src/Islet.Core/AccessoryBattery.cs`, rules in Alerts |
| **Audio device priority** | Built | `src/Islet.Modules.Audio` |
| **Connected devices** | Built | the menu bar's `MetricSampler` |
| **Disks** | Built | `src/Islet.Modules.MenuBar/Drives.cs` |
| **Wallpaper** | Built | `src/Islet.Modules.Wallpaper` |
| **Reactive bars** | Built | `LevelBars.cs`, `AudioLevelMeter.cs` in the island |
| **Lyrics** | Not built | no code; needs a lyrics source, which is the hard part |
| **Up next** | Not built | no code; the media session API exposes no queue |
| **Companion** | Not built | a character in the island; delight, no utility |
| **Gestures** | Not built | swipes and drags on the island itself |

Not on that list and built anyway: a camera preview
(`src/Islet.Modules.Camera`), which Windows has no equivalent of at all.

## Tier 1 — essential, and not optional if Islet is for other people

These are not features. They are the reasons a stranger would stop using it.

| # | What | Why it is first |
|---|---|---|
| ~~1~~ | ~~**Any monitor, not just the primary**~~ | ✅ Built. `Screens.Resolve` picks the display, and the island is moved onto it when it is on the wrong one. Reasoned through and checked in code — **never watched on a second physical monitor**, because this machine has one screen. |
| ~~2~~ | ~~**A light theme**~~ | ✅ Built. Two palettes in one swappable slot, about 400 references converted to DynamicResource, following Windows live through both the broadcast and a registry watch. |
| 3 | **Accessibility** | Much improved, and still not finishable by a script. Every focusable control in the whole suite is named — 546 across 46 surfaces on the run that wrote this, 28 sidebar pages plus all eighteen of the windows people reach by hot key, checked by `src/Islet.App/run-accessibility-checks.ps1`, which opens those windows through `src/Islet.A11y.Harness` because no script on this machine can press a hot key. It also fails on a list row wearing the bound object's `ToString`, which is how a list of the user's own replacements came to announce itself as a C# record, and reports bindings WPF could not resolve — the switcher's subtitle line had been blank for its whole life for exactly that reason. A visible focus ring exists, the island can be reached from the keyboard, and a high-contrast palette is defined, mechanically checked and has now been seen on a real high-contrast desktop. What remains is the part no checker covers: **nobody has ever listened to Islet with Narrator**, the island itself is still not walked, and a name can be present, well formed and still say the wrong thing. |
| ~~4~~ | ~~**Continuous integration**~~ | ✅ Built and green. Sixteen suites, about 3,343 checks. Its first real run earned its keep twice over: it failed on a `Task.WhenAny`-against-`Task.Delay` timer leak the runner's newer SDK flagged and this machine's SDK did not, and then showed that the workflow had never once run on a push — a `push` filter naming only `tags-ignore` does not fire on branch pushes, so three runs that looked like push builds were Dependabot pull requests. |
| ~~5~~ | ~~**Updates that update**~~ | ✅ Built. Download, checksum, installer-or-portable install, a swap that keeps the old version until the new one starts, and a rollback that was watched working. Off by default. Never run against the real GitHub, because nothing is published. |
| 6 | **A release that exists** | Half done. The source is public at `github.com/sahilxnahar/Islet` under MIT, and CI builds every push. But no release has been cut, the Inno Setup script has still never been compiled — Inno Setup is not installed on this machine — and the updater has therefore never run against a real GitHub release. |
| 7 | **A signing certificate** | Unsigned, so SmartScreen warns on first run and the sensor helper raises an unknown-publisher prompt. Costs money; nothing in the code substitutes. |

## Tier 2 — the features that make Islet worth installing

Ranked by what Windows cannot already do.

| # | Feature | Why |
|---|---|---|
| ~~1~~ | ~~**Per-display brightness**~~ | ✅ Built. WMI for the panel, DDC/CI for external monitors, a capped software sheet below both. Verified on the built-in panel; no second monitor here to try DDC/CI on. |
| ~~2~~ | ~~**Alerts**~~ | ✅ Built. Sustained-breach rules that latch and re-arm only past a margin, so a reading sitting on the threshold cannot re-fire on its own noise. Off by default. |
| ~~3~~ | ~~**Scroll direction**~~ | ✅ Built, with linear scrolling beside it. The glide pays in whole notches: measured in a real `ScrollViewer`, one notch delivered as 13 fragments summing to 120 moved the window thirteen times too far, because applications that count wheel events rather than measure them see each fragment as a notch. Fine steps exist, off, with that reason on the page. |
| ~~4~~ | ~~**Smooth scrolling**~~ | ✅ Built. Browsers and Office are excluded by default because they animate their own. |
| ~~5~~ | ~~**Shelf**~~ | ✅ Built. Drag files on and off; the atomic write it brought with it was better than Core's and replaced it. |
| ~~6~~ | ~~**Scratchpad**~~ | ✅ Built, alongside the shelf. |
| ~~7~~ | ~~**Disk cleaner**~~ | ✅ Built. Names every path and its size before deleting, and refuses anything above a depth floor. |
| ~~8~~ | ~~**Uninstaller**~~ | ✅ Built. Runs the publisher's own uninstaller first, waits, then offers the leftovers with evidence for each. Nothing ticked by default; folders go to the Recycle Bin, registry keys are exported before removal and no export means no removal. |
| ~~9~~ | ~~**winget manager**~~ | ✅ Built. |
| ~~10~~ | ~~**Microphone tools**~~ | ✅ Built — one shortcut mutes every input, with an indicator. |
| ~~11~~ | ~~**Output switcher**~~ | ✅ Built, with a device priority list and ducking on unplug. |
| ~~12~~ | ~~**Mouse buttons**~~ | ✅ Built — side buttons, click filter, key debounce, each with a live suppressed count. Untested on real hardware: this machine has a touchpad and no mouse. |
| ~~13~~ | ~~**Clean URL**~~ | ✅ Built. Removal is by explicit name, never inference, with host-scoped rules — `si` is tracking on YouTube and meaningful on Spotify — and anything that redirects is left alone entirely. |
| ~~14~~ | ~~**Auto-clear clipboard**~~ | ✅ Built. Off by default; on a timer, on lock or on sleep, each armed on its own. |
| ~~15~~ | ~~**AI agents in the island**~~ | ✅ Built. |
| ~~16~~ | ~~**Radial menu**~~ | ✅ Built, drawing its ring from the palette's command list rather than keeping a second one. |
| ~~17~~ | ~~**Cleaning mode**~~ | ✅ Built. |
| 18 | **Camera preview** | Check the camera before a call. The last unbuilt item on this list. |

## Not worth building — Windows or an installed app already wins

Clipboard history is Win+V and Ditto. Screen capture, recording and scrolling
screenshots are ShareX. A command bar is Flow Launcher. OCR and the colour picker
are PowerToys. Window snapping is Snap Layouts and FancyZones. App updates are
`winget upgrade --all`. Fan control is FanControl by Rem0o, which handles the
per-board mess properly — Islet reads fan speeds and stops there, deliberately.

Islet built its own clipboard history, palette and snapping anyway, because they
are better integrated here. That reasoning does not extend to screen recording or
a media editor, which are months of work against mature free software.

## Does not apply to Windows

Dock preview and Dock clicks, the green maximise button, Spaces order, Homebrew,
disk-image installs, and XDR brightness.

---

## The shortcut manager, now built

Every action lives on one page and can be bound to any combination. It ships
almost entirely unbound on purpose: claiming a dozen keys on first run would
collide with whatever is already installed, and nobody would know which keys had
gone. The palette keeps Ctrl+Space.

Four of the five old mechanisms are still in place underneath — snapping's
`ShortcutHost`, the clipboard's own `RegisterHotKey`, tray tidy's own class. They
work, but they are not on the page yet. Moving them onto the registry is the next
piece of this.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
