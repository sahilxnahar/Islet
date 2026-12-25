# Focus guard

Somebody picks the apps that distract them. During a focus block, when one of those comes to the front, a
small notice offers to put it away. Off by default.

---

## What it does

A **block** is a Pomodoro focus block, or one started here for 15 minutes to 2 hours: on the page, in the command
palette, by a shortcut of one's own, or by typing `focus 45` in the palette. Paused, and during a break, nothing
is watched.

The notice has four answers and does not take the keyboard. It goes when the app does.

| | |
|---|---|
| **Back to work** | puts the app on the taskbar, as its own minimise button does |
| **Five minutes** | then it is asked about again, if it is in front |
| **Allow for this block** | the next block asks again |
| **Stop the block** | a block started here ends. In a Pomodoro this stops watching until the next block, and the Pomodoro goes on |

**Strict**, off by default, puts the app away at once and says so for eight seconds. *Five minutes* and *Allow for
this block* bring it back. It waits for 0.6 s without a key, a mouse movement or a held button, because a letter
typed as a window goes away would land in the next one. Without such a pause for three seconds it asks, and
still puts the app away at the first one.

## What it never does

- **Close or end an app.** The only things done to a window are what its minimise button and the taskbar do, so
  what was typed in it stays.
- **Act on Islet or on Windows itself**: folders, Settings, Task Manager, the lock screen, questions about
  passwords and permissions, the screen reader. They cannot be put on the list, and a list written by hand that has
  one is not believed.
- **Act during a call, a presentation or while anything has the whole screen**, or on an app that has a question
  open. The page says which it is.
- **Keep a history.** Not in a file, and not in the log. The titles of windows are never read.
- **Fight.** An app that comes back three times in half a minute is asked about instead. One that will not go,
  because it runs as administrator or has no minimise button, is tried once, and the notice says so.

## What cannot be done

- **Single websites.** That needs an administrator, for the hosts file or a filter, or an extension in the browser.
  The page says so. The whole browser can be chosen.
- **A question that an app draws inside its own window** looks like the rest of it. A real dialog is seen.
- **A call with the microphone closed** by the program, rather than muted. Most keep it open.
- **A Pomodoro behind another timer.** The Dynamic Island shows one timer, and that is how a block is heard of. While
  another timer is on show nothing is watched, rather than guessed. A word in Islet.Core that somebody is focusing
  would mend that.
- A block started here is over when Islet closes.

## How a call is told

A call is a program that listens to a microphone and plays something at the same moment, by what Windows' sound
system says is going on. The app in front is also left alone when it only listens. Dictation listens and plays
nothing, so it does not stop the guard.

Eye breaks uses the same code (`src/Shared/Calls.cs`). Until then it only asked the registry list that Windows' own
microphone symbol went by, and on the newest Windows (build 26300) that list had no times in it at all. It still asks
that too, for the Windows where it works.

## What it costs

| | |
|---|---|
| Switched off, or on with no block | nothing listens and nothing ticks: 0 ms of processor in 10 s |
| During a block | 0 ms in 15 s. 0.02 ms each time another window comes to the front |
| When it is one on the list | 0.7 ms more, for calls and the whole screen, every 3 s while the notice is up and every 15 s while one is left alone |
| Memory | after 40 blocks, notices and pages: the same objects, handles and Windows objects as after the 10th |

## How it is made

`GuardEngine.cs` is all of the rules, with no window, timer or Windows in it. `WindowsGuardWorld.cs` is what Windows
is asked and the only place that does anything to a window; there is one only during a block. `Calls.cs`, in `src/Shared`, is the
question about calls, and `FocusSource.cs` is how a Pomodoro is heard of. Which program is in front comes from Usage
and what has the whole screen from Eye breaks, by the same source files and not copies.

`focus-guard.json` holds the file names and names of the chosen apps, never their folders, and the choices. A damaged
one is kept aside as `focus-guard.json.unreadable`.

## Checks

`run-checks.ps1`: pretend windows, a pretend clock and a pretend Pomodoro. Every rule above, sleep, and 48,000 things
in any order, after each of which nothing off the list may have been touched.

`harness` is run by hand. `live` puts away real windows of a second program of its own, on a desktop that is never on
the screen. `notice` shows the real notice for a second. `pictures FOLDER`, `idle` and `memory` are the rest.
