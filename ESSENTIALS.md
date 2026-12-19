# What Islet still needs, in the order it needs it

Three sources went into this: Vorssaint's GitHub README (66 features), the
vorssaint.com landing page (76 — ten the README never mentions), and Islet's own
code, checked function by function rather than from memory on 19 December 2026.

Vorssaint is macOS 14+, Apple Silicon only, GPL-3.0, 39.2k stars. Islet shares no
code with it and is MIT. Where Windows already does something well, the right
answer is to say so and not build it.

---

## The ten features on the website that the README leaves out

Worth knowing about, because they are where the product is actually going.

| Feature | What it is |
|---|---|
| **Watch** | Turns a region of any window into a live activity in the Dynamic Island. The most interesting idea in the whole product, and nothing on Windows does it. |
| **Companion** | A character that lives in the island. Pure delight, no utility. |
| **Lyrics / Up next / reactive bars** | Music extras in the island. |
| **Downloads watch** | The island notices new files in Downloads. |
| **Accessory battery alerts** | Warns when a mouse, keyboard or headset is low. |
| **Gestures** | Swipes and drags on the island itself. |
| **Audio device priority** | An ordered list of outputs; the first one present wins. |
| **Connected devices** | A count of attached USB devices in the monitor. |
| **Wallpaper** | A wallpaper tool. |
| **Disks** | Per-disk detail in the system monitor. |

---

## Tier 1 — essential, and not optional if Islet is for other people

These are not features. They are the reasons a stranger would stop using it.

| # | What | Why it is first |
|---|---|---|
| 1 | **Any monitor, not just the primary** | The island is pinned to `SystemParameters.PrimaryScreenWidth`. Plug in an external display and it stays on the laptop panel with no way to move it. Laptop-plus-monitor is the normal setup. |
| ~~2~~ | ~~**A light theme**~~ | ✅ Built. Two palettes in one swappable slot, about 400 references converted to DynamicResource, following Windows live through both the broadcast and a registry watch. |
| 3 | **Accessibility** | Not one `AutomationProperties` in twenty-four XAML files. A screen reader finds unlabelled buttons; the island cannot be reached from the keyboard. A suite whose premise is that everyone gets the most from their machine cannot lock out the people who need it most. |
| 4 | **Continuous integration** | No `.github` at all. Ten of thirteen projects have no tests. Every check so far has been one person on one machine. |
| ~~5~~ | ~~**Updates that update**~~ | ✅ Built. Download, checksum, installer-or-portable install, a swap that keeps the old version until the new one starts, and a rollback that was watched working. Off by default. Never run against the real GitHub, because nothing is published. |
| 6 | **A release that exists** | Nothing is published. The Inno Setup script has never been compiled. |
| 7 | **A signing certificate** | Unsigned, so SmartScreen warns on first run and the sensor helper raises an unknown-publisher prompt. Costs money; nothing in the code substitutes. |

## Tier 2 — the features that make Islet worth installing

Ranked by what Windows cannot already do.

| # | Feature | Why |
|---|---|---|
| ~~1~~ | ~~**Per-display brightness**~~ | ✅ Built. WMI for the panel, DDC/CI for external monitors, a capped software sheet below both. Verified on the built-in panel; no second monitor here to try DDC/CI on. |
| ~~2~~ | ~~**Alerts**~~ | ✅ Built. Sustained-breach rules that latch and re-arm only past a margin, so a reading sitting on the threshold cannot re-fire on its own noise. Off by default. |
| 3 | **Scroll direction** | Invert the mouse wheel without inverting the trackpad. Windows cannot do this at all. |
| 4 | **Smooth and linear scrolling** | Each notch the same distance regardless of spin speed. |
| 5 | **Shelf** | Park files and text near the cursor mid-drag. Nothing on Windows does this. |
| 6 | **Scratchpad** | Autosaved notes in tabs, in a window or in the island. |
| 7 | **Disk cleaner** | Caches, logs, Windows Update leftovers. Honest disk cleaning — **not** RAM cleaning, which is a myth: `EmptyWorkingSet` forces out pages that immediately fault back in. |
| 8 | **Uninstaller** | Windows uninstall leaves caches, registry keys and helpers behind. |
| 9 | **winget manager** | A window over `winget` — search, install, update, remove. Genuinely useful and almost free to build. |
| 10 | **Microphone tools** | One shortcut that mutes every input, with an indicator. |
| 11 | **Output switcher** | Switch audio output by shortcut; duck when headphones are unplugged. |
| 12 | **Mouse buttons** | Bind the side buttons; filter double-clicks from a worn switch; debounce a failing keyboard. |
| 13 | **Clean URL** | Strip tracking parameters when copying a link. |
| 14 | **Auto-clear clipboard** | Clear the system clipboard on a timer, on sleep or on lock. Genuinely private, and small. |
| 15 | **AI agents in the island** | Follow Claude, Codex and Copilot. Nothing on Windows does it. |
| 16 | **Radial menu** | A wheel of apps and actions around the pointer. |
| 17 | **Cleaning mode** | Lock the keyboard while wiping the screen. Twenty lines, oddly delightful. |
| 18 | **Camera preview** | Check the camera before a call. |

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
