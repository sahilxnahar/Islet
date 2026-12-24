# Folder rules

Rules that keep folders tidy: files like *this*, in *that* folder, are moved, renamed or sent to the Recycle
Bin. Off by default, because it moves things nobody is holding.

A rule can go by the type of a file, its ending, words in its name, its size, how long ago it came or was
changed, and the site it was downloaded from, if the browser had Windows write that down. It can move files
(into a folder for each month or type, if you like), rename them after a pattern such as `{date} {name}`, or
send them to the Recycle Bin after a number of days.

---

## Nothing happens unseen

- **The list first.** A rule can only be switched on from a list of exactly what it would do now, file by
  file. When you say yes, *that list* is done. A file that came while you were reading waits for the next
  look, and one that has changed since stays where it is.
- **Or leave what is there.** "Switch it on for new files only" leaves the files in the list alone for good.
- **A limit.** A rule may touch 50 files in an hour without asking. If it finds more it does none of them, and asks.
- **Undo for each run**, also after a restart, for 90 days. Where a file can no longer be put back, the page
  says which one and why. A file put back is never picked up by the same rule again.

## What it leaves alone

| | How it knows |
| --- | --- |
| Downloads that are not finished | Endings browsers use, an empty file beside one of those, and anything that came or changed in the last 45 seconds |
| Files in use | It opens each one for itself alone, and moves it by that same handle. If a program has it open in any way, that fails |
| Hidden, system and online-only files, shortcuts, links | Their attributes. An online-only file is never opened, so nothing is downloaded |
| Saved web pages with their folder | One without the other is broken |
| Folders with a program in them, or a Git repository | `.git`, `node_modules`, an uninstaller, a program beside its libraries |
| Links to other folders | They are not followed, neither on the way in nor where files are moved to |

It refuses, as the folder to tidy *and* as the folder to move to: Windows, Program Files, ProgramData,
AppData, where Windows says a program is installed, a whole drive, the whole user folder, a folder in a Git
repository, a folder on another computer, and a drive that can be taken out.

## Why files cannot be moved to another drive

Within a drive, moving gives the same file another name. Between two it is copying and then deleting, and
half of that can go wrong. This module has no way to delete a file, nor to replace one: the Windows functions
that could are not declared, and the checks fail if somebody adds one. The Recycle Bin is as far as it goes.
Before each file Windows says whether it is about to recycle or to delete it, and the second is refused. If
the bin is off, or so full that Windows would throw out something else, the rule does nothing.

## Two rules never pass a file back and forth

A rule that would close a circle, over any number of rules, cannot be switched on. If one is made anyway, by
hand in the file or by a link, the later rule does not run and says why. Besides that, a rule touches a file
once: it remembers which by Windows' own number for the file, which stays when the name changes.

## If the power goes

What is going to be done is written down *before* it is done. At the next start each file is looked for by
its number, and so the history says what really happened. If it cannot be written, nothing is done.

If the history is lost or damaged, all rules are switched off, because nobody knows any more what they had
dealt with.

## Rules from somewhere else

Next to the rules, the file has a mark for each one that was switched on here, made with a key that only this
Windows account can read. A backup leaves the marks out. A rule without its mark, or changed since, waits until
somebody has looked at its list on this PC.

## When it looks

There is no polling. Windows tells the module when something changes in a folder that has a rule switched on, and it
looks 50 seconds later, once, however much is going on. So a file is usually tidied one or two minutes after it is
complete. A file in use is tried again after 1, 5, 15 and 60 minutes, and after that when something changes.
Rules about age have one timer, every three hours. With no rule on there is no watcher and no timer.

## Measured

Windows 11 build 26300, on a laptop short of memory.

| | |
| --- | --- |
| Two rules on, waiting | One more thread, less memory than could be told from the noise, 47 ms of processor in 30 seconds with the measuring itself |
| Looking through 5,000 files | 6 to 7 seconds, on another thread |
| Moving 5,000 files, and putting them back | 13 seconds, and 9 seconds. The history is written before and after |
| A 1 MB file "downloaded" bit by bit | Moved 104 seconds after it was complete |

## Files

| | |
| --- | --- |
| `Rule.cs`, `Naming.cs` | A rule, and names from a pattern |
| `Places.cs` | Where it may work at all |
| `Finder.cs`, `Planner.cs` | Which files fit, and what would be done. Changes nothing |
| `Disk.cs`, `Runner.cs`, `Recycler.cs` | Doing it and undoing it |
| `History.cs`, `RuleStore.cs` | `folder-rules-history.json` and `folder-rules.json` |
| `Keeper.cs`, `Pace.cs` | When to look |
| `FolderRulesView.cs`, `RuleEditor.cs`, `PlanView.cs`, `FolderNotice.cs` | What people see |

For the palette and automations: **Tidy folders now**, and **Put back the files that were tidied last**.

## Checks

```powershell
.\run-checks.ps1
```

Every file is made in a temporary folder, and the clock and the Recycle Bin are pretend ones. The live half is
`harness\`: `watch` (real time), `bin` (one file into the real Recycle Bin and out again), `large`, `idle`, `pictures FOLDER`.

Not checked: a real OneDrive file (its attributes are pretended), and a removable or network drive (refused,
by what Windows says about the drive).
