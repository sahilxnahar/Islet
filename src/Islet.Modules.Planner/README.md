# Planner

A to-do list, sticky notes and a month, kept in files on this computer. Off by default. No account and no
network.

---

## The to-do list

**Typing is the way in.** "call the bank tomorrow 4pm", "pay the rent every month on the 31st", "bins every
Monday". Under the box it always says what it understood, before anything is added, and it never guesses:

| Typed | What happens |
|---|---|
| `call the bank next friday` | it asks which Friday, because people mean both |
| `call at 11:00` | where the clock counts to 24 that is certain; elsewhere it asks |
| `call the bank monday 3 july` when the 3rd is a Friday | it says that it is a Friday, and offers the 3rd |
| `call at 25:00`, `pay rent 30 february` | there is no such time, no such day |
| `bins every 2 weeks` | it says which repeats there are |
| `tomorrow` | that says when, and not what |

Every question ends in **As written, with no day**, so nothing is ever stuck behind one. The words are read in
English only. `todo buy milk` in the command palette does the same, and Enter there on something unclear opens
the page with the question on it.

**Today** holds what is due today, what is late, and what has no day, in an order that is the user's: drag the
handle, or press the arrows on it, or Alt and an arrow anywhere in the row. **Later** is in the order of its
days, and cannot be put in another one. **Done** keeps the last 300.

**Repeats** are every day, on days of the week, every month and every year. Ticking one off keeps what was done
and moves it to the next time. The 31st of a short month is its last day, and the month after it is the 31st
again. One that came round five times unticked is one row and one notice that says so, not five.

**Something due says so once.** It is written down as said before it is shown, so a crash cannot say it twice.
A computer that was off or asleep says it on return, with the word *late* and when it was. What has a day and
no time is said at 9:00, which can be changed or switched off. The notice does not take the keyboard. It makes
no sound unless asked, and none in Do Not Disturb.

A time is a time on the clock on the wall. When the clocks change, 9:00 is still 9:00; a time that the clocks
jumped over comes at the first moment after it, and one that comes twice comes the first time. In another time
zone, 9:00 is 9:00 there.

## Sticky notes

For something to keep in sight. The scratchpad in Shelf is for something to jot down now and use in a minute;
the page says so in one line.

- Six colours, any size, on top if asked. Alt and the arrows move one, Alt and Shift and the arrows resize it.
- Saved a second after the last key, and every ten seconds while typing goes on.
- Back where they were after a restart, **behind** the other windows. If the monitor has gone, a note waits on
  the main one, whole, and goes back when the monitor does. Only a person moving a note changes where it is kept.
- The × puts a note away and does not delete it. Delete does, and can be undone.
- **Win+D hides them**, as it does every window. Staying would mean living inside the desktop's own window, which
  Windows does not offer and which breaks when Explorer restarts.

## The calendar

A month with the to-dos and the events of up to twelve `.ics` files, which are only read. The files are read
when a month is looked at and not otherwise, off the thread that draws, and only the month on the screen is
kept. A file that is only in the cloud is not fetched, because that would be using the network: the page says
how to keep it on this device.

It uses the reader the Dynamic Island has, in `src/Shared/Calendar`. An event that lasts all day is on each of
its days, before anything with a time. The Island does not ask for those, because it counts down to a time.

## Nothing is lost

- Delete, tick, change and clear can be undone, up to twenty steps, until Islet closes.
- Each file is written whole beside the old one and then changed places with it, and the one before is kept.
- A file that is damaged is set aside as `todos.json.unreadable`, never written over, and the copy from before is
  used. The page says which it did.
- A file that something else has open is not a damaged file. It is tried again for a minute, and until it has
  been read nothing can be added, so nothing can be written over it.

`todos.json` and `notes.json` hold what was written, and `planner.json` the choices. Nothing somebody wrote is
ever in the log.

## What it costs

| | |
|---|---|
| Switched off | nothing: no timer, no window |
| Switched on | one alarm in Windows for the next thing due and nothing that ticks; 0 ms of processor in 12 s, with a hundred to-dos too |
| When something is due | 19 µs to find it among a hundred |
| While the page is open | a look once a minute whether it is another day |
| A sticky note | an ordinary window: about 0.1 MB of objects and 4 of Windows' drawing objects each |
| Memory | five notes and all the pages opened and closed 120 times: private memory was 52 MB after the first, 91 after 30, 76 after 60, 71 after 90 and 72 after 120, so it levels off. Objects, handles and Windows objects stayed the same. Plain windows with nothing of the planner's in them went between 55 and 64 MB over the same rounds |

## How it is made

`Sentences.cs` reads what was typed and `TodoEngine.cs` is the rules of the list. Neither has a window, a timer or
the time of day in it, so the checks go through years in a moment. `Moments.cs` is all there is about time zones.
`NotesKeeper.cs` is the rules of the notes, with the window behind an interface; `NotePlaces.cs` decides where one
goes. `KeptFile.cs` is how a file is read and written. The alarm and the clock are the ones Timers has.

## Checks

`run-checks.ps1`: pretend clocks, time zones, changes of the clocks, sleep, monitors that go, damaged and locked
files, 60,000 muddled sentences, and 16,000 that are written out and must read back the same.

`harness` is run by hand: `pictures FOLDER`, `notes` and `notice` (real windows for a few seconds, the notes
behind everything else), `kill`, `idle` and `memory`.
