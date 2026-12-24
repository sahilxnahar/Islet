# Time in apps

Which program is in front and for how long, by day and by week. **Off until somebody switches it on**,
because it is a record of what they do. Off, it asks Windows nothing and writes nothing.

---

## What is written down

For each day: the program's file name, what the program calls itself, and how many seconds it was in
front. Nothing else.

- **Never** a window's title, a web address or a document. The module has no call that could read a
  title. A website is time in the browser.
- Not *when* in the day, and not the folder a program is in, which can have somebody's name in it.
- The desktop, the taskbar, the Start menu, search and the lock screen are nobody's time.

It is in the `usage` folder, one small file for each day and one for the lists of programs, encrypted
by Windows for this account the way the clipboard history is. A backup program, a synced folder,
another account or a disk taken out of the laptop does not get to read it. **A program running as the
same person could**; nothing an ordinary app stores can be kept from that. The names of the files are
dates, so the folder does show on which days it was counting.

The lists of what to leave out and of limits are encrypted too, because one of them says what somebody
wants kept out of the record. So they are not in a backup either: after a restore on another computer
the lists are empty. `usage.json` holds the other choices, names no program, and does go in a backup.

The log gets the type of an error and never a program. A problem report gets nothing but whether the
module is on.

## What counts

- **Time is certain only up to the last touch** of the keyboard, mouse or screen. What comes after it
  waits. The next touch makes it certain; five minutes without one (or 2, 10 or 15) means that nobody
  was there, and it is dropped. So an absence is never written down and then taken back.
- Nothing while the screen is locked, somebody else is signed in at it, or the laptop is asleep. If
  Windows does not say that it slept, the late wake-up gives it away, and up to five minutes before
  the sleep may be lost.
- **A film watched without a touch is not counted**, and neither is a call. That is what "do not count
  time away" costs. A setting counts them for as long as something keeps the screen on, and then also
  counts a film that somebody walked away from. A game controller is not a touch to Windows either.
- Somebody who comes back to the same window and touches it is noticed within a minute, so up to a
  minute is lost each time. If they change window, or unlock, it is at once.
- An app that Windows says nothing about, which some protected ones are, is not counted.
- Two programs with the same file name are one. Web apps installed from a browser are the browser.

## Being rid of it

- **Pause** lasts until somebody carries on, a restart included. If the settings cannot be read, it
  is paused.
- **Leave out** stops counting an app and deletes what is recorded for it on every day. It asks first.
- If the list of what to leave out cannot be read, **nothing is counted** until somebody says to start a
  new list. Counting without it would write down the very programs they left out.
- **Kept for** a week, a month (at first), three months or a year. Older days are deleted when a day
  begins and when the module starts, and **not while it is switched off**. A shorter time does not delete at
  the moment it is chosen. The clock on the wall decides: one set years ahead by mistake deletes the lot.
- **Delete everything** deletes every day, damaged and half-written files included, and says if one
  would not go. There is no `.bak`, unlike with other files in Islet. The two lists stay, and can be
  emptied one by one.

## Limits

A limit is for one app, in minutes a day. When it is reached a small notice says so in the corner,
**once a day**, with no sound, without taking the keyboard, and it goes away after 12 seconds. Nothing
is closed or blocked. During Do Not Disturb it waits, and is said within five minutes of the end if
the app is still in front. The page says how much is left, or how far over, all day.

It is in the same corner as the notice of the Timers module. Whichever comes second goes above the first;
`CornerPlace` in Core keeps them apart.

## What it costs

`harness idle`, on build 26300. Private memory of a bare test process, so the differences are what count:

| | Threads | Private memory |
|---|---|---|
| Before | 12 | 9.2 MB |
| On | 13 | 10.5 MB |
| After 12 saves | 13 | 11.4 MB |
| 10 seconds later | 13 | 9.8 MB |

One to two megabytes, some of it .NET's JSON reader, which Islet has already. 16 ms of processor time in
the last 10 seconds, which is one tick of the clock it is measured with; an earlier run had none.

While somebody works it wakes about once in five minutes, to save and to ask when the last touch was. While they are away with the screen unlocked, once a minute. Locked, asleep, paused or off,
never. It hears about another window from Windows' own event and never asks in between.

Each save is one small file, 308 bytes with one app in it and 3,364 with forty, about once in five minutes,
and none if nothing was counted. Locking, sleep and going away save as well. A crash loses five minutes at most, and what was waiting for a touch.

## What was tried

`run-checks.ps1` runs 151 checks against a pretend computer. One of them does 10,000 things in random
order beside a tally kept second by second: nothing was ever counted that the tally did not have. One
reads every file in the data folder and looks for the names of programs. Nineteen
deliberate mistakes in the module were each caught, three of them only after the checks were made stricter.

`harness\` is run by hand. It says how many programs and events it saw, never which.

- `front`: Windows' real event for a window coming to the front, on a desktop that is never shown.
- `listen`: the messages for locking, switching user, sleep and a changed clock, sent to that process alone,
  and whether a program that keeps the screen on is noticed.
- `windows`: 13 of the 15 windows open at the time were put down to a program. The others were the
  empty frame of a Store app and the desktop.
- `notice`: the real notice, in the right corner, without taking the keyboard, gone by itself.
- `pictures`: the pages and the notice, drawn off the screen in both themes.

**Not tried:** a real day of somebody's work. The laptop was not locked or put to sleep, and no window
was switched on the screen itself: nobody was at it, and the harness does not take the keyboard from
anybody. No open Store app of the older kind, whose window belongs to another program, was there to be
named. Do Not Disturb was only ever pretend here. No screen reader was used; the checks press the
controls the way one does.

## Shared with Timers

`Look.cs`, `Quiet.cs` and `CornerNotice.cs` are in `src/Shared` and are built into both modules. Neither needs
the other. They are not in Core because Core has nothing in it that draws.
