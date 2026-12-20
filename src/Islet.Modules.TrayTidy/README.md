# Tray tidy

A readable list of the notification icons Windows has hidden, on a keyboard
shortcut. Click a row to activate that icon.

This is the Bartender/Ice idea for the Windows notification area — and the short
version of what follows is that **Windows 11 will not let anyone implement the
whole idea**, Microsoft's own Settings app included. What this module ships is
the part that works, and this file says plainly which part that is.

Everything below was measured on **Windows 11 Home 26300** on 19 December 2026,
not inferred from documentation.

---

## What the module does

**Reveal panel.** Press the shortcut (`Ctrl+Shift+H` by default) and a panel
appears by the clock listing every hidden icon: its real picture, its name, and
its current status line. Clicking a row delivers a left-click to the owning
application, exactly as clicking the icon in the shell's own flyout would.
Escape, or clicking away, dismisses it.

The shell's flyout is a grid of sixteen-pixel pictures with no labels; finding
the right one means hovering each in turn and waiting for a tooltip. This panel
is the same icons with their names written next to them.

**A read-only view of the notification area** in the settings page: everything
the shell is showing, taskbar and flyout, with where each one currently sits.

**Pinning**, which does not work on this build. It is switched off, and the
settings page says why in as many words. See below.

Nothing is enabled on a fresh install: `EnabledByDefault` is `false`, because
the module takes a system-wide shortcut.

---

## How the tray is read, and why

Two sources, because neither is enough alone.

**`HKCU\Control Panel\NotifyIconSettings`** — Windows 11 keeps one subkey per
icon it has ever seen. Each holds the owning executable (as a
`{KNOWNFOLDERID}\relative\path.exe` string), the tooltip at the time it was
first recorded, and `IconSnapshot`: a **PNG of the icon**. That snapshot is the
only way to draw an icon for an application that is not running, and it is where
every picture in the panel comes from.

What the registry cannot tell you is what is on screen right now. It never
forgets an entry, so a machine accumulates rows for applications uninstalled
months ago — this one had 31 rows for 18 live icons.

**UI Automation** — reports what the shell is actually showing. Icons on the
taskbar have automation id `SystemTrayIcon`; icons in the flyout have
`NotifyItemIcon`, and expose `InvokePattern`, which is how a row click works.

The two are joined by name, in three passes: exact tooltip, then prefix (the
registry remembers `ShareX` where the live icon now says `ShareX 22.5`), then
executable name. On this machine that matched 12 of 16 hidden icons. A row that
matches nothing is drawn with a blank tile rather than a guessed icon — a wrong
icon is worse than no icon.

### Why not `TB_GETBUTTON`

The classic technique — find `ToolbarWindow32` inside `Shell_TrayWnd`, read
`TBBUTTON` structures out of Explorer's address space — **cannot work on Windows
11 any more**, and this was checked rather than assumed:

```
Shell_TrayWnd
  Windows.UI.Composition.DesktopWindowContentBridge
  TrayNotifyWnd          <- 0 child windows
  ReBarWindow32
```

`TrayNotifyWnd` has no children at all, there is no `ToolbarWindow32` anywhere
under `Shell_TrayWnd`, and `NotifyIconOverflowWindow` does not exist. The
notification area is a XAML island: the icons are not windows, so there is
nothing to send a message to and nothing to read across a process boundary. UI
Automation is the only remaining interface that can see them, and unlike the
toolbar trick it is a documented one.

---

## Pinning: measured, and it does not work

`IsPromoted` under each `NotifyIconSettings` subkey is the real flag — `1` for
"on the taskbar", `0` or absent for "in the flyout". It is genuinely the right
value, and the shell genuinely watches it. It still does not do the job.

What was measured, on build 26300:

| Step | Result |
| --- | --- |
| Write `IsPromoted=1` | Settings' "Other system tray icons" page shows that icon **On** — so the value is read |
| Look at the taskbar | Icon is **not there** |
| Open the hidden-icons flyout | Icon has **gone from the flyout too**, within ~2 seconds — so the shell is watching the value live |
| `SHChangeNotify`, `WM_SETTINGCHANGE`, broadcast `TaskbarCreated` | No change |
| Restart Explorer | No change |
| Delete the value again | Icon is **back in the flyout within ~3 seconds** |
| Toggle the same icon with **Windows' own Settings page** | Exactly the same: registry flips, taskbar does not |

So the net effect of pinning an icon on this build is that it disappears from
both places. Microsoft's own UI has the same defect, which says this is the
shell's rendering and not something a third party can route around.

Because of that:

- Pinning is **off by default**. The settings page states the finding above and
  offers a "Let me try it anyway" checkbox; the per-icon controls only appear
  once that is ticked.
- Every value written is recorded in the settings file along with **what was
  there before**, including the difference between `0` and the value being
  absent.
- "Put every icon back the way it was" undoes the lot, and `Stop()` does the
  same automatically — so switching the module off in Islet leaves the tray
  exactly as it was found. This is verified by `--pintest` in the harness.

One wrinkle worth knowing: restoring deletes the value, and Explorer then writes
a `0` back of its own accord a second or two later. `0` and absent both mean
"not promoted", so the icon's state is identical; the stray `0` is Windows'
normalisation, not residue from Islet.

---

## The shortcut

`Ctrl+Shift+H` by default, and the module claims it **only while it is running**.
Switched off — which is how it ships — it holds nothing, and the settings page
says so rather than blaming a conflict that does not exist. There are exactly
three things it can say, one per real state: the module is off and the gesture
is merely saved; the key is held and works; or Windows refused it and none is
held. The log says the same three things.

That is worth spelling out because it was wrong until it was checked: the page
told everyone who had not yet switched the module on that their shortcut was
"taken by something else", and changing it then grabbed a system-wide key for a
feature that was not running and would not respond to it.

## Limits

- **Reading the hidden icons opens the shell's flyout for a moment.** Those
  icons do not exist in any tree until it is open, so there is no way around it.
  It is why the settings list has a Rescan button instead of refreshing itself.
- **Finding the chevron depends on its English name.** It is located by looking
  for `Hidden Icons` in the accessible name — the name is not stable even in
  English (it reads `Show Hidden Icons Hide` while the flyout is open), and
  there is no stable automation id to use instead. On a non-English Windows the
  panel will report that it could not find the button rather than silently
  showing nothing.
- **A row click is a single left-click.** Plenty of tray icons — ShareX,
  Everything — only open their window on a double-click, so a single click
  appears to do nothing. That is the application's behaviour, not a failure to
  deliver: a probe tray icon logged `MouseUp Left` and `Click` when invoked this
  way.
- **Icons with no registry match draw a blank tile.** Four of sixteen here:
  WhatsApp and Intel DSA record an empty tooltip, and Windows Security and
  Bluetooth are shell-owned entries keyed by GUID.
- Windows 11 only. On Windows 10 the notification area really is a toolbar with
  real windows, and none of this applies; the module reports itself unavailable.

---

## Files

| File | What it is |
| --- | --- |
| `TrayTidyModule.cs` | `IModule` + `IConfigurableModule`. Id `tray-tidy`. Owns the hotkey, the panel and the undo record. |
| `NotifyIconRegistry.cs` | Reads and writes `NotifyIconSettings`; expands `{KNOWNFOLDERID}` paths. |
| `TrayScanner.cs` | UI Automation: what is on the taskbar, what is in the flyout, and clicking one. |
| `TrayCatalogue.cs` | Joins the two, decodes the PNG snapshots. |
| `RevealWindow.xaml` | The panel. |
| `TrayTidySettingsView.xaml` | The settings page. |
| `HotKey.cs` | One `RegisterHotKey`, owned and released by this module. |
| `TrayTidyOptions.cs` | `%APPDATA%\Islet\traytidy-settings.json`. |
| `harness\` | Runs the module outside Islet against the real shell. Not in the solution. |

## Settings file

`%APPDATA%\Islet\traytidy-settings.json`:

```json
{
  "Hotkey": "Ctrl+Shift+H",
  "EnablePinning": false,
  "Changed": {}
}
```

`Changed` is the undo record. It is empty whenever the module has nothing to put
back, which is the normal state.

## The harness

Not part of the build; it is how the claims above were checked.

```powershell
dotnet build src\Islet.Modules.TrayTidy\harness\Islet.Modules.TrayTidy.Harness.csproj -c Release
```

| Argument | What it does |
| --- | --- |
| *(none)* | Opens the reveal panel. |
| `--report <path>` | Scans and writes down what it found. |
| `--invoke "<name>"` | Clicks one hidden icon by name. |
| `--pintest` | Pins an icon, stops the module, and checks the registry went back. |
| `--render <path.png>` | Renders the settings page to a file. |
| `--settings` | Opens the settings page in a window. |
| `--nostart` | Skips `Start()`, reproducing the switched-off state a user meets first. Combine with the two above. |
| `--hotkeytest "<gesture>"` | Checks whether changing the shortcut claims a system-wide key, and whether it should have. |

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
