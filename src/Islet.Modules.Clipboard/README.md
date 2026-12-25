# Islet.Modules.Clipboard

Clipboard history for Islet. Everything you copy, searchable, pasted back into
whatever you were in with one press of Enter.

Module id `clipboard`, off by default. Nothing in it runs until the user switches
it on, and `Stop()` leaves nothing behind but the encrypted history.

## What it does

- **Watches, does not poll.** A message-only window (`HWND_MESSAGE`) registered
  with `AddClipboardFormatListener` receives `WM_CLIPBOARDUPDATE`. There is no
  timer anywhere in the module: when nothing is copied, nothing runs.
- **Text and images.** Text is kept verbatim up to 256 KB. Images are scaled so
  the long edge is at most 1600 px, written as encrypted PNGs in
  `%APPDATA%\Islet\clipboard-images`, and referenced by file name from the
  history. Thumbnails are decoded at 96 px the first time a row scrolls into
  view and released when the window closes.
- **Source app.** Taken from `GetClipboardOwner()` (falling back to the
  foreground window) and shown on each row. Blank for an elevated app, which an
  ordinary process cannot open to ask.
- **A global hotkey**, `Ctrl+Alt+V` by default, through `RegisterHotKey`. Not
  Win+V — Windows owns that one. Configurable, and press it again to dismiss.
- **The window**: instant substring search as you type, ↑/↓/PgUp/PgDn to move
  without leaving the search box, Enter to paste into the window you came from,
  Ctrl+P to pin, Delete to remove, Esc to close, click-away to close. It opens
  centred on the monitor the pointer is on, and it is built once and then shown
  and hidden rather than recreated.
- **Searched from the command palette.** `clip:` there looks through the same entries, in
  the same order, and pastes the same way. The module hands over a line for each row on
  show and never the list, and only while it is on. See `ClipboardSearch.cs` and
  `IPrivateHistory` in `Islet.Core`.
- **Persistence.** `%APPDATA%\Islet\clipboard.dat`, encrypted by Windows for your
  account (DPAPI), so a backup, another account or a removed disk does not give it
  away. A program running as you still could read it. Up to 0.2.0 it was the
  readable `clipboard.json`; the first start after updating encrypts that file and
  the stored images and deletes the readable copies. Written three seconds after
  the last change rather than on every copy, temp-file-then-move so a crash
  cannot truncate it. Cap 200 entries by default; images capped separately at 30
  because one screenshot costs about what a thousand lines of text cost. Pinned
  entries are never trimmed and are not counted against either cap.
- **Its own settings file**, `%APPDATA%\Islet\clipboard-settings.json`. Nothing
  was added to `Islet.Core.Settings`.
- **Two privacy features**, both off by default: tracking parameters stripped
  from copied links, and the clipboard emptied automatically. Each has its own
  section below.
- **A settings page** via `IConfigurableModule.CreateSettingsView()`: hotkey
  (press the combination into the box), both caps, the ignore list, link
  cleaning, auto-clear, and *Forget everything* — one page, not two. Nothing in
  `Islet.App` calls `CreateSettingsView` yet, so the page exists and renders but
  is not reachable from the UI until the host wires it up.

## Cleaning tracking parameters out of copied links

Off by default (`cleanLinks`). With it on, copying a link that carries tracking
puts the clean version on the clipboard instead.

**Removal is by an explicit list of names.** There is no "looks like tracking"
rule, no entropy test, no inference from the value. A parameter `UrlCleaner` has
never heard of survives, every time. The only prefix rule is `utm_`, because that
is a namespace Urchin minted in 1998 and nothing else uses it.

**Names that are load-bearing somewhere are scoped to the hosts that invented
them.** `si` is a share token on YouTube and a required token on Spotify; `t` is a
share token on X and a video timestamp on youtu.be. A flat global list cannot tell
those apart, so there are three tables instead of one: global names, names removed
only on named hosts, and an exception table of names kept on named hosts even if
something else would have removed them. The exception table is belt and braces —
`si` is not global today, so Spotify is already safe; the entry is there so it
stays safe if a future edit promotes it.

**Anything that redirects is left completely alone.** A known shortener, a path
segment such as `/redirect`, or any parameter whose value is itself a URL (plain
or percent-escaped) means the query *is* the destination, and nothing is touched.

**Nothing else about the URL changes.** The rebuild is a string splice on the
original text, not a round trip through `Uri`, because `Uri` normalises — it will
re-case a host and decode an escape — and a cleaner that silently normalises is
changing links it had no business changing. Scheme, host case, port, path,
fragment, the order of what is left and its exact percent-encoding all survive
byte for byte. If stripping empties the query the `?` goes too, because a dangling
`?` makes a working link look broken.

It only acts on text that is *one whole URL*. A link inside a sentence is left
alone: deciding where a URL ends in prose is a guess, and every guess at it is
wrong for somebody's punctuation.

### How the user finds out

Both halves, doing different jobs:

- **A toast**, bottom-right, six seconds, naming the parameters that were removed
  and carrying **Undo**. This is the *alert*. Silently altering what somebody
  copied is defensible right up to the moment they notice and had not been told,
  and the whole risk sits in the gap between the substitution and them finding
  out — so the notice has to reach them when it happens. It names the parameters
  so the claim is checkable rather than a vague "cleaned", and it never takes the
  foreground, not even when Undo is clicked (`WS_EX_NOACTIVATE`), because a notice
  that stole the caret would be a bigger interruption than the thing it reports.
  Can be turned off; cleaning then still happens and is still marked and still
  undoable.
- **A badge on the history entry**, plus "tracking removed" in its detail line and
  the parameter names in its tooltip. This is the *record*, and it lasts as long
  as the entry does.

The original is kept in the history entry (`originalText`), so the undo survives a
restart. **Ctrl+Enter** in the history pastes the original instead of the cleaned
version, and the footer shows that shortcut only while a cleaned entry is
selected. Searching matches the original too, so a link is still findable by the
part that was taken away.

## Paste in order

Copy several things, then paste them one after another. **Off by default**
(`pasteInOrder`); off, it has no shortcuts and no commands.

1. **Ctrl+Alt+Shift+C** begins to collect. Copy as you always do.
2. Each **Ctrl+Alt+Shift+V** pastes the next one. The first of them ends the
   collecting, so something copied between two pastes does not get into the order.
3. After the last one it ends by itself.

A small control in the corner says how many are left and has buttons for the next one,
for all that are left with a line for each, for going back one, and for cancelling. It
never takes the keyboard, so its buttons paste where you are. It shows numbers and never
what was copied. Both shortcuts can be changed on the Shortcuts page, where *paste all*
can get one too, and all of it is in the command palette and in automations.

Pressing the first shortcut again stops collecting and keeps the list; once more adds to it.

- **What is collected is what the history would keep, and passes the same tests first.**
  Copies marked as private, from a password box or from an ignored app are left out, and
  so are files. The control says that the last copy was left out, because an order with a
  hole in it that nobody mentioned would be found out in somebody's document.
- **The list is only in memory**, 50 things or 32 MB at most. It is dropped when the last
  one is pasted, on *Cancel*, on *Forget everything*, when the module or this option is
  switched off, and at a lock or at sleep if those empty the clipboard. The timer that
  empties the clipboard does not drop it: collecting ten things takes longer than that.
  The history keeps its own entries as always.
- **Going back one changes what is pasted next.** It does not take anything out of the
  document; that is what Undo there is for.
- **Pictures** come back as the history has them, at most 1600 px on the long edge.

Two things had to be got right:

- **Time.** A program reads the clipboard some time after it is told to paste, and does not
  say when it has. One that found the next thing there already would put that in twice.
  There are at least 300 ms between two pastes, and presses that come faster wait their
  turn. A program that takes longer than that to read is one this can get wrong.
- **Held keys.** Somebody holds Ctrl, Alt and Shift and taps V five times. Ctrl+V needs Alt
  and Shift up, so all five are pasted when the keys are let go, in order. It used to let go
  of them itself and press them again afterwards. Windows hears of a key coming up a little
  late, so whoever let go in that moment was left with three keys down that nobody held.

It cannot paste into a program that runs as administrator. Windows drops the keys without
saying so, and the count goes down all the same: go back one.

Switched on and not in use it is two more shortcuts and nothing else: no thread, no timer,
and no memory that could be measured. While the control is on the screen the process has
about 19 MB more, and it goes when the control does (`order-idle` in the Text Tools harness).

### When another part of Islet uses the clipboard

Text Tools sometimes copies to read a selection, and puts back what was there. It says so
through `AppContext`, under a name both know (`PassingThrough.cs`), since modules do not
depend on each other. What passes through is no copy: not in the history, not in an order,
and auto-clear goes on counting for what was there before.

## Emptying the clipboard automatically

Three independent triggers, each off on its own — there is no master switch to
leave half-on by accident: `autoClearAfterSeconds` (0 means no timer),
`autoClearOnLock`, `autoClearOnSleep`. Nothing is hooked at all until one is on.

This is the only part of Islet that destroys something the user still has, so it
is built around one rule: **when in doubt, do not clear.** A clear that does not
happen costs an account number sitting on the clipboard a little longer; a clear
at the wrong moment costs the user whatever they were about to paste, with no undo
anywhere. The two are not symmetrical and neither is the code.

- **Only what Islet watched arrive.** Every clipboard change the watcher sees arms
  auto-clear with `GetClipboardSequenceNumber()` at that instant. Nothing is
  cleared unless that number still matches, which means the clipboard holds byte
  for byte what Islet saw. Copied before Islet started, or arrived from a remote
  session, or anything else put there behind our back: the number has moved and
  nothing happens. Note what this buys — it is a *counter*, so the guard holds
  none of the content it is guarding. Keeping a copy or a hash to compare against
  would mean holding on to the very thing the feature exists to get rid of.
- **Not mid-paste.** `GetOpenClipboardWindow()` naming a holder, an `OpenClipboard`
  probe being refused, Ctrl physically down, or Islet's own history window being
  open all defer the timer by two seconds rather than cancelling it. After twelve
  deferrals it gives up on that copy instead of forcing it through at the first
  quiet instant. Lock and sleep do not defer: nobody is mid-paste behind a locked
  screen.
- **A copy that was deliberately not recorded still arms it.** A copy from an
  ignored app or a password box is still a copy Islet watched arrive, and it is
  the one auto-clear has most reason to remove.
- **Pasting out of the history does not re-arm it.** That content is on the
  clipboard because the user asked for it, so the next clear finds a sequence
  number it does not recognise and leaves it alone.

Only the clipboard is emptied. The history is not touched; that is what *Forget
everything* is for.

### Why `SystemEvents.SessionSwitch` and not `WTSRegisterSessionNotification`

The first *is* the second. .NET's `SystemEvents` keeps a hidden window and
registers it for WTS session notifications; `SessionSwitch` with
`SessionSwitchReason.SessionLock` is the `WTS_SESSION_LOCK` notification,
delivered. Calling `WTSRegisterSessionNotification` directly would buy an
identical event in exchange for another HWND, another P/Invoke pair, and
unregister bookkeeping to get wrong on shutdown. It would also leave the sleep
half needing a second, unrelated mechanism (`WM_POWERBROADCAST`), where
`SystemEvents.PowerModeChanged` sits right beside the one we already have. One
source, two events, no extra window.

The price, paid explicitly: `SystemEvents` raises on its own thread, so both
handlers marshal to the UI dispatcher before touching the clipboard (WPF's
clipboard is STA-only), and both must be detached in `Dispose` — `SystemEvents` is
static and would otherwise keep a stopped module alive for the life of the
process and go on clearing the clipboard after the module was switched off. The
suspend handler blocks on the dispatcher with a 1.5-second budget rather than
posting, because Windows gives about two seconds' notice and a posted message
might never run.

## Privacy

This is the part that had to be right.

- **The log never sees clipboard contents.** Only module state, counts and
  exception type names. Grep the module for `Log.Write` — no call takes text, a
  window title or an entry's content. Audited line by line; see *[What the log is
  allowed to say](#what-the-log-is-allowed-to-say)* below.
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
- *Forget everything* empties the list and deletes every stored image. Orphaned
  images are deleted on every save, so an image the user removed does not linger.

### What the log is allowed to say

`log.txt` is the file users paste into bug reports, so it is the one place a
clipboard manager can leak everything at once. Every `Log.Write` in the module was
read, not grepped-and-assumed. `Islet.Core.Log.Write` is the only sink — the module
has no `Console`, `Debug` or `Trace` writer, and the only files it writes are
`clipboard.dat`, `clipboard-settings.json` and the encrypted images.

On the two new paths, every log line is a literal string plus, at most, an
exception *type* name or an integer:

- **Link cleaning** logs `cleaned a copied link, N tracking parameter(s) removed`.
  The count and nothing else — not the URL, not the host, and deliberately not the
  parameter names, because a host-scoped name such as `igshid` or `_trksid` would
  say which site the user was on. The toast shows the names on screen, where they
  are useful and not written down.
- **Auto-clear** logs only `cleared automatically (reason)` and the four skip and
  failure lines, where `reason` is one of three fixed strings — `timer`, `lock`,
  `sleep` — chosen at the call site, never derived from anything. Note what the
  sequence-number guard buys here as well: the comparison that decides whether to
  clear is between two integers, so the code never holds the content in a variable
  it could log by accident.
- **Both paths' exception handlers** use `ex.GetType().Name`, not `ex.Message`.
  `WpfClipboard.SetText` throws `ExternalException` with the clipboard string
  nowhere near the message, but the type name is all that is wanted anyway and it
  cannot be wrong.

Seven pre-existing lines elsewhere in the module do interpolate `ex.Message`
(`grep -n 'ex\.Message' *.cs`). All seven were read, because two of them are on the
paths that handle the files which *do* hold clipboard content:

- `ClipboardStore.Load`/`Save` and `ClipboardOptions.Load`/`Save` — serialising
  the history. `System.Text.Json` excludes the offending value from
  `JsonException.Message` by design, giving the JSON path and byte position
  instead, so the worst case is a string like `$.entries[7].text`. The
  `IOException` cases give a file path under `%APPDATA%\Islet`.
- The three image lines — thumbnail decode, deleting a stored image, tidying the
  image folder — carry a codec error or a file path. No pixels, and nothing
  derived from an entry's text.

None of them reaches the content, which is why they have been left as they are
rather than churned. They are written down here so the next person knows they were
looked at and does not have to re-derive it, and so the rule stays legible: **on
any path that has touched clipboard content, log the exception's type, not its
message.** The two new features follow it without exception.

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

### The privacy features, verified live

Run with `harness\`, against the real Windows clipboard, 39 checks green:

- A real tracking link copied to the real clipboard comes back as
  `https://example.com/article?id=42` — the clipboard itself, not just the
  computed string.
- The history entry holds the cleaned link *and* the original, and is marked.
- A Spotify `si` link survives untouched; a youtu.be link loses `si` and keeps
  `t`.
- Undo puts the original back on the clipboard and it is not re-cleaned.
- The timer empties a clipboard Islet watched arrive, and **refuses** to empty one
  it did not (text placed before the watcher started survived the timer twice
  over).
- The mid-paste signals really fire on this machine: a window holding the
  clipboard is named by `GetOpenClipboardWindow` and the `OpenClipboard` probe is
  refused while it holds it.
- **A default install clears nothing.** Fresh options, every trigger off, a copy
  the watcher armed on — still on the clipboard twelve seconds later. Every other
  timer check runs with the timer deliberately on and short, which is the opposite
  of how this ships, so the case every user is actually in is checked on its own.
- **The startup log tells the truth about the hotkey**, both ways: once as the
  machine happens to be, and once with the harness holding `Ctrl+Shift+V` itself
  so the module genuinely cannot have it. A real refusal, not a stubbed flag.
- The settings page, the history window and the toast all build and show — and
  the page warns about a hotkey the *module's own watcher* was refused, not a stub.

Four real bugs came out of these runs and are fixed:

1. **The undo undid itself.** One `Clipboard.SetText` produces more than one
   `WM_CLIPBOARDUPDATE` — OLE sets and then flushes — all carrying the same
   sequence number. The self-write guard cleared itself on the first, so the
   second was treated as a fresh user copy and re-cleaned the link that had just
   been restored. The guard now holds until the sequence number actually moves,
   which is also simpler: the counter never goes backwards, so a stale value can
   only be overtaken, never matched by a real copy.
2. **The mid-paste guard was narrower than it looked.** It rested on
   `GetOpenClipboardWindow`, which names a *window* — and the harness showed it
   answers zero for a holder that opened the clipboard with a NULL handle. An
   `OpenClipboard` probe now runs alongside it, asking the question that actually
   matters.
3. **The startup log contradicted itself about the hotkey.** The watcher reported
   that Windows had refused `Ctrl+Shift+V`, and the module then logged `watching,
   hotkey 'Ctrl+Shift+V'` on the very next line, because it was reading the
   *setting* rather than asking whether the claim had succeeded. Two lines, one
   after the other, the second reading like the summary — so anyone asked to work
   out why the shortcut did nothing was told it was working. Reported by a
   teammate reading a real startup log, which is the only place it was visible.
   The module now branches on `HotkeyUnavailable`.
4. **The settings page had the same defect, on the surface the user looks at.**
   It rendered the shortcut identically whether or not Windows had given it to us
   — same box, same text, no warning. A settings page that cannot say a setting is
   not in force is worse than none, because it answers the question wrongly
   instead of not at all. It now says which app-held combination is dead and what
   to do instead, driven by a live `Func<bool>` rather than a value, since the page
   can be opened before the module starts and the answer changes on Save.

### A harness that wrote where the product writes

Not a product bug, but it caused a false report and is worth recording. The
harness used `Islet.Core.Log` like any other module code, which meant its lines
went into the user's real `%APPDATA%\Islet\log.txt`, interleaved with a running
Islet's. A `clipboard: cleared automatically (timer)` line from a test run is
indistinguishable from the feature doing it on your machine — and was read that
way, by a teammate who reasonably concluded auto-clear was firing with every
trigger off.

`Main` now points `Log.Directory` at a fresh folder under `TEMP` before anything
touches it, using the seam `Log` already documents, and prints the path so a run
that failed to isolate itself says so instead of quietly writing to the real
folder. That also makes the *settings* worry impossible rather than merely
unlikely: the harness never called `Save()` on the store or the options, but
"we are careful not to write" is the wrong guarantee when a live instance is
reading those files. It now cannot write them even by mistake.

Two things it still does, unavoidably, and they are the ones to know about: it
uses the **real** Windows clipboard, and a running Islet will record its test
strings into the real history like any other copy.

## What I could not verify

- **Clearing on lock, and clearing on sleep.** See *[The two paths that have never
  run](#the-two-paths-that-have-never-run)* below, which says exactly what was and
  was not executed and how to debug it. **These are the only lines in these two
  features that have never run.**
- **A paste genuinely in flight.** The *signals* the deferral rests on were
  confirmed live; a real third-party paste colliding with a timer tick was not
  staged.
- **Cross-process clipboard holding.** The probe was confirmed refused across
  threads. Another *process* holding the clipboard was not staged, and the
  harness notes that a NULL-handle open does not block other threads in the same
  process; whether it blocks another process is untested.
- **The toast on a second monitor, and under a light theme.** It builds and shows
  on this screen. Its placement uses the same `MonitorFromPoint` path as the
  history window, which is equally untested on a second display.
- **The link lists against the real web.** Every name was checked against
  synthetic URLs. Nobody has clicked a thousand cleaned links to confirm none of
  them broke, and that is the residual risk the three-table design and the
  "explicit names only" rule exist to bound rather than eliminate.
- **Non-Win32 password fields.** A password box in a browser, Electron or a
  modern XAML app is drawn by its own framework and is invisible to
  `GetGUIThreadInfo`, so the `ES_PASSWORD` check cannot see it. Those apps are
  expected to set the clipboard markers instead, and Islet honours those — but I
  could not test a real password manager, only synthetic markers. If you have
  one installed, copying from it is the one manual check worth doing.
- **Another app already holding `Ctrl+Alt+V`.** `RegisterHotKey` failing is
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

## The two paths that have never run

Everything else in these two features was executed against the real Win32
clipboard. These two were not, and anyone debugging a clipboard that did not clear
should start here rather than assume the feature works.

**What has never executed:** the bodies of `OnSessionSwitch` and
`OnPowerModeChanged` in `ClipboardAutoClear.cs`, and the `TryClear("lock")` /
`TryClear("sleep")` calls they make. That is perhaps twenty lines.

**What *has* been executed, and should not be re-debugged:** `TryClear` itself,
including the sequence-number guard, the `_beforeClear` call and
`WpfClipboard.Clear()` — the timer path runs all of it and was proven live,
clearing what Islet watched arrive and refusing what it did not. `Hook`, `Unhook`,
`Refresh` and `Dispose` are covered by the checks. So a lock that does not clear is
a problem in *delivery* — the event not arriving, or not getting to the UI thread —
not in the clearing.

**Why it was not run:** `harness -lock` calls `LockWorkStation()`. That locks this
machine, interrupting the user and the other sessions driving this desktop. Sleep
has no harness phase at all; proving it means genuinely suspending the machine.

### What would prove them

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" run --project "src\Islet.Modules.Clipboard\harness\Islet.Modules.Clipboard.Harness.csproj" -c Debug -- -lock
```

It puts a known string on the clipboard, waits for the watcher to arm, locks the
workstation, and on unlock reports whether the clipboard was emptied. One command,
reports in full, and it will lock your screen. There is no equivalent for sleep;
the honest test is to switch *Empty on sleep* on, copy something, suspend the
machine, wake it and look at the clipboard.

### If it is not firing, check these, in this order

1. **Is anything hooked, and is the right trigger on?** Two separate gates, and
   both have to pass. Nothing is attached to `SystemEvents` until *some* trigger is
   on — `Refresh` is called from `Start` and from every settings Save, so if the
   module started with all three off and settings were never saved, `Hook()` has
   never run; `HookedForChecks` is the field to watch. But each handler *also*
   checks its own option first: with only the timer on, the hooks are attached, the
   lock event arrives, and `OnSessionSwitch` returns immediately on
   `!_options.AutoClearOnLock`. A lock that does nothing while the timer works is
   this, far more often than anything below.
2. **Is the event arriving with the right reason code?** `OnSessionSwitch` acts on
   `SessionSwitchReason.SessionLock` and `RemoteDisconnect` only. It deliberately
   ignores `SessionLogoff`, `ConsoleDisconnect` and the rest. Windows can deliver
   `ConsoleDisconnect` rather than `SessionLock` in some remote and fast-user-switch
   configurations, and that is a filter miss, not a clearing bug. Break on the
   handler and read `e.Reason` before changing anything else. `OnPowerModeChanged`
   is the same shape: `PowerModes.Suspend` only, never `StatusChange`.
3. **Did it reach the UI thread in time?** Both handlers arrive on the
   `SystemEvents` thread and marshal to the dispatcher, because WPF's clipboard is
   STA-only. The suspend path blocks on that with a 1.5-second budget, since
   Windows gives roughly two seconds' notice. Missing the budget logs *"auto-clear
   did not finish before the deadline"* — that line in `log.txt` means delivery
   worked and timing did not.
4. **Did a guard refuse, on purpose?** The log distinguishes them, and the
   distinction is the whole diagnosis: *"skipped, the clipboard changed behind us"*
   means the sequence number moved, so the clipboard no longer holds what Islet
   watched arrive and clearing it was never allowed. *"skipped, could not read the
   clipboard state"* means `GetClipboardSequenceNumber` returned 0, which does
   happen on a locked workstation in some configurations — and is itself a
   plausible reason for lock-clearing to fail on a machine where the timer works
   fine. That is the first thing to suspect, and the reason the untested path is
   worth testing rather than assumed.

### Both handlers are detached in `Stop`

Confirmed, in the code and in the checks. `ClipboardModule.Stop()` calls
`_autoClear.Dispose()`, which calls `Unhook()`, which does
`SystemEvents.SessionSwitch -= OnSessionSwitch` and
`SystemEvents.PowerModeChanged -= OnPowerModeChanged`. `Refresh` calls the same
`Unhook` the moment the last trigger is switched off, so unticking all three boxes
leaves nothing attached without needing a restart.

This matters more than it looks. `SystemEvents` is **static**: a subscription it
keeps outlives the module entirely. A leak here would show up as a module that
reports itself stopped, with its window closed and its watcher disposed, still
quietly emptying the clipboard on every lock until the process exits — and nothing
about that symptom points at this class. The *Session and power hooks are let go
of* section of `run-checks.ps1` asserts the full cycle: not hooked before
`Refresh`, hooked when a trigger goes on, unhooked when the last one goes off,
unhooked after `Dispose`, and `Dispose` twice doing no harm.

## Files

| | |
|---|---|
| `ClipboardModule.cs` | `IModule`; owns the watcher, the store and the window |
| `ClipboardWatcher.cs` | message-only window, format listener, hotkey, every privacy check |
| `ClipboardStore.cs` | the list, `clipboard.dat`, dedupe, trimming, image files |
| `AtRest.cs` | encrypting the history and its images for this Windows account |
| `ClipboardEntry.cs` | one entry; also what the list binds to |
| `ClipboardOptions.cs` | `clipboard-settings.json` and hotkey parsing |
| `ClipboardHistoryWindow.xaml` | the window |
| `ClipboardSettingsView.xaml` | the settings page |
| `ClipboardSearch.cs` | searching it from the command palette |
| `Paster.cs` | puts an entry back and synthesises Ctrl+V |
| `UrlCleaner.cs` | the removal, host-scope, exception and redirect tables |
| `ClipboardAutoClear.cs` | the timer, the lock and sleep hooks, and the guards |
| `CleanedLinkToast.xaml` | the six-second notice, with Undo |
| `NativeMethods.cs` | the Win32 surface |
| `tests\` | the table checks — `run-checks.ps1`, safe to run any time |
| `harness\` | the live harness — real clipboard, isolated data folder; run deliberately |

## Checking it

`.\run-checks.ps1` — 641 checks, about five seconds. Every name on the
removal list, every host-scoped name both on its own host and off it, every
exception, every redirector, URLs with no query, with a fragment, with a `?`
inside the fragment, malformed ones, things that are not URLs, and the case where
stripping empties the query. The three table loops walk the module's *real* lists
through `…ForChecks()` rather than a copy, so a name added to the module is
checked the moment it is added and cannot be quietly forgotten. There is also a
guard asserting that a list of dangerously generic names — `id`, `ref`, `q`, `s`,
`t`, `si`, `code`, `state`, `token` and the rest — is **not** on the global list,
because promoting one of those is the single most likely bad edit this file will
ever receive. The last section is not about URLs at all: it attaches and detaches
`ClipboardAutoClear` from `SystemEvents` and asserts it ends attached to nothing,
because a leaked subscription there is invisible from the outside.

Searching from the palette is checked on invented entries, with the clipboard and the
pasting replaced: the same finds as the history window, nothing found while the module is
off, nothing put back that was forgotten meanwhile. The fullest history there can be, 200
entries of 256 KB, took 8 ms a search and 53 at worst.

Nothing it does touches the clipboard, opens a window or claims a hot key, and
nothing in it is ever armed, so no clear can fire; safe to run while Islet is
live.

`dotnet run --project harness` — the live harness. The real watcher and real
auto-clear, outside the Islet host, against the real Windows clipboard. **It
changes your clipboard** (it saves and restores text, but a clipboard holding an
image or a file list cannot be saved). `-lock` additionally locks the
workstation, which is why that is a switch.

It writes **nothing** into `%APPDATA%\Islet` — the first thing it does is point
`Log.Directory` at a fresh folder under `TEMP`, and it prints that path at the
top of the run. So it cannot land lines in the log a running Islet is writing to,
and cannot leave a settings or history file behind for a live instance to read.
If the first line of output is not a path under `TEMP`, the run is not isolated
and says so.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
