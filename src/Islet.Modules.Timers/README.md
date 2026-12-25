# Timers and reminders

Countdown timers, a stopwatch with laps, and reminders. On by default, because it does nothing
until something is set: it reads no file, sets no timer and listens for nothing.

---

## What it does

- **Timers.** Several at once, each with a name if you like. Buttons for 5, 10 and 25 minutes, or
  type a length: `1h 20m`, `90s`, `2:30`, `1.5 hours`, or a number of minutes. The page says how it
  read the length. Pause, carry on, start again.
- **Stopwatch.** With laps, up to 999.
- **Reminders.** At a time, today or on a date, once or on chosen days of the week. Type `9:30`,
  `5pm` or `noon`, and `tomorrow`, `Friday` or `31 December`. The line under the form says exactly
  when it will come, before it is added. Anything unclear is refused rather than guessed at.

In the command palette, a length can be typed: "timer 90s", "set a timer for 1h 20m", "20 minute
timer". Only when all of it is understood; anything else is an ordinary search.

## When something is due

A notice comes up in the bottom corner and **stays until it is answered**: Stop (Done, for a
reminder), or Snooze. It never takes the keyboard. Because of that it cannot be reached with Tab, so
the same answers are at the top of the page, in the command palette, and on two shortcuts.

The sound is one of Windows' own: once, for a minute, or none.

### Do Not Disturb

**The notice is shown during Do Not Disturb, without the sound.** Somebody set it on purpose, often
for the very time they wanted quiet from everything else, and a reminder that vanishes is worse than
one that interrupts. This covers Windows' own Do Not Disturb, however it was switched on, and the one
that game mode and a Pomodoro focus block switch on. A setting plays the sound as well. The settings
page says all of this.

The notice is on top of everything, a full-screen program included. A game in exclusive full screen
hides it until the game is left, and it is still there then.

## Sleep, restarts and clocks

- **Late is said, not hidden.** What came due while the laptop slept, or Islet was closed or
  switched off, is shown at the next chance with when it was due and how late that is. Several
  missed days are one notice that says how many.
- **What is due survives a crash.** It is on disk until it is answered.
- **A timer is a length of time.** It counts on a clock that nobody can set and that goes on during
  sleep, so putting the computer's clock right does not make it longer or shorter. After a restart
  of Islet only the date is left to go by, so a clock changed *while Islet is closed* does move it.
- **A reminder is a time on the clock.** Nine o'clock is nine o'clock wherever the laptop is. One
  that repeats comes once for each date, so flying west does not bring Monday's a second time.
- **When the clocks change,** a time that does not exist that night comes when it would have, and
  one that happens twice comes the first time.
- **It does not wake the laptop.**

There is one Windows timer, set for whichever comes next, and given a date rather than a length of
time. It is never a poll. The figures on the page move by a timer that exists only while the page is
on the screen and something is counting.

## Files

- `timers.json`: the choices. It goes in a backup.
- `reminders.json`: the timers, the stopwatch and the reminders. It does not, because it is something
  somebody wrote. It is plain text, like the scratchpad. With nothing set, the file is deleted. If it
  is damaged, the copy before it is used; if that is damaged too, it is set aside and the page says so.

What a reminder says is never written to the log, nor put in a command's title.

## The Dynamic Island

A timer that is running counts down in the pill, beside a bell. The panel has its name, how far it is,
and Pause or Carry on, and Stop, which takes it off the page as well. With several, or with a focus
block, the one that ends first is shown and an arrow goes round the others. `OnIsland.cs` does it; what
the island does with more than one is in its README.

- **What a timer is called is on the panel**, for anybody who can see the screen. It is never in the pill.
- While a timer is there, the offer to start a focus block is behind the arrow. A timer that is held
  stays until it is carried on with or stopped.
- Reminders are not there, nor the stopwatch, nor a timer that is over: that one has its notice.
- Nothing here counts for it. The island asks, once a second, on a tick it has for its own clock, so
  its figure can be up to a second behind the page's.
- The switch is "Timers" on the Dynamic Island page. It hides them, and stops none.

## What it costs

`harness idle`, on build 26300. Private memory of a bare test process, so the differences are what
count:

| | Threads | Private memory |
|---|---|---|
| Before | 12 | 9.4 MB |
| On, nothing set | 11 | 10.5 MB |
| A five-hour timer and 20 reminders | 11 | 13.9 MB |
| 10 seconds later | 11 | 13.3 MB |

About 1 MB with nothing set, mostly the shortcut service, which Islet has already. About 3 MB with
something set, mostly .NET's JSON reader, which Islet has already too. No threads. No processor
time in the last 10 seconds.

## What was tried

`run-checks.ps1` runs 225 checks against a pretend clock that is put to sleep, set wrong, restarted
and flown between London, Delhi and New York. One of them does 10,000 things in random order and
compares every step with a restart at that moment. Another has the real Pomodoro module beside it, and
presses every button of the one to see that the other goes on. Ten
deliberate mistakes in the module and twelve in what it does on the island were each caught, one of them
only after a check was made stricter.

`harness\` is run by hand and makes no sound:

- `alarm`: Windows' real timer rang within 16 ms of its time. The messages for waking
  and for a changed clock arrive, sent to that process alone.
- `notice`: the real notice, in the right corner, without taking the keyboard.
- `corner`: a reminder and a limit notice from the Usage module, open together. They never touched,
  whichever came first, and with the reminder growing under it.
- `island FOLDER`: a real island, see-through, with a timer, a focus block and both, its buttons pressed
  the way a screen reader does it, and drawn in both themes.
- `island-cost`: in 10 seconds, 109 ms of processor time with a timer on the island and 63 ms with 21,
  against 94 ms with a focus block and 94 to 203 ms with neither: no difference that could be measured.
- `pictures`: the pages and the notice, drawn off the screen in both themes.

**Not tried:** the laptop was not put to sleep, and its clock and time zone were not changed. **The
sound was never heard**; only the file and the Windows call are known to be there. The notice was not
seen over a full-screen program or on a second monitor, and Do Not Disturb was only ever off when the
real one was read. No screen reader was used; the checks press the controls the way one does. The
timer on the island was never pressed with a mouse, and was not seen in the installed Islet.
