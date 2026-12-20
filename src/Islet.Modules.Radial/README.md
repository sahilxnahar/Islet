# Radial menu

A ring of actions at the mouse pointer. Hold the shortcut, flick towards one, let
go.

The claim a radial menu makes is that it is faster than a list, and the reason is
not that it looks nicer. A list makes you read it, find the entry, and then aim at
a *position*. A ring makes you point in a *direction* — and a direction can be
aimed at before you have read anything, which is why people get fast at these in a
day and never get much faster at a menu.

That claim rests entirely on one property: the slot under the pointer is decided
by the angle from the centre and by nothing else. Forty pixels out in the right
direction selects exactly what four hundred would. Everything else here is in
service of that, and it is the only part with a hundred and twenty checks on it.

Off by default (`EnabledByDefault => false`), like the palette and for the same
reason: it takes a global shortcut, and a shortcut claimed on a first run is one
taken from whatever the person already had on it.

## How it behaves

- **It is there before you have finished pressing the shortcut.** No fade, no
  scale, no transition of any kind on the way in. Nothing is computed while it
  opens — see "Why the labels are cached" below.
- **Selection follows the angle.** A flick of forty pixels and a sweep to the edge
  of the screen choose the same slot. You never have to travel to the ring.
- **A dead zone in the middle selects nothing.** Let go with the pointer still in
  it and nothing runs. It is the cancel that costs nothing, because the pointer is
  already there when the ring opens. 44 px by default, adjustable from 16 to 160.
- **Escape or a right-click cancels.** Both are read from the keyboard state
  rather than from events, so they work even in the case where Windows refuses us
  the foreground — a ring that cannot be dismissed would be a trap.
- **Eight slots by default**, 45° each, which is wide enough that a careless flick
  still lands where it was aimed. Three to twelve, your choice; twelve is 30° and
  starts to need care.
- **Enter or a click also commits**, and `1`–`9` pick a slot directly, for anyone
  using a pen or a trackpad or no mouse at all.
- **One level of nesting.** A slot can open a sub-ring. A sub-ring's slots cannot.

### Hold-and-release, and why a tap does not run anything

The interaction the ring is for is hold-flick-release: letting go of the
shortcut's modifiers runs the selected slot. But the shortcut is also just a
shortcut, and tapping it should open a menu rather than open and instantly close
one.

So the release only commits once the pointer has left the dead zone at least once
while the modifiers were still down. Tap and let go without moving, and the ring
stays up to be clicked or typed at. Hold, flick, and let go, and it runs. There is
no timer and no guessed threshold; the thing that tells a flick from a tap is
whether you moved.

A sub-ring deliberately starts disarmed. When you open one, the pointer is out at
the rim pointing at the slot you just chose; re-arming from there would run
whatever the sub-ring happens to have in that direction the moment you let go,
which is not a choice anybody made. Come back through the middle, then flick
again.

Switch it off (`CommitOnRelease`) and the ring stays up and waits for a click.

## Where the actions come from

The command palette. All of them, and only them.

A slot stores a `PaletteCommand.Id` and nothing else that matters. Add a command
to the palette and it is offered here the next time the settings page is opened;
remove one and the slot that pointed at it says "no longer in the palette" rather
than quietly running something else or being silently reset. There is no second
list of actions, which is the only arrangement under which two lists stay the
same.

The two palette entries that only refill its own search box (`ports`, `ports-all`)
are left out: there is nothing for a ring to do with them.

This needs `Commands.Build()`, which is `internal` to `Islet.Modules.Palette`. The
only change outside this module is a new file,
`src\Islet.Modules.Palette\AssemblyInfo.cs`, with one line:

```csharp
[assembly: InternalsVisibleTo("Islet.Modules.Radial")]
```

Nothing in the palette was modified. Making `Commands` public instead would turn
an internal detail of the palette into part of its published surface for the sake
of one caller inside the same solution, which seemed the larger change.

What the coupling costs, stated plainly:

- **At run time, nothing.** `Commands` is a static class with no state, and it
  references neither the palette's window nor its module nor its settings.
  Switching the palette module off stops its shortcut and nothing else, so the
  ring keeps working and keeps running the same commands. The section of checks
  called "The ring and the palette do not drift" runs in a process where
  `PaletteModule` is never constructed, which is the evidence for that rather
  than an argument for it.
- **At build time, everything.** This module cannot compile without the palette
  compiling. That has already happened once in a shared checkout — a half-saved
  edit in `PaletteSettingsView.xaml.cs` took the radial checks down with it. It
  is not a design fault so much as a thing to know before blaming your own code.

The drift the coupling exists to prevent is itself checked. The shipped default
ring is a second list — of ids — and if the palette renames or drops one, that
slot would draw, flick, commit, log `no palette command called 'x' any more` and
do nothing. The check names the missing id and fails the suite.

### Why the labels are cached

Building the palette's command list reads the Recycle Bin's size and the TCP
table. That is fine for a window you are about to type into and it is not fine for
a menu whose entire claim is that it is open before you have thought about it.

So each slot saves the label and glyph it had when you chose it, the ring draws
from those, and the command list is built **once, after a release, on the way to
running something**. The cost is honest and worth stating: a slot's wording can go
stale against a toggle's current state — "Switch to the dark theme" while you are
already in it. The settings page refreshes every label whenever it is opened.

## The drawing

A layered, transparent, topmost window, which means software-rendered — layered
windows always are, and the app sets `RenderMode.SoftwareOnly` globally besides.
So there is no blur, no drop shadow, no opacity animation and no effect of any
kind anywhere in it.

The ring is a dozen frozen `Path`s and their labels, built once per open. Moving
the pointer swaps two brushes and touches nothing else: no geometry is rebuilt,
nothing is measured again, and the layered surface is redrawn once.

**Click-through where empty.** The root panel has a `null` background rather than
a transparent one, which in WPF is the difference between "paint nothing" and
"paint nothing but catch the mouse". Clicks between the ring and the corners of
the window go to whatever is underneath it.

**The pointer is polled, not handled.** `GetCursorPos` on a 16 ms tick while the
ring is up. Selection has to keep following the pointer when it has flicked right
out of a window this small — which, with a fast wrist, is most of the time — and
the same tick is already reading the keyboard to notice the chord being let go.

**It is not nudged to fit on screen.** Near an edge, some wedges fall off the
screen and stay perfectly selectable, because the angle is what is being read and
not the pixels. Moving the ring so that it fits would move the centre away from
the pointer, and then the directions no longer mean what they look like — which is
the one thing the ring cannot afford.

**DPI.** The window is placed in physical pixels with `SetWindowPos`, sized from
the DPI of the monitor the pointer is on (`MonitorFromPoint` +
`GetDpiForMonitor`), and the pointer offset is converted back into
device-independent units before it is hit-tested. So a 44 px dead zone is the same
distance under the hand on a 4K laptop panel as on a 1080p monitor, and the ring
is the right size when it opens on the second screen.

## The geometry, and why it is worth checking

`RadialGeometry.cs` is 180 lines with no WPF in it. Conventions are fixed once so
the drawing and the hit-testing cannot disagree:

- Degrees clockwise from twelve o'clock. Up is 0, three o'clock is 90.
- Screen coordinates, so y grows **downwards**.
- Slot 0 is **centred** on twelve o'clock, not started there.

Each of those is a way to get it wrong that still looks perfectly fine in a
screenshot:

- Get the sign on y wrong and the ring runs anticlockwise. Entirely plausible
  until you try to use it.
- Start slot 0 at twelve instead of centring it and there is a boundary exactly
  where the pointer most often sits.
- Forget the wrap and 359° is the last slot instead of the first — in the one
  direction people flick most.
- Use a slot count that does not divide 360 and a `floor` can fall off the end of
  the array. Seven slots is 51.428571…° each.

None of that shows up in live testing, because a person moving a mouse never puts
the pointer exactly on a boundary. So it is checked instead. Among the 129:

- Every angle maps into range, and every slot is reachable, for 3 to 12 slots.
- `PointAt` (drawing) and `AngleOf` (hit-testing) agree at every degree to 1e-9.
  If those two ever disagreed, the wedge you point at and the wedge that lights up
  would be different ones — the worst bug this module can have and the hardest to
  see, because both halves look right on their own.
- Over a revolution the slot changes exactly as many times as there are slots, and
  every slot but the one at twelve o'clock is a single unbroken arc.
- For 7, 9 and 11 slots: every wedge centre maps back to its own slot, and every
  boundary divides exactly two neighbours.
- The dead zone is a circle, not a square — compared against x and y separately it
  would let the diagonals through early, and the diagonals are four of the eight
  slots.
- 50 px out and 2000 px out choose the same slot at every angle, including from
  right off the edge of the screen. That is the module's whole premise, written
  down as a check.
- The settings round trip, including a corrupt file, an empty one, one from a
  later version, one nested two levels deep, one whose slot is both an action and
  a sub-ring, and one with more or fewer entries than its own slot count.

```powershell
.\run-checks.ps1
```

129 checks. No window is opened, no shortcut is taken, nothing is written to
`%APPDATA%`; the settings round trip works in a throwaway folder under `%TEMP%`
and deletes it again. Safe to run while Islet is live.

## Settings

`%APPDATA%\Islet\radial-settings.json`, its own file rather than the shared one —
a list of slots with a list of slots inside it does not belong in a flat settings
bag. Indented and free of nulls, so it can be read and edited by hand.

`RadialOptions.Normalise()` is the contract the rest of the module leans on, and
it runs on load and before every save: a legal slot count, a legal dead zone,
exactly that many slots in the list, and nothing nested more than one deep. A
hand-edited file and one this module wrote are the same thing by the time anything
reads them. Grandchildren are stripped and the sub-ring kept, rather than the
whole sub-ring dropped — punishing somebody for one bad entry would be the wrong
way round.

The settings page has the slot count, the dead zone, the hold-and-release switch,
a "Show me the ring" button, and one row per slot naming the direction rather than
numbering it: "Up", "Upper right", "Right". That is how anybody thinks about a
ring they are about to flick at. For a count with no honest compass name — seven —
it says the angle rather than inventing "upper-upper-right".

### The shipped ring

Light/dark · Keep awake · Hidden files · Extensions · **Settings ▸** (display,
sound, Bluetooth, power, apps, startup) · Taskbar · Desktop icons · Islet's folder.

Nothing in it sleeps the machine, locks the screen or empties the Recycle Bin, and
there is a check that keeps it that way. A flick is easy to make by accident while
you are still learning where things are, and the first mistake should cost nothing
worse than a settings page opening.

Confirmation is deliberately not honoured for a slot you set yourself: a dialog in
the middle of a flick would undo the only thing this interaction has over a list.
Anyone who puts a destructive command on a slot is choosing that.

## The shortcut

`Ctrl+Shift+Space` by default, through `ShortcutRegistry` under the id
`radial.open` in the "Tools" group — never its own `RegisterHotKey`. It is
rebindable on the shortcuts page like anything else, and the module reads the
binding back whenever it changes, because the ring needs the *modifiers*: letting
go of them is what runs the selected slot.

A shortcut with no modifiers, or one Windows refused, still opens the ring; it
just waits for a click or a key instead of for a release.

## Known limits, stated plainly

- **The ring takes the foreground.** It needs the keyboard, at minimum for
  Escape, and a window that cannot be activated cannot have it. On a cancel the
  previous foreground window is handed back; on a choice it is not, because the
  command may well be opening a window of its own and fighting it would be worse.
- **Labels can go stale**, as above. The trade is instant opening, and the
  settings page refreshes them.
- **The window is not clamped to the screen.** Deliberate; see above.
- **A `MouseLeftButtonUp` on a wedge and a polled left-button release are both
  wired**, so a very fast click can in principle be seen twice. The close is
  guarded by a `_closing` flag, so the second one does nothing.

## To wire it in

Nothing here touches `Islet.slnx`, `App.xaml.cs`, `MainWindow.xaml.cs`,
`Islet.App.csproj` or the island. Three additions, plus the one new file in the
palette described above:

1. `Islet.slnx`, inside the `/src/` folder element:

   ```xml
   <Project Path="src/Islet.Modules.Radial/Islet.Modules.Radial.csproj" />
   ```

2. `src\Islet.App\Islet.App.csproj`, in the `ProjectReference` group:

   ```xml
   <ProjectReference Include="..\Islet.Modules.Radial\Islet.Modules.Radial.csproj" />
   ```

   This module references `Islet.Modules.Palette`, which the app already
   references, so nothing new arrives in the output.

3. `src\Islet.App\App.xaml.cs`, alongside the other registrations:

   ```csharp
   _host.Register(new RadialModule());
   ```

   with `using Islet.Modules.Radial;` at the top. The constructor is the default
   one; it loads its own settings file.

`RadialModule` implements `IModule` and `IConfigurableModule`, so it wants a
settings page rather than a sidebar entry.

**One thing the host should know.** `RadialModule.Start()` adds itself to
`ShortcutRegistry.Shared` and `Stop()` removes itself again, so a module switched
off gives its shortcut back. It also subscribes to `ShortcutRegistry.Changed` and
unsubscribes on stop; a module that is never stopped keeps one handler, which is
fine, but a host that starts and stops modules repeatedly will want `Stop()` to
actually be called.
