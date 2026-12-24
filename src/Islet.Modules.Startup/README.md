# At sign-in

What starts when you sign in, what each one costs, and a switch for the ones you
do not need.

Task Manager answers the second question with "High impact" and no number. This
page shows a number where Windows recorded one, says what the number covers, and
says so in words when there is none. There is no score.

It reads when the page is opened and when **Check again** is pressed, on one thread
that ends when the reading is done. No timer, no watcher, no network, no
administrator.

One reading took 0.7 to 0.9 s here (5 to 10 s the first time, or on a busy machine) and
about half a second of processor time. A minute later two idle threads were left that a
program which had read nothing did not have, using no processor time that could be measured.

---

## What the numbers mean

| on the page | what it is | what it is not |
|---|---|---|
| **to start** | how long Windows took to get the program going at your last sign-in | not all the program's own doing: it is time by the clock, so a busy disk or a virus scan is in it. It ends when the program is running, not when it is ready |
| **processor time** | what its running processes have used since each of them started, which may be days ago | not start-up cost, and the page says so each time. Processes that have ended are missing from it |
| **memory** | private bytes: asked for and not shared | not what is in RAM this second, which on a full machine is much less |
| **data read** | everything its processes read through file handles | not disk reads. A read answered from memory counts; code paged in does not. Windows separates the two only for administrators |
| **started after sign-in** | when its oldest running process began | if that is hours later the program has restarted since, and the page says none of its figures are from signing in |

**Only "to start" is a start-up cost.** It comes from the shell's own log,
`Microsoft-Windows-Shell-Core/Operational`, which anybody may read. Explorer starts
the Run entries one after another on one thread and writes event 9707 before each
and 9708 after, with the process number. The gap is the time everything later in the
queue spent waiting. The log goes back days, so earlier sign-ins are shown as a range.

Only entries in the Run keys go through that queue. Startup folders, Store apps and
scheduled tasks have no such record, and the page says that instead of a figure.

Task Manager's impact comes from files in `C:\Windows\System32\WDI\LogFiles\StartupInfo`.
Those would give processor and disk use for the start itself. They are closed to
anybody but an administrator, so they are not used.

### Which processes count

An entry's processes are the ones running its file, the same file name in a folder
below it (programs that update themselves do this), or, for a Store app, anything in
the app's own folder. Children count when they come from the same folder or are
Windows' helpers, such as the web view. Any other child is named and left out:
Flow Launcher is the parent of every program opened with it.

`rundll32` and other programs that run whatever they are given are never credited
by file name.

---

## Where it looks

| source | how | switch here? |
|---|---|---|
| Run, your own | registry | **yes** |
| Startup folder, your own | shortcuts, resolved | **yes** |
| Run, everybody's, 64 and 32 bit | registry | no: needs administrator |
| Startup folder, everybody's | shortcuts, resolved | no: needs administrator |
| your 32-bit Run key | registry | no: this laptop has none, so nobody has seen Windows act on one |
| RunOnce | registry | no: each runs once and Windows removes it |
| Run by policy | registry | no: policy |
| Store apps' startup tasks | the app's manifest, and `...\AppModel\SystemAppData` for on or off | no: see below |
| scheduled tasks with a sign-in trigger | Task Scheduler | no: most need administrator |

An entry with no switch here says why, and has a button for the page of Windows that
does have one.

**Not covered:** services and drivers, which start with the computer and not with
you; Active Setup; shell extensions; and scheduled tasks hidden from an account that
is not an administrator, which the page mentions.

**Store apps** keep their switch in an undocumented value of their own. It is read
here and not written, because the only way to prove writing it would have been to
switch one of somebody's real apps.

**Leftovers** are entries whose file Windows says is not there. A file on a drive that
is not plugged in, or in a folder that cannot be read, is "unknown", not a leftover.

---

## The switch

Nothing is deleted or edited. Beside the entry, under
`HKCU\...\Explorer\StartupApproved\Run` (or `StartupFolder`), Windows keeps twelve
bytes: four of state, eight of the time it was switched off.

| | bytes |
|---|---|
| off | `03 00 00 00` and the time |
| on again | `02 00 00 00`, then zeros |
| never switched | no record |

Only the lowest bit decides. Other bits are kept as they were found: this laptop has
`04` on Windows Security's entry, which starts.

Proved on one laptop (Windows 11, build 26300) with a Run entry and a Startup folder
shortcut made for the purpose and removed afterwards; the keys were the same before and
after:

- Switched off here, the Settings app's startup page showed each of them as off.
- Switched by the Settings app itself, on and then off, the records were
  `020000000000000000000000` and `03000000` with the time: byte for byte what is
  written here. This module read both correctly.
- All 24 of the laptop's own entries on that page were in this list, with the same
  names (but for Terminal, listed here as Windows Terminal) and the same on or off.
  The first comparison found two Store apps shown as on here and off there, which is
  why `ShowNotification` is read.
- The 33 scheduled tasks were the 33 that `Get-ScheduledTask` reports with a sign-in
  trigger, and the 12 Run and Startup folder entries were the 12 in
  `Win32_StartupCommand`.

- The page's own switch and warning were pressed through UI Automation, as a screen
  reader does it. The first try failed: that flips a check box without a click.

Not proved: nobody signed out and in again to watch an entry not start, and Task
Manager itself was not opened. It reads the same record as Settings.

Switching off something that looks like security software, or that comes from a
hardware maker, asks first and puts the focus on **Keep it on**. That is a list of
names, so it can miss one. There is no "switch everything off", on purpose.

---

## Checks

```powershell
pwsh -File src\Islet.Modules.Startup\run-checks.ps1
```

303 checks over plain data. They read none of your entries and write nothing.

The harness is run by hand, and needs building first:

```powershell
dotnet build src\Islet.Modules.Startup\harness -c Release
```

| mode | does |
|---|---|
| `--dump` | prints the real list |
| `--shot <path>` | draws the page off screen and checks that every control the keyboard reaches has a name, and no two the same |
| `--idle` | reads once, then shows what is left running. With `--nothing`, the same without reading |
| `--proof add\|off\|on\|show\|remove` | the switch, on an entry of its own called `IsletStartupProof`. With `--link`, a shortcut |
| `--proof-page` | the page's own switch and warning, on a shortcut like that |

> A program started from inside a packaged app, such as Claude's desktop app, can be
> given a private copy of parts of the registry. `--dump` run that way listed thirteen
> RunOnce entries that do not exist. Compare with WMI's `StdRegProv` before believing
> a surprise.

---

## Registering it

`src/Islet.App/Islet.App.csproj`:

```xml
<ProjectReference Include="..\Islet.Modules.Startup\Islet.Modules.Startup.csproj" />
```

`src/Islet.App/App.xaml.cs`:

```csharp
using Islet.Modules.Startup;
```

```csharp
// What starts when you sign in, and what each one costs. On by default, and it costs
// one object until somebody opens the page: it reads then, and only then.
_host.Register(new StartupModule());
```

`Islet.slnx`:

```xml
<Project Path="src/Islet.Modules.Startup/Islet.Modules.Startup.csproj" />
```

The module's id is `startup`. It has a page (`IWorkspaceModule`) and no settings.

### For the command palette

| command | words to find it by | does |
|---|---|---|
| What starts when I sign in | startup, boot, slow, login, autostart | opens the page with id `startup` |
| Open Windows' startup page | startup apps, settings | `QuickActions.OpenSettingsPage("ms-settings:startupapps")` |
| Open Task Scheduler | tasks, scheduled | `QuickActions.OpenSettingsPage("taskschd.msc")` |

Switching an entry is left out: the warning and the reason belong beside the switch,
and the palette has room for neither.
