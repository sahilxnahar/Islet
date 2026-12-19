# Islet.Modules.Clipboard

Clipboard history for Islet. Everything you copy, searchable, pasted back into
whatever you were in with one press of Enter.

Module id `clipboard`, off by default. Nothing in it runs until the user switches
it on, and `Stop()` leaves nothing behind but the JSON file.

## What it does

- **Watches, does not poll.** A message-only window (`HWND_MESSAGE`) registered
  with `AddClipboardFormatListener` receives `WM_CLIPBOARDUPDATE`. There is no
  timer anywhere in the module: when nothing is copied, nothing runs.
- **Text and images.** Text is kept verbatim up to 256 KB. Images are scaled so
  the long edge is at most 1600 px, written as PNGs in
  `%APPDATA%\Islet\clipboard-images`, and referenced by file name from the
  history. Thumbnails are decoded at 96 px the first time a row scrolls into
  view and released when the window closes.
- **Source app.** Taken from `GetClipboardOwner()` (falling back to the
  foreground window) and shown on each row. Blank for an elevated app, which an
  ordinary process cannot open to ask.
- **A global hotkey**, `Ctrl+Shift+V` by default, through `RegisterHotKey`. Not
  Win+V — Windows owns that one. Configurable, and press it again to dismiss.
- **The window**: instant substring search as you type, ↑/↓/PgUp/PgDn to move
  without leaving the search box, Enter to paste into the window you came from,
  Ctrl+P to pin, Delete to remove, Esc to close, click-away to close. It opens
  centred on the monitor the pointer is on, and it is built once and then shown
  and hidden rather than recreated.
- **Persistence.** `%APPDATA%\Islet\clipboard.json`, written three seconds after
  the last change rather than on every copy, temp-file-then-move so a crash
  cannot truncate it. Cap 200 entries by default; images capped separately at 30
  because one screenshot costs about what a thousand lines of text cost. Pinned
  entries are never trimmed and are not counted against either cap.
- **Its own settings file**, `%APPDATA%\Islet\clipboard-settings.json`. Nothing
  was added to `Islet.Core.Settings`.
- **A settings page** via `IConfigurableModule.CreateSettingsView()`: hotkey
  (press the combination into the box), both caps, the ignore list, and *Forget
  everything*. Nothing in `Islet.App` calls `CreateSettingsView` yet, so the page
  exists and renders but is not reachable from the UI until the host wires it up.

## Privacy

This is the part that had to be right.

- **The log never sees clipboard contents.** Only module state, counts and
  exception type names. Grep the module for `Log.Write` — no call takes text, a
  window title or an entry's content.
- **`ExcludeClipboardContentFromMonitorProcessing`** — if an app puts this format
  on the clipboard, the copy is not recorded at all. Presence is the whole
  signal.
- **`CanIncludeInClipboardHistory`** — a DWORD; an explicit `0` means the copy is
  not recorded. Absent means no opinion.
- If either marker is present but cannot be read, the copy is **skipped**.
  Getting that wrong in the other direction would put a password in the history.
- **Password fields.** When the copying app's focused control is a Win32 edit
  with `ES_PASSWORD` — or answers `EM_GETPASSWORDCHAR` with a mask character —
  the copy is skipped. `SendMessageTimeout` with `SMTO_ABORTIFHUNG` is used so a
  busy app cannot stall Islet.
- **An ignore list** of process names, empty by default, matched
  case-insensitively against the clipboard owner. `.exe` is accepted and
  stripped. This is on top of the markers, not instead of them.
- Nothing leaves the machine. No network calls, no telemetry, no administrator.
- *Forget everything* empties the list and deletes every stored PNG. Orphaned
  PNGs are deleted on every save, so an image the user removed does not linger.

## What I verified by running it

A throwaway WPF host was built outside the repo, referenced this project, and
drove the real module. Three passes, all green. It left `%APPDATA%\Islet`
exactly as it found it (backing up and restoring any existing files, and
restoring the clipboard).

End to end, with a second process as the paste target and real synthesised
keystrokes:

- the real global `Ctrl+Shift+V` opens the window from another app's foreground;
- three copies are captured, newest first, with the source app recorded;
- a copy marked `ExcludeClipboardContentFromMonitorProcessing` is not recorded;
- a copy marked `CanIncludeInClipboardHistory = 0` is not recorded;
- the search box has focus on open; typing `needle` filters six entries to one;
- Enter pastes into the **other process's** text box — the exact text arrived,
  the window hid itself, and the target was foreground afterwards;
- Ctrl+P pins, Esc closes, Delete removes (6 → 5);
- stopping and restarting the module reloads the same entries with the pin
  intact.

Privacy and storage, checked against the written JSON:

- a copy made while a real Win32 `ES_PASSWORD` edit had focus was skipped, while
  an identical **unmasked** edit's copy was recorded — the control that shows the
  skip was the password style and not merely "an edit box was focused";
- with `ignoredApps: ["ClipHost"]`, nothing at all was recorded;
- an image was captured, its PNG written beside the history, its dimensions
  recorded, and `clipboard.json` stayed at 443 bytes — no image bytes in it;
- with the cap at 5, eight copies left the newest 5 and dropped the oldest;
- an orphaned PNG was deleted on the next save;
- selecting an image row and pressing Enter put a bitmap back on the clipboard;
- `%APPDATA%\Islet\log.txt` after all of it contains only lines like
  `clipboard: watching, hotkey 'Ctrl+Shift+V'` and `clipboard: loaded 3 entries`.

The window and the settings page were rendered and looked at, on this machine's
scaling, against `SettingsWindow.xaml`'s palette.

Build: `0 Warning(s), 0 Error(s)` with `TreatWarningsAsErrors` and
`AnalysisLevel=latest-recommended`.

## What I could not verify

- **Non-Win32 password fields.** A password box in a browser, Electron or a
  modern XAML app is drawn by its own framework and is invisible to
  `GetGUIThreadInfo`, so the `ES_PASSWORD` check cannot see it. Those apps are
  expected to set the clipboard markers instead, and Islet honours those — but I
  could not test a real password manager, only synthetic markers. If you have
  one installed, copying from it is the one manual check worth doing.
- **Another app already holding `Ctrl+Shift+V`.** `RegisterHotKey` failing is
  handled — it is logged and the window says so — but nothing on this machine
  was holding the combination, so that path ran only in theory.
- **Elevated source apps.** The "source app is blank" path was not exercised; no
  elevated app was copied from.
- **Multi-monitor placement.** `MonitorFromPoint` + `GetMonitorInfo` is used and
  works on this single screen; a second monitor at a different scale factor is
  untested.
- **The settings page inside the real app.** It renders and its Save and Forget
  paths were exercised, but `Islet.App` does not call `CreateSettingsView` yet,
  so it has never been seen inside the settings window.
- **Long-run memory.** The design keeps it small — no image pixels in memory,
  thumbnails released on close — but nothing ran for hours.

## Files

| | |
|---|---|
| `ClipboardModule.cs` | `IModule`; owns the watcher, the store and the window |
| `ClipboardWatcher.cs` | message-only window, format listener, hotkey, every privacy check |
| `ClipboardStore.cs` | the list, `clipboard.json`, dedupe, trimming, image files |
| `ClipboardEntry.cs` | one entry; also what the list binds to |
| `ClipboardOptions.cs` | `clipboard-settings.json` and hotkey parsing |
| `ClipboardHistoryWindow.xaml` | the window |
| `ClipboardSettingsView.xaml` | the settings page |
| `Paster.cs` | puts an entry back and synthesises Ctrl+V |
| `NativeMethods.cs` | the Win32 surface |

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
