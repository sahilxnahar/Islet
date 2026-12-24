# Automations

Rules of the form *when this happens, if this is also true, do these things*. Everything is chosen
from lists. Off by default, because it does things nobody pressed a button for.

> When the battery falls below 20%, if it is on battery, say “The battery is below 20%. Time to plug in.”

---

## What it does

**When**

| | How it is noticed | What to know |
| --- | --- | --- |
| Unplugged, plugged in | Windows says so | Once it has lasted three seconds |
| Battery below, above a level | Windows says so | Once for each crossing, with a margin of 2% |
| An app starts, closes, comes to the front | The messages the taskbar lives on | See below |
| A time of day, on chosen days | One timer | More than five minutes late is not done, and the row says it was missed |
| This PC is unlocked, or wakes up | Windows says so | |
| Nobody has touched this PC for a while, or somebody is back | Looked at when it can first be true | A film or a call that keeps the screen on counts as somebody |
| A monitor is connected or disconnected | Windows says so | Three seconds, because a dock brings them one by one |
| A sound device appears or goes | Windows says so | Two seconds |
| Wi-Fi joins or leaves a network | Windows says the network changed | The name is from Windows' list of networks, which needs no location permission |
| Islet starts | The app says so | Not when this module is switched on |

**If**, all optional: on battery or plugged in, between two times (over midnight too), on certain days,
while an app is running. They are looked at once, when the rule is set off.

**Do**, in order, each with a wait before it if you like: anything a running module offers the command
palette; open an app, a file or a folder; show a notice.

Each rule is a sentence on the page, with a switch, when it last ran, what came of it, and **Try it
now**. Six ready-made ones can be added, switched off. Each rule is also in the command palette, as
"Run" and its name.

## What it never does

- **Answer a question for you.** A command Islet asks about first (`ModuleCommand.Confirm`) is not in the
  list to choose from, and the list says which were left out. That is looked at again at the moment it
  would run, because the same command can need asking about one minute and not the next. A rule that
  meets one does nothing and says so. Asking was the other choice; but a rule runs when nobody may be
  there, and a question left on the screen is answered by whoever presses Enter next.
- **Half of a rule, or something similar.** Every step is looked at before the first one is taken. If a
  module is off, a command gone or a file no longer there, the whole rule does nothing and its row says
  why. Something that goes missing *while* a rule waits stops it there, and the row says at which step.
- **Run anything as administrator.** Neither a program that asks for it, nor a shortcut with it ticked,
  nor an installer. While Islet itself is elevated a rule opens nothing at all, because what it opened
  would be too.
- **Assemble a command line.** A path somebody picked is handed to Windows as it is: no arguments, no
  verb. To start a program in a particular way, make a shortcut and pick that.
- **Open what was not chosen on this PC.** A rule that came in a backup, or was changed in the file by
  something else, waits for "Allow on this PC", and the row shows the whole path. So does one that
  switches on the camera, the microphone or a recording. What was allowed is a keyed hash, and the key
  can only be read by this Windows account on this computer.

## One command that means two things

`power.battery-mode` is "Turn battery mode on" or "Turn battery mode off", whichever would change
something. A rule that says "turn it on" must not turn it off, so it remembers the words as well as the
id. If the command now says the opposite, that step has nothing to do and the rest goes on. If it says
something nobody here knows, the rule does nothing and asks to be edited.

`KnownCommands.cs` has the pairs, so that both can be chosen whichever is on offer. The checks read the
other modules' source, and fail when one of those sentences is no longer in it. A pair that is missing
from the list is still safe, only less handy.

## Which window

Some commands act on the window in front. In a rule about an app starting or coming to the front, that is
the app's own window, and none at all once it has gone, never another one. In any other rule it is the
window in front when the step is taken. From "Try it now" it is the one beneath Islet's.

## Rules that go round in circles

- For **five seconds** after each step, whatever that step may have caused does not set off the same rule,
  directly or through other rules. Only for things a rule can cause: nothing here pulls out a cable.
- More than **10 times in a minute**, **60 in an hour**, or **6 in an hour with nobody at the PC**, and it
  is stopped. The row says so, with "Start it again". It stays stopped after a restart.
- A rule cannot run a rule: these commands are not offered to this module itself.

## What it misses

- **A program without a window.** The Windows events for *programs* want administrator, and asking for a
  list every second would cost more than all of this. So it goes by windows: one that starts hidden is
  not noticed, and one that goes to the tray has closed.
- An older Store app closed on another virtual desktop may be noticed late.
- What happened while Islet was closed, or while the PC was asleep. The cable, the battery and Wi-Fi are
  looked at again when it wakes. Nothing here wakes the PC.
- Headphones on a jack that Windows counts as part of a device that is always there.

## Files

- `automations.json`: the rules. In a backup, without what was allowed on this PC. If it is damaged it is
  kept as `automations.json.unreadable`, and the copy before it is used **with every rule switched off**,
  because the change that was lost may have been switching one off. One rule that makes no sense does not
  take the others with it.
- `automations-runs.json`: when each rule last ran, how it went, and whether it was stopped. Not in a
  backup.

Window titles are never read. The log has no names, paths or networks in it. What a command says when it
is done is shown on the page and written nowhere.

## What it costs

With no rule switched on it listens to nothing and has no timer. A rule listens for what it needs and
nothing else, and all waiting is on one timer, set for whichever comes first. Measured on one laptop:

| | Threads | Private memory | Processor time in ten seconds |
| --- | --- | --- | --- |
| Before | 30 | 63.5 MB | |
| On, no rules | 30 | 63.1 MB | too little to measure |
| Ten rules, everything listened to | 31 | 64.2 MB | too little to measure |

One look at which programs are open takes about 1 ms, and is taken when a window opens, closes or comes
to the front. The one thing that is asked again and again is "is somebody back?": every five seconds, only
while nobody is there, and only for a rule about coming back.

## Checks

`run-checks.ps1` builds and runs the headless ones, against a pretend PC. `harness\` is the live half, run
by hand: `reads`, `messages`, `apps`, `front`, `notice`, `idle`, `again`, `pictures FOLDER`. `front` takes
the keyboard for two seconds, and waits until nobody has touched the PC for twenty.

**Not tried for real:** pulling out the cable, running the battery down, locking, sleeping, connecting a
monitor or a headset, changing networks, a PC where the location permission is refused, and Islet running
as administrator. The checks do all of these with pretend ones, and the live half with Windows' own
messages where it can.
