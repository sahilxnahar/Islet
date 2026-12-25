# Eye breaks

A gentle reminder to look away from the screen: 20 seconds after every 20 minutes of use, and a longer
break now and then for whoever wants one. Off by default.

---

## What it does

- **Counts use, not time.** Two minutes without a touch is time away, and after it the counting starts
  again from nothing, because whoever was away has looked away already. So does the computer sleeping.
  A film is an exception: nobody touches anything for two hours, and the screen is looked at.
- **Shows a small notice in the corner**, or that and the screens softly darker (45 % at most, over 1.2 s).
  Each has **Skip** and **In five minutes**, and goes away by itself. Neither takes the keyboard or stops
  a click.
- **Waits** while something is going on, and comes when it is over. One that is already there goes away
  within three seconds when a call comes in, and comes back afterwards. One that somebody asks for comes
  whatever is going on.

The same answers are on the page and in the command palette, and can have shortcuts, for anybody who does
not use a mouse. None has a key to begin with. The page says nothing about health, and a check keeps it so.

## What it waits for, and how it knows

| | How |
|---|---|
| A full-screen program, a game, presentation settings | `SHQueryUserNotificationState`, and the size of the window in front. A sheet over the screen that clicks go through, as some overlays keep up, is not one |
| A film or a call that keeps the screen on | `CallNtPowerInformation`: Windows says *that* something holds it on, not what |
| A call in a window | one program both listens to a microphone and plays something, by asking the sound system; and the list Windows' own microphone symbol used to go by, which is empty on the newest Windows |
| Do Not Disturb | the question `Quiet` in `src/Shared` asks |
| A Pomodoro focus block | through the Do Not Disturb it switches on |

### What cannot be known

- **A focus block that does not switch on Do Not Disturb.** That is a choice on the Pomodoro page, on by
  default. With it off, nothing outside that module can tell that a block is on, and this one does not
  depend on it. A word in Islet.Core that "somebody is focusing now" would do.
- **A film in a window while Keep awake holds the screen on.** Windows gives one answer for both, and
  taking Islet's own hold for a film would mean no break ever.
- **A muted call in a window** that neither holds the screen on nor keeps the microphone open. Most do both.
- A program that crashed while it listened never says that it stopped. After three hours it is not
  believed any more.

The list of who uses the microphone is read, and neither kept nor written to the log.

## What it costs

| | |
|---|---|
| Switched off | nothing: no timer, no window |
| Switched on | one timer, four times a minute, 0.07 ms each time; 16 ms of processor or less in 31 s, which is the smallest amount Windows counts |
| While nobody is there | 1.2 ms more each of those times, to see whether it is a film |
| When a break is due | 5 to 9 ms each 15 s, nearly all of it for Do Not Disturb |
| During a break | the same timer once a second, and that question every third |
| Memory | no more objects after 30 breaks than after the first; private memory between 45 and 49 MB in a program with nothing else in it, 30 of it WPF's first window, which Islet has already |

## How it is made

`BreakEngine.cs` is all of the rules and has no window, timer or Windows in it, so the checks go through
days in a moment. `WindowsWorld.cs` asks Windows. `SoftSheet.cs` is one plain black window that Windows
draws itself and clicks go through; if Islet is closed or killed Windows takes it away (10 ms, by
`harness kill`). It is marked so that the taskbar does not step back for it, and Windows does not take it
for a full-screen program, which would make a break wait for itself.

`eye-breaks.json` holds the choices. How long somebody has used the computer is not saved anywhere.

## Checks

`run-checks.ps1`: a pretend clock, pretend idle time, and screens at 100, 125, 150 and 200 %. The live half
is `harness`, run by hand: `pictures FOLDER`, `show` (dims the real screens for a second), `kill`, `idle`
and `memory`.

Not tried: more than one real screen, and a real call or film.
