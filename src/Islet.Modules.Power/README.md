# Battery mode and dark theme

Two parts with a switch each. Both are off until somebody switches them on, and so is the
module.

---

## Battery mode

When the laptop is unplugged, it does what was ticked: lowers the built-in screen to a chosen
brightness, switches to a chosen power plan, and stops chosen parts of Islet. When the laptop
is plugged in again, it puts back what it found.

- **It waits three seconds** each way, so a loose cable does nothing.
- **What somebody changes by hand stays.** Each thing is put back only if it is still as battery
  mode left it. One changed by hand does not stop the others being put back.
- **It only lowers.** A screen that is already darker is left alone.
- **By hand lasts until the cable next changes.** The page has a button and the command palette
  has a command. Switched off on a train, it stays off for that journey and comes on by itself
  the next time.

On a computer with no battery the page says so and offers nothing to press.

### Brightness: the battery value, not the screen

Windows keeps two brightness values in every power plan, one for mains and one for battery, and
moves the screen between them as the cable comes and goes. Battery mode changes only the
battery one. The mains value was never touched, so the screen is right as soon as the cable goes
in, even if Islet is no longer running.

Measured on Windows 11 build 26300, without administrator:

| What was done | Mains value | Battery value | Screen, on mains |
|---|---|---|---|
| Found | 100 | 100 | 100 |
| Battery value written, plan selected again | 100 | 80 | 100 |
| Mains value written | 85 | 80 | 100 |
| Plan selected again | 85 | 80 | **85** |
| The brightness slider's own call, at 90 | 90 | 90 | 90 |

The third line is why the plan is selected again after a write. The last is why a brightness set
by hand is noticed: the slider changes both. None of this loads WMI, which is how the slider
reaches the screen.

Switched on by hand while plugged in, it lowers both values, or nothing would be seen to happen.

### Power plans

Most laptops now list one plan, Balanced. Windows still has Power saver and still accepts it, so
the page offers it. **A plan is more than speed:** on the laptop this was written on, Balanced
never sleeps on battery and Power saver sleeps after three minutes. The page says what the
chosen plan does.

### With game mode

Game mode remembers the plan it found and puts it back when it ends, without looking. If each of
the two simply put back what it found, then plugging in during a game would leave the laptop on
the battery plan after the game, with nothing left to undo it.

So battery mode changes the plan *underneath* game mode, in `Islet.Core/GameModePlan.cs`: while a
game has the plan, it changes what game mode remembers. The game keeps High performance, and
whichever ends last leaves the right plan. Game mode's note for a crash is rewritten too.

Each plan has its own brightness, so starting a game on battery shows High performance's until
the game ends. A game that was already on is dimmed.

### Not leaving a laptop dim

- What is about to change is written to `battery-mode-restore.json` first. If it cannot be
  written, nothing is changed.
- `PowerModule.RecoverIfInterrupted()` puts it back at the next start, whether or not the module
  is on. It lets game mode recover first, because that may be holding a plan this one set.
- Whatever Windows refuses to take back stays in the note and is tried again.
- Restarting after a kill while still on battery brightens the screen and dims it again three
  seconds later.

### Stopping modules

A module cannot reach the host, so the app hands over an `IModulePauser`. `ModulePauser` is that
contract over the real `ModuleHost`.

- Stopping is not switching off. Nothing is saved, so a restart starts everything as usual, and
  that is why the note says nothing about modules.
- A module is started again only if this stopped it, the user still has it switched on, and it is
  not running already.
- It starts a moment later and not at once. When Islet closes, the host stops each module in turn,
  and one started from in there would be left running.
- Game mode and this module are never offered.

## Dark theme by time

Switches Windows to light and to dark at two times. It acts once for each time that comes due and
remembers which one it dealt with last, and it never looks at which theme is on. So:

- **a theme switched by hand stays** until the next of the two times, through sleep and restarts;
- **a time that passes during sleep, or while Islet is closed,** is caught up with once;
- **a clock or time zone that changes** is worked out again. A correction of a few seconds, which
  Windows makes all the time, does not flash the theme;
- **when the clocks change,** a time that does not exist that night happens when it would have, and
  one that happens twice counts the first time.

Changing a time switches the theme at once only if the new times say something different about now.

It waits on one Windows timer that is given a date, not a length of time, so sleep does not make
it late.

`QuickActions.SetDarkMode` writes the setting and tells nobody: in two seconds, no program was
told. Most programs change when they are told and never look, so this module then tells them.

### PowerToys Light Switch

It does the same job. While its program (`PowerToys.LightSwitchService`) is running, Islet leaves
the theme alone and the page says that only one of the two should be on. A change skipped that way
is not made up for later. At sign-in Islet may start first, and then a time that passed overnight
is applied before Light Switch arrives.

## What it costs

With both parts waiting: no extra threads and 0 ms of CPU in five seconds, against the same
process with neither (`harness idle`). There is no polling. Windows calls when the power source
changes. A timer runs for the three seconds after that, and one more is set for the next change of
theme.

## What was tried

`run-checks.ps1` runs 187 checks against a pretend laptop, clock and theme. They kill battery mode
after every change it makes and recover, with and without a game, and put cable, game, edits and
switches in random order 3000 times. Twelve deliberate mistakes in the module were each caught.

`harness\` is run by hand, on a real laptop, and puts back what it changes:

- `battery`: the real screen went to 60% and back, with the real Power saver plan.
- `game`: the real `GameMode`, starting in either order and ending in either order.
- `killed`: another process made the changes and was killed, with and without a game, and the next
  start put everything back.
- `events`: Windows accepts the registration and calls. The alarm rang 13 ms after its time. The
  messages for waking and for a changed clock reach both parts, sent to that process alone.
- `theme`: the real theme, there and back, and other programs were told.

**Not tried:** a real cable was never pulled out, so nothing has seen Windows report it or move the
screen to the battery value. The laptop was not put to sleep, and its clock and time zone were not
changed. No screen reader was used; the checks press the switches the way one does. A laptop with
several plans, or with a panel that has no brightness control, was not available.

## Registering it

The lines are below, and were built and checked in a copy of the repository.

`Islet.slnx`:

```xml
<Project Path="src/Islet.Modules.Power/Islet.Modules.Power.csproj" />
```

`src/Islet.App/Islet.App.csproj`:

```xml
<ProjectReference Include="..\Islet.Modules.Power\Islet.Modules.Power.csproj" />
```

`src/Islet.App/App.xaml.cs`:

```csharp
using Islet.Modules.Power;

// Straight after GameMode.RecoverIfInterrupted() and DoNotDisturb's. Even when that module is
// off: a copy of Islet that was killed on battery left the screen dim.
PowerModule.RecoverIfInterrupted();

// Anywhere among the modules. The pauser reads the host when it is asked, not now.
var power = new PowerModule();
_host.Register(power);
power.Connect(new ModulePauser(_host, _settings.IsModuleEnabled));
```

`src/Islet.Core/DataFiles.cs`, or the backup checks fail:

```csharp
// InBackup
Keep("power.json", "Battery mode and dark theme by time") with
{
    // A plan somebody made exists on one computer. The other is a record of what was
    // done here, not a choice.
    StaysHere = ["Plan", "ThemeHandledUtc"],
},

// NotInBackup
Leave("battery-mode-restore.json", "Undoes battery mode on this computer after a crash."),
```
