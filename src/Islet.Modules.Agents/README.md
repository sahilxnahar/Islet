# Coding agents

Which AI coding agents are running on this machine, where each one was started,
how long it has been there, what it is using, and whether anything is happening.

Claude Code, Codex, Copilot CLI, Aider, Gemini CLI and the rest run as long-lived
console processes. Several at once is normal, they end up behind whatever you are
actually looking at, and there is no way to glance at them — you alt-tab through
terminals until you find the one that has been waiting twenty minutes for an
answer. This is one page that says.

On by default (`EnabledByDefault => true`). It changes nothing about how the
machine behaves, and it does not even read the process list until you open the
page.

## What it shows

One card per agent:

| | |
| --- | --- |
| Which agent | "Claude Code", "Aider" |
| Where it was started | its working directory, read from the process |
| How long | `27m`, `8h 7m` |
| What it is using | processor time over the last few seconds, and working set |
| Busy or idle | a badge, and the page calls it a proxy in those words |

And a button that brings its window to the front.

## What it does not read

This is the part worth being precise about, because the module's whole subject
matter is other people's work.

- **No transcript, no log file, no session state.** Nothing the agent is actually
  doing is read, parsed or stored. The module never opens a file belonging to an
  agent.
- **No command line beyond identifying the program.** A command line is read for
  exactly one kind of process — a known interpreter, where the program name alone
  cannot say what is running — and what comes back is turned into an enum and
  dropped. It is never stored, never displayed and never logged. For `claude.exe`
  and the other named binaries the command line is not read at all.
- **The executable, and nothing after it.** Command lines routinely carry an API
  key or a token as a flag. `AgentProcess` has no field for a command line or for
  arguments, so there is no path by which one could reach a window, a log or a
  screenshot. The checks feed a command line full of fake secrets through every
  entry point and then search every field of what comes out.
- **No administrator, no driver, no network.** Handles are opened with
  `PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ`, which Windows grants for
  processes belonging to the same user. A process that refuses is skipped.

"Busy" is a proxy and the page says so on screen. What is measured is processor
time over the last few seconds; an agent waiting on a slow reply from a server is
working and will read as idle. The honest alternative would be to look at what the
agent is doing, which this module deliberately does not do, so a crude proxy is
the ceiling.

### How well the proxy actually works, measured

Worth writing down, because it is weaker than it sounds for one of the agents in
the list. Sampling seven live Claude Code processes repeatedly over a minute:

- waiting on a prompt, or on a reply — **under 1%** of one core
- actually working — **1% to 3%**

Claude Code is a thin client. The work happens on a server, so the local process
spends almost all of its time blocked on a socket whether or not anything is
happening, and the signal is compressed into a couple of per cent. One process did
cross the line and was reported as "looks busy", so the path works on real data —
but only just.

The threshold is 3% and stays there, because the two mistakes are not equally
costly. The question this page answers is "which of my agents is waiting for me",
and a false **busy** means you do not go and look at an agent that needs you,
while a false **idle** only means you look at one that did not. So it errs
towards idle.

An agent that does its work locally — Aider running a test suite, any of them
shelling out to a build — spikes far above this and is unambiguous.

## Telling an agent from something that merely looks like one

The hard case is real and it is on this machine. There are twenty processes called
`claude.exe` here: **twelve are the Claude desktop app** and its Electron helpers,
**eight are Claude Code**. A rule that went looking for the word "claude" would
report all twenty, and would be believed, because a list of running agents is not
the kind of thing anybody double-checks.

Three rules, and only three:

1. **The executable's file name, exactly**, matched against a table. `claude.exe`
   matches. `claude-helper.exe` does not, and nor does anything whatever inside a
   folder called `claude`. A name is compared, never searched for inside a string.

2. **It has to be a console program**, from the subsystem field of the PE header
   of the image on disk. This is what separates the twelve from the eight — the
   desktop app is a GUI binary (subsystem 2) and Claude Code is a console one
   (subsystem 3) — and it does it on what the binary *is*, rather than on a list of
   folders to be suspicious of, which would need updating every time something
   moved. A few hundred bytes, cached by path, read only for name matches.

3. **Interpreters are matched by package, not by word.** An agent installed from
   npm runs as `node.exe` with a script path, so the command line's path-like
   tokens are split into segments and matched against an exact, *adjacent* pair:
   `@anthropic-ai` then `claude-code`. A project folder called
   `my-claude-code-clone` is one segment and is not equal to `claude-code`, so it
   does not match — which is the whole reason for doing it by segment.

The checks are mostly a table of things that look like agents and are not: a
folder called `claude`, a program called `claude-helper`, `cmd /c claude`,
`node my-claude-code-clone\cli.js`, `gh pr list`, `python -m aider_tools.report`,
a GUI program called `codex.exe`.

Recognised: Claude Code, Codex, Copilot CLI (standalone and as a `gh` extension),
Aider (binary, `-m aider`, and from site-packages), Gemini CLI, Cursor Agent,
OpenCode.

## How it finds them, and what that cost

`Win32_Process` via WMI is the obvious way to get a command line, and the brief
asked for both routes to be measured. On this machine, 351 processes running, 20
of them candidates by name — seven runs each, median:

| | best | median | worst |
| --- | --- | --- | --- |
| `Win32_Process`, whole table with command lines | 162 ms | **182 ms** | 216 ms |
| `Win32_Process`, filtered to eight process names | 160 ms | **170 ms** | 179 ms |
| Process list + handle + PEB — what ships | 4.6 ms | **4.9 ms** | 6.1 ms |

Thirty-five times, and the surprise is the middle row: **filtering the WMI query
saves almost nothing**, because what it costs is the round trip into WMI and not
the rows that come back. So there is no version of the WMI route that is cheap
enough for something that polls, and the module does not reference
`System.Management` at all.

Reproduce it with `.\run-checks.ps1 -Measure`.

Those are warm numbers, and the first scan of a session is not one of them: it
reads a few hundred bytes out of every candidate binary to get the PE subsystem,
and on a cold file cache that has been seen to take **820 ms**. The subsystem is
cached by path, so it happens once; the scans after it come back in 12–15 ms. It
lands on the first poll after the page is opened, where there is nothing on screen
to stutter yet.

One more number, because it was not obvious: taking the executable's path from
`Process.MainModule` made a scan **580 ms** on its own — it enumerates every
loaded module in the target process to hand back the first one.
`QueryFullProcessImageName` is the same answer for nothing, and that single change
took the scan from 584 ms to 15 ms.

The shipped route, per poll:

1. `Process.GetProcesses()`, then filter by name — the cheap filter first, so
   everything after it runs for a handful of processes out of 351.
2. For each candidate, one handle, and `QueryFullProcessImageName` for the path.
3. The PE subsystem, cached by path.
4. The command line **only** for a known interpreter or `gh`, read out of the
   process parameters block.
5. The working directory out of the same block; start time, processor time and
   working set from the process.

Processor use is a difference against the previous poll, so the first scan after
the page opens reports zero and the one after it reports properly — better than
blocking the UI thread for a sampling interval.

## When it polls

Every three seconds, **and only while the page is visible**. The app keeps pages
alive and hidden rather than throwing them away, so the timer is started and
stopped from `IsVisibleChanged`. The mixer has the scar that produced this rule: a
tick that kept enumerating audio sessions over COM for the rest of the session
behind a window nobody could see.

## Known limits, stated plainly

- **Bringing a window to the front does not always work.** A console process
  running in a tab of Windows Terminal has no window of its own — the window
  belongs to `WindowsTerminal.exe`, and Windows offers no supported way to get
  from a process in a tab to the tab holding it. The button tries the process's
  own main window and, failing that, says so on itself and disables rather than
  silently doing nothing or activating something arbitrary. An agent in its own
  `conhost` window works.
- **A 32-bit agent's folder is not read.** The process parameters block has a
  different layout seen from a 64-bit process, and reading it with the 64-bit
  offsets would produce convincing nonsense. None of these agents ships a 32-bit
  build; if one ever does, the folder reads "could not be read", which is true.
- **An agent run as another user, or elevated, is not shown.** Opening a handle to
  it is refused and the process is skipped. No attempt is made to ask for more.
- **A file genuinely named `claude.exe` that is a console program would be
  reported.** If you have a console utility of your own with one of these seven
  names, it will appear. There is no further evidence to use that would not mean
  reading what the process is doing.
- **The offsets into the process parameters block are undocumented** in the sense
  that no header ships them. They have been stable for twenty years and every
  debugger on Windows relies on them. Nothing falls over if they ever move: a bad
  read gives an empty string and the folder column says it could not be read.

## Checks

```powershell
.\run-checks.ps1
```

102 checks. No process is started or stopped, nothing is written, nothing goes near
the network; the only reads are the process list and a few hundred bytes of
binaries already on disk. Safe to run while Islet is live.

They end with a real scan of this machine and print what it found — asserting only
that whatever it found is sane, since a machine with no agents on it is not a
failure, plus the one thing that *would* be a bug here: that no packaged desktop
app was mistaken for an agent.

## To wire it in

Nothing here touches `Islet.slnx`, `App.xaml.cs`, `MainWindow.xaml.cs` or
`Islet.App.csproj`. Three additions:

1. `Islet.slnx`, inside the `/src/` folder element:

   ```xml
   <Project Path="src/Islet.Modules.Agents/Islet.Modules.Agents.csproj" />
   ```

2. `src\Islet.App\Islet.App.csproj`, in the `ProjectReference` group:

   ```xml
   <ProjectReference Include="..\Islet.Modules.Agents\Islet.Modules.Agents.csproj" />
   ```

3. `src\Islet.App\App.xaml.cs`, alongside the other registrations:

   ```csharp
   _host.Register(new AgentsModule());
   ```

   with `using Islet.Modules.Agents;` at the top. The constructor is the default
   one; it takes no settings and has no file of its own.

`AgentsModule` implements `IModule` and `IWorkspaceModule`, so it wants a sidebar
entry rather than a settings page — `Glyph` is `\uE756` and
`CreateWorkspaceView()` returns the page. There is nothing to configure, so there
is no `IConfigurableModule`.
