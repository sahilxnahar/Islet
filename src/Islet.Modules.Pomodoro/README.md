# Pomodoro

A focus timer that lives in the Dynamic Island.

A block of work, then a break, counting down in the pill. The lengths are yours to
set. Start a block from the island itself, from the tray, or from a shortcut.

---

## Why this is its own module

Because the timer is not a thing the island owns.

Applying the island's settings used to close that window and open another one. A
timer that belonged to the window would lose twenty minutes of somebody's focus block
because they went to look at a checkbox. It would also stop when auto-hide slid the
island off the screen, which is exactly when a focus timer is most use, and it would
have nothing to say at all to somebody who had turned the island off.

So the split is: this module owns the clock, and the island is one view of it. The
island can be closed, rebuilt, hidden, moved to another monitor or switched off
entirely, and the block carries on. If the island is not there to show it, nothing
shows it; the block still ends when it was always going to.

`harness survive` is that claim, checked:

```
before the close: Focus 0:57
with no island at all: Focus 0:54
after a new island:  Focus 0:52
the block ran straight through the window being closed and rebuilt.
```

## What it costs when nobody is using it

One object.

There is no dispatcher timer until a block starts — and none while one is merely
held, because a paused timer publishes the same reading every second and waking the
process up to compare two equal values keeps a laptop's cores from parking for
nothing. Nothing is read from disk until the first block or the first visit to the
settings page; `Start()` touches no file. The shortcut it registers is bound to no
key out of the box.

## The cycle

| | |
|---|---|
| A focus block | 25 minutes |
| The break after it | 5 minutes |
| The longer break | 15 minutes |
| Long break after | 4 blocks |
| Breaks start themselves | yes |
| The next focus block starts itself | no |

Breaks start on their own because a break you have to press a button for is a break
that does not happen, which is the one thing the technique exists to prevent. Going
back to work is the other way round: it is a decision, and a timer that makes it for
you is one you end up fighting. With it off, the island shows the next block ready at
its full length with a button on it — a prompt rather than a push.

### The rules that are not obvious

**A second start does nothing.** The shortcut is one key press and people press it
twice. A timer that silently throws away eighteen minutes of a block because somebody
pressed start again is a timer nobody trusts a second time. Starting focus *during a
break* is different: there is nothing to lose, and it means somebody has had enough of
the break.

**A skipped focus block still counts.** Somebody who finished the thing they sat down
to do in eighteen minutes has had a focus block. A tally that only credits people who
sat through the whole twenty-five is a tally that rewards waiting.

**A block the machine slept through lapses.** Close the lid mid-block, open it at
lunchtime, and rolling the cycle on would start a break nobody is having and then, a
tick later, end it — two blocks announced that did not happen, for work that stopped
hours ago. More than two minutes late and the run stops instead, having credited the
focus block that did in fact finish. Two minutes is long enough to cover a tick that
was merely late on a busy machine.

**Changing a length leaves the running block alone.** The clock holds a reference to
the settings rather than a copy of the numbers, so a change lands on the block after
this one. Shortening a block already counting down would end it, possibly in the past.

**Nothing about a block in progress is written to disk.** `pomodoro.json` holds how
long a block should be, not where one got to. A timer that resumes a focus block after
the app was quit and reopened an hour later is a timer counting down something nobody
is doing.

## Quiet while you focus

While a focus block counts down, Windows' Do Not Disturb is on. It goes off for a
break, a pause, a stop, or when Islet closes. The switch is on the settings page and
is on by default. Notifications are not lost: they wait in the notification centre,
Islet's own alerts included, and whatever somebody marked as a priority in Windows
still comes through.

`DoNotDisturb` in Islet.Core does it, and game mode shares it. The two can overlap,
so it goes off only when both have finished. If it was already on, or somebody
changes it by hand during a block, it is left alone. A note is written to
`%APPDATA%\Islet\do-not-disturb-restore.txt` before anything changes, so if Islet is
killed the next start puts it back.

It uses the shell's own quiet hours object, which is undocumented. The registry value
game mode used before, `ToastEnabled`, was measured on Windows 11 build 26300 with a
real notification and did not stop the banner. If a Windows update takes the object
away, the timer runs without it and the settings page says so.

## Where it appears

In the pill: the countdown and a glyph, and nothing else. No label, no buttons, and
nothing at all when the block is held or over — a pill that keeps saying "5:00,
paused" has stopped getting out of the way. A stopwatch in the accent colour means
work; a cup in the battery's green means a break. The two read as the same four
characters and are opposite instructions, so the pill has to say which without a word.
The music note stands down while a countdown is there: the middle of a 196-pixel pill
takes one thing, and a block somebody started on purpose beats a note saying something
is playing.

In the panel: the figure, which part of the cycle, how far through, and three buttons
— start or hold, skip, stop. With nothing running the row is one line and one button,
because starting a block is one of the three ways in. All three buttons are in the
island's tab ring with names a screen reader can say, and the island's summary names
the block: *"Focus, 18 minutes left. 2 done."*

When a block ends, the island says so through the notice pill — the same one a
finished download gets. Not a toast and not a balloon: the island already has a way of
saying something briefly and taking it back, it waits while you are reading it, and it
is in the place this timer is already using. A second mechanism would be a second
thing to configure and a second thing to silence.

Whether the island shows any of this is a switch on the Dynamic Island settings page,
under what it shows. Switching it off hides the timer; it does not stop one that is
running.

## The seam

`IslandTimerSeat` and `IslandTimer`, in `Islet.Modules.DynamicIsland`. A value goes one
way and a command comes back:

```
module  ──  seat.Publish(state)        ──▶  island draws it
island  ──  IslandTimer.Send(command)  ──▶  module acts on it, when it is the one on show
module  ──  IslandTimer.Announce(...)  ──▶  island's notice pill
module  ──  seat.SetAvailable(..)      ──▶  island offers a Start button
```

The Timers module has seats there too. While a timer of somebody's own ends sooner, that is
the one shown, and this block goes on behind it: the arrow in the panel goes round them, and
no button of the one reaches the other. With no other timer the island is as it was.

Deliberately not `IslandSurface`, which is the island's other extension point. A
surface is one slot holding somebody else's visual tree, and whoever is in it draws
whatever they like; a timer is four fields and three buttons that have to look like
the rest of the island, in the pill as well as the panel. Handing this module a
`UIElement` would have meant it owning a piece of the island's typography, its palette
and its collapsed-pill layout — and it would have evicted the Watch module from the
one slot there is.

`SetAvailable` is what keeps the offer honest. With no timer module running, the
island draws no row and reserves no space: it is exactly the island that was there
before any of this.

## Checks

```powershell
.\run-checks.ps1
```

149 of them, nearly all arithmetic. The rest are what the module says in English, in
Hindi and in the pretend language. `PomodoroClock` is told what time it is on every call, so
a day of focus blocks runs through in microseconds and the same instants come out the
same way every run. Nothing opens a window, starts a dispatcher timer, writes to
`%APPDATA%` or goes near the network; the settings round trip works inside a throwaway
folder under `%TEMP%` and deletes it again. Safe to run while Islet is live.

They were checked against four deliberate breaks, each introduced on its own:

| what was broken | what failed |
|---|---|
| the long break counted one block early | 6 checks, including "block 4 leads to the long one" |
| a second start restarts the block | 3, including "the block is not restarted" |
| a held block keeps counting down | 2, including "a held block does not count down" |
| the block ends a second early | 3, including "one second short of the end is not the end" |

## The harness

The checks decide the cycle on paper. The harness puts it on a screen.

```powershell
dotnet run --project harness\Islet.Modules.Pomodoro.Harness.csproj -c Release -- live 150
dotnet run --project harness\Islet.Modules.Pomodoro.Harness.csproj -c Release -- live 150 open
dotnet run --project harness\Islet.Modules.Pomodoro.Harness.csproj -c Release -- shot <folder>
dotnet run --project harness\Islet.Modules.Pomodoro.Harness.csproj -c Release -- survive
dotnet run --project harness\Islet.Modules.Pomodoro.Harness.csproj -c Release -- quiet
dotnet run --project harness\Islet.Modules.Pomodoro.Harness.csproj -c Release -- languages <folder>
```

`live` puts a real island on the real screen with a one-minute block counting down in
it, and prints what the island is being given every second; add `open` and the panel
opens itself twelve seconds in. `shot` renders the pill and the panel at every state —
running, held, on a break, saying a block has ended, and idle. `survive` is the one
above.

Nothing here writes to `%APPDATA%\Islet\pomodoro.json`: the lengths are supplied to
the module rather than read, so a one-minute block can be run on a machine whose owner
has theirs set to fifty. One minute is the shortest the settings file can say, which is
why that is the length it uses.

---

## Registering it

Four lines, in files other sessions were editing at the same time as this module was
written. They are left here rather than applied.

**`Islet.slnx`**, in the `/src/` folder, in alphabetical place after Palette:

```xml
    <Project Path="src/Islet.Modules.Pomodoro/Islet.Modules.Pomodoro.csproj" />
```

**`src/Islet.App/Islet.App.csproj`**, with the other module references:

```xml
    <ProjectReference Include="..\Islet.Modules.Pomodoro\Islet.Modules.Pomodoro.csproj" />
```

**`src/Islet.App/App.xaml.cs`**, with the other module usings:

```csharp
using Islet.Modules.Pomodoro;
```

and in the registration block — after `WatchModule` reads well, since both draw into
the island:

```csharp
        // A focus block, counting down in the island. On by default, and it costs one
        // object until somebody starts one: no timer, no file read, and a shortcut
        // bound to nothing.
        _host.Register(new PomodoroModule());
```

### The tray entry, if one is wanted

`src/Islet.App/TrayIcon.cs`, in `Rebuild`, beside the Quick and Shelf entries:

```csharp
        if (_host.Modules.OfType<PomodoroModule>().FirstOrDefault() is { } pomodoro &&
            _host.IsRunning(pomodoro.Id))
        {
            var focus = new ToolStripMenuItem(pomodoro.MenuText)
            {
                ToolTipText = "A block of work, then a break, counting down in the island.",
            };
            focus.Click += (_, _) => pomodoro.Toggle();
            menu.Items.Add(focus);
        }
```

`MenuText` says "Start a focus block", "Pause the focus block" or "Carry on with the
focus block", whichever the timer is in a position for, and the menu is rebuilt each
time it opens — so the entry reads right without anything having to keep it in step.
