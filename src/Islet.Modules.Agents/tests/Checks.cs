// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Islet.Modules.Agents.Tests;

/// <summary>
/// Headless checks for the agents module.
///
/// Same shape as tests\Checks.cs in Islet.Core and in the Display module: a
/// console program, no test framework, one `dotnet run`. Nothing here starts a
/// process, stops one, writes anywhere or goes near the network. It reads the
/// process list and, for the PE header checks, a few hundred bytes of binaries
/// that are already on the machine. Safe to run while Islet is live.
///
/// What it is really for is the classifier, and specifically its false positives.
/// On the machine this was written on there are twenty processes called
/// <c>claude.exe</c>, and twelve of them are the Claude desktop app rather than
/// Claude Code. A classifier that went looking for the word "claude" would report
/// all twenty and be believed. So most of what follows is a table of command lines
/// that look like agents and are not.
///
/// `--measure` runs the timing comparison between WMI and the route the module
/// takes instead. It is not part of the checks: it touches the real machine and
/// its numbers move about, and a check that fails because something else was busy
/// is a check nobody trusts.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        if (args.Length > 0 && args[0].TrimStart('-') is "measure")
        {
            Measure();
            return 0;
        }

        RealAgentChecks();
        NearMissChecks();
        InterpreterChecks();
        ConsoleRuleChecks();
        TokeniserChecks();
        NothingIsRetainedChecks();
        BusyChecks();
        FormattingChecks();
        RealMachineChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Command lines taken from real installs. The Claude Code one is copied
    /// verbatim from this machine, arguments and all.
    /// </summary>
    private static void RealAgentChecks()
    {
        Section("Agents that really are agents");

        // Verbatim from this machine: Claude Code as the desktop app installs it.
        Is("Claude Code, native install", AgentKind.ClaudeCode,
            @"C:\Users\sahil\AppData\Local\Claude-Data\claude_pzs8sxrjxfjjc\claude-code\2.1.353\f5626b3f7bde\claude.exe",
            @"""C:\Users\sahil\AppData\Local\Claude-Data\claude_pzs8sxrjxfjjc\claude-code\2.1.353\f5626b3f7bde\claude.exe"" --output-format stream-json --verbose --input-format stream-json");

        Is("Claude Code, no arguments at all", AgentKind.ClaudeCode,
            @"C:\Users\sahil\.local\bin\claude.exe", null);

        Is("Claude Code from npm, under node", AgentKind.ClaudeCode,
            @"C:\Program Files\nodejs\node.exe",
            @"""C:\Program Files\nodejs\node.exe"" ""C:\Users\sahil\AppData\Roaming\npm\node_modules\@anthropic-ai\claude-code\cli.js""");

        Is("Codex", AgentKind.Codex, @"C:\Users\sahil\.codex\bin\codex.exe", @"codex.exe");

        Is("Codex from npm, under node", AgentKind.Codex,
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe C:\Users\sahil\AppData\Roaming\npm\node_modules\@openai\codex\bin\codex.js");

        Is("Copilot CLI", AgentKind.CopilotCli,
            @"C:\Users\sahil\AppData\Local\Programs\copilot\copilot.exe", null);

        Is("Copilot as a gh extension", AgentKind.CopilotCli,
            @"C:\Program Files\GitHub CLI\gh.exe", @"gh.exe copilot suggest ""rename a branch""");

        Is("Aider as its own binary", AgentKind.Aider,
            @"C:\Users\sahil\.local\bin\aider.exe", @"aider.exe --model sonnet src\main.py");

        Is("Aider as a python module", AgentKind.Aider,
            @"C:\Python312\python.exe", @"python.exe -m aider --yes");

        Is("Aider from site-packages", AgentKind.Aider,
            @"C:\Python312\python.exe",
            @"C:\Python312\python.exe C:\Python312\Lib\site-packages\aider\__main__.py");

        Is("Gemini CLI", AgentKind.GeminiCli, @"C:\Users\sahil\.local\bin\gemini.exe", null);

        Is("Gemini CLI from npm", AgentKind.GeminiCli,
            @"C:\Program Files\nodejs\node.exe",
            @"node C:\Users\sahil\AppData\Roaming\npm\node_modules\@google\gemini-cli\dist\index.js");

        Is("Cursor Agent", AgentKind.CursorAgent, @"C:\Users\sahil\.cursor\bin\cursor-agent.exe", null);
        Is("OpenCode", AgentKind.OpenCode, @"C:\Users\sahil\.opencode\bin\opencode.exe", null);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The whole point. Every one of these contains a word that would match a
    /// careless rule, and not one of them is an agent.
    /// </summary>
    private static void NearMissChecks()
    {
        Section("Things that look like agents and are not");

        // The one that actually happens: twelve of these are running right now.
        // It is a GUI binary, so the console rule stops it — see ConsoleRuleChecks.
        IsNot("the Claude desktop app's renderer",
            @"C:\Program Files\WindowsApps\Claude_19.39161.4.0_x64__pzs8sxrjxfjjc\app\Claude.exe",
            @"""C:\Program Files\WindowsApps\Claude_19.39161.4.0_x64__pzs8sxrjxfjjc\app\Claude.exe"" --type=renderer",
            console: false);

        IsNot("a text editor with a file in a folder called claude",
            @"C:\Windows\System32\notepad.exe",
            @"notepad.exe C:\Users\sahil\claude\notes.txt");

        IsNot("a program whose own folder is called claude",
            @"C:\Users\sahil\claude\tools\build.exe", @"build.exe --release");

        IsNot("a program whose name merely starts with claude",
            @"C:\tools\claude-helper.exe", @"claude-helper.exe --watch");

        IsNot("a program whose name merely ends with codex",
            @"C:\Games\Codex\mycodex.exe", @"mycodex.exe");

        IsNot("a shell asked to run an agent — the agent will show up as itself",
            @"C:\Windows\System32\cmd.exe", @"cmd.exe /c claude --version");

        IsNot("the same through PowerShell",
            @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
            @"powershell.exe -NoProfile -Command ""claude --print 'hello'""");

        IsNot("a node process in a folder named after the package",
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe C:\Users\sahil\Projects\my-claude-code-clone\cli.js");

        IsNot("a node process whose path merely contains the scope as part of a word",
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe C:\dev\@anthropic-ai-notes\claude-code-reading\index.js");

        IsNot("a node process with the two segments present but not adjacent",
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe C:\dev\@anthropic-ai\archive\2024\claude-code\notes.js");

        IsNot("a node process in a folder simply called claude",
            @"C:\Program Files\nodejs\node.exe", @"node.exe C:\work\claude\server.js");

        IsNot("gh doing something else entirely",
            @"C:\Program Files\GitHub CLI\gh.exe", @"gh.exe pr list --limit 20");

        IsNot("gh with a flag before any subcommand",
            @"C:\Program Files\GitHub CLI\gh.exe", @"gh.exe --version");

        IsNot("python running something whose module name starts with aider",
            @"C:\Python312\python.exe", @"python.exe -m aider_tools.report");

        IsNot("python running a file called aider.py in some project",
            @"C:\Python312\python.exe", @"python.exe C:\Users\sahil\scratch\aider.py");

        IsNot("Islet itself", @"C:\Users\sahil\Projects\Islet\src\Islet.App\bin\Islet.exe", @"Islet.exe");

        IsNot("an empty path", "", null);
        IsNot("a path that is only a name with no agent in it", "svchost.exe", "svchost.exe -k netsvcs");

        // A GUI program called codex.exe — a game, a note-taking app. The console
        // rule is what keeps it out, and it is the same rule that handles the
        // Claude desktop app.
        IsNot("a GUI program that happens to be called codex",
            @"C:\Games\Codex\codex.exe", @"codex.exe", console: false);
    }

    // ------------------------------------------------------------------

    private static void InterpreterChecks()
    {
        Section("Interpreters are matched by package, not by word");

        // The interpreter's own path says nothing about what it is running, so a
        // node.exe that happens to live under a path with the package name in it
        // must not count.
        IsNot("the interpreter's own path is not evidence",
            @"C:\Users\sahil\@anthropic-ai\claude-code\node.exe", @"node.exe server.js");

        Is("but the script's path is", AgentKind.ClaudeCode,
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe C:\x\node_modules\@anthropic-ai\claude-code\cli.js");

        Is("forward slashes work the same way", AgentKind.ClaudeCode,
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe C:/Users/sahil/npm/node_modules/@anthropic-ai/claude-code/cli.js");

        Is("case does not matter", AgentKind.ClaudeCode,
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe C:\X\node_modules\@ANTHROPIC-AI\Claude-Code\cli.js");

        Is("bun counts as an interpreter", AgentKind.ClaudeCode,
            @"C:\Users\sahil\.bun\bin\bun.exe",
            @"bun.exe C:\x\node_modules\@anthropic-ai\claude-code\cli.js");

        IsNot("pythonw is not — a windowless python is not an agent in a terminal",
            @"C:\Python312\pythonw.exe", @"pythonw.exe -m aider");

        IsNot("an unknown interpreter is not trusted with the same path",
            @"C:\ruby\ruby.exe", @"ruby.exe C:\x\node_modules\@anthropic-ai\claude-code\cli.js");

        IsNot("an interpreter with no arguments is just an interpreter",
            @"C:\Program Files\nodejs\node.exe", @"node.exe");

        IsNot("a flag that happens to contain a package path is still a flag",
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe --require=@anthropic-ai/claude-code server.js");
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The rule that does the heavy lifting, checked against the real binaries on
    /// this machine rather than only against a constant — because a rule about
    /// what a file is should be exercised against a file.
    /// </summary>
    private static void ConsoleRuleChecks()
    {
        Section("Only console programs count");

        Is("a console claude.exe is Claude Code", AgentKind.ClaudeCode,
            @"C:\somewhere\claude.exe", null, console: true);

        IsNot("the same name as a GUI program is not", @"C:\somewhere\claude.exe", null, console: false);

        IsNot("and a GUI node.exe running the real package is not either",
            @"C:\Program Files\nodejs\node.exe",
            @"node.exe C:\x\node_modules\@anthropic-ai\claude-code\cli.js",
            console: false);

        Section("Reading the subsystem out of a real PE header");

        Eq("cmd.exe is a console program (subsystem 3)",
            3, AgentScan.ReadSubsystem(Path.Combine(SystemFolder(), "cmd.exe")));

        Eq("notepad.exe is a GUI program (subsystem 2)",
            2, AgentScan.ReadSubsystem(Path.Combine(SystemFolder(), "notepad.exe")));

        Eq("a file that is not a binary reports nothing rather than throwing",
            -1, AgentScan.ReadSubsystem(Path.Combine(SystemFolder(), "drivers", "etc", "hosts")));

        Eq("a file that is not there reports nothing",
            -1, AgentScan.ReadSubsystem(Path.Combine(Path.GetTempPath(), "islet-no-such-binary.exe")));

        // And the case this whole rule exists for, taken from the processes that
        // are actually running rather than from a folder on disk.
        //
        // Asking the running processes rather than searching: the desktop app
        // lives under C:\Program Files\WindowsApps, whose ACLs refuse directory
        // enumeration to an unelevated process. The binary itself reads perfectly
        // well — it is listing the folder that is blocked — so the first version
        // of this check skipped itself on the one machine that had the awkward
        // case to check. Skipped rather than failed when the two are not both
        // running: this is about a real situation, not about every machine having
        // it.
        var desktop = RunningClaudeUnder("WindowsApps");
        var cli = RunningClaudeUnder("claude-code");

        if (desktop is not null)
        {
            Eq("the running Claude desktop app really is a GUI binary",
                2, AgentScan.ReadSubsystem(desktop));

            IsNot("so the classifier leaves it alone, despite the name",
                desktop, null, console: false);
        }
        else
        {
            Skip("the Claude desktop app is not running, so its binary was not checked");
        }

        if (cli is not null)
        {
            Eq("the running Claude Code really is a console binary",
                3, AgentScan.ReadSubsystem(cli));

            Is("and the classifier does recognise it", AgentKind.ClaudeCode,
                cli, null, console: true);
        }
        else
        {
            Skip("Claude Code is not running, so its binary was not checked");
        }

        if (desktop is not null && cli is not null)
        {
            Check("the two are genuinely the same file name, told apart only by the rule",
                string.Equals(
                    Path.GetFileName(desktop), Path.GetFileName(cli),
                    StringComparison.OrdinalIgnoreCase));
        }
    }

    // ------------------------------------------------------------------

    private static void TokeniserChecks()
    {
        Section("Splitting a command line");

        var quoted = AgentClassifier.Tokenise(
            @"""C:\Program Files\nodejs\node.exe"" ""C:\a b\cli.js"" --flag");

        Eq("a quoted path stays one token", 3, quoted.Count);
        Eq("and keeps its spaces", @"C:\Program Files\nodejs\node.exe", quoted[0]);
        Eq("as does the second", @"C:\a b\cli.js", quoted[1]);
        Eq("and the flag is its own token", "--flag", quoted[2]);

        Eq("runs of spaces do not make empty tokens", 2,
            AgentClassifier.Tokenise("  node.exe     script.js  ").Count);

        Eq("an empty command line is no tokens", 0, AgentClassifier.Tokenise("").Count);
        Eq("tabs separate too", 2, AgentClassifier.Tokenise("node.exe\tscript.js").Count);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The privacy promise, as a check rather than as a comment.
    ///
    /// A command line can carry an API key, a token or a password in a URL. The
    /// module's answer is that nothing derived from one survives the classifier,
    /// which returns an enum. These feed secrets through every entry point that
    /// takes a command line and then look for them in everything that comes out.
    /// </summary>
    private static void NothingIsRetainedChecks()
    {
        Section("Nothing beyond the executable is ever kept");

        const string Secret = "sk-ant-SUPERSECRET-0123456789";
        const string Token = "ghp_ANOTHERSECRET9876543210";

        var commandLine =
            @"""C:\Users\sahil\.local\bin\claude.exe"" --api-key " + Secret +
            " --token " + Token + @" --resume C:\Users\sahil\Private\clients\acme\plan.md";

        var kind = AgentClassifier.Identify(@"C:\Users\sahil\.local\bin\claude.exe", commandLine, true);
        Eq("it is still recognised", AgentKind.ClaudeCode, kind);

        // The classifier's whole output is an enum, so there is nowhere for a
        // secret to be. Stated as a check anyway, because the value of the promise
        // is that it keeps being true after somebody edits the file.
        Check("the classifier's answer is an enum and nothing else", kind.GetType().IsEnum);

        var name = AgentClassifier.DisplayName(kind);
        Check("the display name carries nothing from the command line",
            !name.Contains(Secret, StringComparison.Ordinal) &&
            !name.Contains(Token, StringComparison.Ordinal) &&
            !name.Contains("--api-key", StringComparison.Ordinal) &&
            !name.Contains("acme", StringComparison.Ordinal));

        // And the record the page is given. Built here by hand, the same way the
        // scan builds it, and then searched field by field.
        var agent = new AgentProcess
        {
            ProcessId = 1234,
            Kind = kind,
            Name = name,
            Executable = @"C:\Users\sahil\.local\bin\claude.exe",
            WorkingDirectory = @"C:\Users\sahil\Projects\Islet",
            Started = DateTime.Now.AddMinutes(-20),
            CpuPercent = 12,
            MemoryBytes = 180 * 1024 * 1024,
            Busy = true,
        };

        Check("no field of the record holds any of it", NothingLeaked(agent, [Secret, Token, "--api-key", "acme", "plan.md", "--resume"]));

        // Including the whole record printed out, which is what a log line or a
        // debugger would show.
        var printed = agent.ToString();
        Check("nor does the record printed whole",
            !printed.Contains(Secret, StringComparison.Ordinal) &&
            !printed.Contains(Token, StringComparison.Ordinal) &&
            !printed.Contains("--api-key", StringComparison.Ordinal));

        Check("the executable is kept with nothing after it",
            agent.Executable.EndsWith("claude.exe", StringComparison.Ordinal) &&
            !agent.Executable.Contains(' ', StringComparison.Ordinal));

        // The record has no place to put a command line even if somebody wanted to.
        var properties = typeof(AgentProcess).GetProperties();
        var hasCommandLine = false;
        foreach (var property in properties)
        {
            if (property.Name.Contains("Command", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Contains("Argument", StringComparison.OrdinalIgnoreCase))
            {
                hasCommandLine = true;
            }
        }

        Check("the record has no field for a command line or arguments", !hasCommandLine);
    }

    private static bool NothingLeaked(AgentProcess agent, string[] secrets)
    {
        foreach (var property in typeof(AgentProcess).GetProperties())
        {
            if (property.GetValue(agent) is not string text) continue;

            foreach (var secret in secrets)
            {
                if (text.Contains(secret, StringComparison.OrdinalIgnoreCase)) return false;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------

    private static void BusyChecks()
    {
        Section("Busy or idle");

        Check("nothing at all is idle", !AgentActivity.IsBusy(0));
        Check("a trace is idle", !AgentActivity.IsBusy(0.4));
        Check("just under the line is idle", !AgentActivity.IsBusy(AgentActivity.BusyPercent - 0.01));
        Check("the line itself is busy", AgentActivity.IsBusy(AgentActivity.BusyPercent));
        Check("well over the line is busy", AgentActivity.IsBusy(85));
        Check("more than one core's worth is busy", AgentActivity.IsBusy(380));
        Check("a reading that is not a number is idle, not busy", !AgentActivity.IsBusy(double.NaN));

        Section("Turning processor time into a percentage");

        Eq("half a second over one second is 50% of a core",
            50.0, AgentActivity.PercentOfOneCore(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)));

        Eq("nothing used is nothing",
            0.0, AgentActivity.PercentOfOneCore(TimeSpan.Zero, TimeSpan.FromSeconds(3)));

        Eq("four cores for three seconds reads as 400%, not 100%",
            400.0, AgentActivity.PercentOfOneCore(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(3)));

        Eq("an interval of zero does not divide by it",
            0.0, AgentActivity.PercentOfOneCore(TimeSpan.FromSeconds(1), TimeSpan.Zero));

        Eq("a negative interval does not either",
            0.0, AgentActivity.PercentOfOneCore(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(-1)));

        // A counter that goes backwards means the process was replaced by another
        // with the same id. Zero, not a negative percentage.
        Eq("time going backwards reads as nothing",
            0.0, AgentActivity.PercentOfOneCore(TimeSpan.FromSeconds(-2), TimeSpan.FromSeconds(3)));

        Eq("an absurd reading is capped rather than shown",
            999.0, AgentActivity.PercentOfOneCore(TimeSpan.FromHours(1), TimeSpan.FromSeconds(1)));
    }

    // ------------------------------------------------------------------

    private static void FormattingChecks()
    {
        Section("How it reads on the page");

        Eq("seconds", "45s", AgentActivity.Elapsed(TimeSpan.FromSeconds(45)));
        Eq("minutes", "12m", AgentActivity.Elapsed(TimeSpan.FromMinutes(12)));
        Eq("hours and minutes", "2h 30m", AgentActivity.Elapsed(TimeSpan.FromMinutes(150)));
        Eq("days and hours", "3d 4h", AgentActivity.Elapsed(TimeSpan.FromHours(76)));
        Eq("a negative age does not show a minus", "0s", AgentActivity.Elapsed(TimeSpan.FromSeconds(-5)));

        Eq("megabytes", "180 MB", AgentActivity.Memory(180 * 1024 * 1024));
        Eq("gigabytes keep a decimal", "1.5 GB", AgentActivity.Memory((long)(1.5 * 1024 * 1024 * 1024)));
        Eq("nothing is a dash", "—", AgentActivity.Memory(0));

        Eq("a trace of processor time", "<1%", AgentActivity.Cpu(0.2));
        Eq("a real reading", "37%", AgentActivity.Cpu(37.4));

        // The pair that made the decimal necessary: on a real scan these printed
        // as "3%" and "3%", one badged idle and one busy, which reads as a bug.
        Eq("just under the line keeps its decimal", "2.6%", AgentActivity.Cpu(2.6));
        Eq("and just on it is visibly different", "3.0%", AgentActivity.Cpu(3.0));
        Check("so the two can never print the same and disagree",
            AgentActivity.Cpu(2.6) != AgentActivity.Cpu(3.0)
                && !AgentActivity.IsBusy(2.6) && AgentActivity.IsBusy(3.0));

        Section("Names");

        Eq("Claude Code", "Claude Code", AgentClassifier.DisplayName(AgentKind.ClaudeCode));
        Eq("Copilot CLI", "Copilot CLI", AgentClassifier.DisplayName(AgentKind.CopilotCli));
        Eq("Gemini CLI", "Gemini CLI", AgentClassifier.DisplayName(AgentKind.GeminiCli));
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// A scan of the machine this is running on. Not an assertion about what is
    /// there — that would fail on a machine with no agents, which is most of them —
    /// but a check that the scan completes, stays inside its own rules, and says
    /// something sane about whatever it found.
    /// </summary>
    private static void RealMachineChecks()
    {
        Section("A real scan of this machine");

        var scan = new AgentScan();

        var clock = Stopwatch.StartNew();
        var found = scan.Scan();
        clock.Stop();

        Check("the scan completed without throwing", true);
        Console.WriteLine($"        found {found.Count} agent(s) in {clock.ElapsedMilliseconds} ms");

        // A second scan after a pause, because the first one only seeds the
        // processor-time samples: the reading everything else is based on is a
        // difference, so a single scan can only ever say zero. Printing the first
        // scan's zeroes as though they meant idle would be exactly the kind of
        // thing this module is supposed not to do.
        Thread.Sleep((int)AgentActivity.Window.TotalMilliseconds);
        found = scan.Scan();

        foreach (var agent in found)
        {
            Console.WriteLine(
                $"        · {agent.Name}, pid {agent.ProcessId}, " +
                $"{AgentActivity.Elapsed(agent.Age)}, " +
                $"cpu {AgentActivity.Cpu(agent.CpuPercent)}, " +
                $"{AgentActivity.Memory(agent.MemoryBytes)}, " +
                $"{(agent.Busy ? "LOOKS BUSY" : "idle")}, " +
                $"{(agent.WorkingDirectory ?? "folder unreadable")}");
        }

        var sane = true;
        foreach (var agent in found)
        {
            if (agent.Kind == AgentKind.None) sane = false;
            if (string.IsNullOrWhiteSpace(agent.Name)) sane = false;
            if (string.IsNullOrWhiteSpace(agent.Executable)) sane = false;
            if (agent.ProcessId <= 0) sane = false;
            if (agent.Started > DateTime.Now.AddMinutes(1)) sane = false;
            if (agent.Executable.Contains(" --", StringComparison.Ordinal)) sane = false;
        }

        Check("everything it found is a real agent with a name, a path and a start time", sane);

        // The one that would be a bug on this machine: the Claude desktop app must
        // never be in the list, however many of it are running.
        var desktopAppReported = false;
        foreach (var agent in found)
        {
            if (agent.Executable.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
            {
                desktopAppReported = true;
            }
        }

        Check("no packaged desktop app was mistaken for an agent", !desktopAppReported);

        // A second scan has to work too — the first one seeds the processor-time
        // samples and the second is the one that produces a reading.
        var again = scan.Scan();
        Check("a second scan works as well, and the samples from the first did not upset it",
            again.Count >= 0);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The comparison the brief asked for: WMI against the route this module
    /// takes. Run with `--measure`, never as part of the checks — the numbers move
    /// about with whatever else the machine is doing, and a check that fails
    /// because a build was running is a check nobody trusts.
    /// </summary>
    private static void Measure()
    {
        Console.WriteLine("Measuring the two ways of finding agents");
        Console.WriteLine("========================================");
        Console.WriteLine();

        var processes = Process.GetProcesses().Length;
        Console.WriteLine($"{processes} processes on this machine right now.");
        Console.WriteLine();

        // Warm everything up: first calls measure JIT and COM start-up, not work.
        _ = WmiFullTable();
        _ = WmiFiltered();
        var scan = new AgentScan();
        _ = scan.Scan();

        Console.WriteLine($"{"",-44}{"best",8}{"median",9}{"worst",9}");
        Report("Win32_Process, whole table + command lines", () => WmiFullTable());
        Report("Win32_Process, filtered by name", () => WmiFiltered());
        Report("Process list + handle + PEB (what ships)", () => scan.Scan().Count);

        Console.WriteLine();
        Console.WriteLine("Filtering the WMI query saves almost nothing: what it costs is the round");
        Console.WriteLine("trip into WMI, not the rows that come back. The shipped route opens a");
        Console.WriteLine("handle only for the processes whose name could possibly be an agent, and");
        Console.WriteLine("reads the PEB only for the ones run by an interpreter.");
    }

    private static void Report(string what, Func<int> run)
    {
        const int Runs = 7;
        var times = new List<double>(Runs);

        for (var i = 0; i < Runs; i++)
        {
            var clock = Stopwatch.StartNew();
            _ = run();
            clock.Stop();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        Console.WriteLine($"{what,-44}{times[0],7:0.0}ms{times[Runs / 2],8:0.0}ms{times[^1],8:0.0}ms");
    }

    private static int WmiFullTable()
    {
        var count = 0;
        using var searcher = new System.Management.ManagementObjectSearcher(
            "SELECT ProcessId, Name, ExecutablePath, CommandLine FROM Win32_Process");

        foreach (var row in searcher.Get())
        {
            using (row) { _ = row["CommandLine"]; count++; }
        }

        return count;
    }

    private static int WmiFiltered()
    {
        var count = 0;
        using var searcher = new System.Management.ManagementObjectSearcher(
            "SELECT ProcessId, Name, ExecutablePath, CommandLine FROM Win32_Process " +
            "WHERE Name = 'claude.exe' OR Name = 'node.exe' OR Name = 'codex.exe' OR " +
            "Name = 'aider.exe' OR Name = 'gemini.exe' OR Name = 'copilot.exe' OR " +
            "Name = 'python.exe' OR Name = 'gh.exe'");

        foreach (var row in searcher.Get())
        {
            using (row) { _ = row["CommandLine"]; count++; }
        }

        return count;
    }

    // ---- helpers ----

    private static string SystemFolder() => Environment.GetFolderPath(Environment.SpecialFolder.System);

    /// <summary>
    /// The path of a running process called claude whose executable sits under a
    /// given folder name, or null if none is running.
    ///
    /// The processes rather than the disk, because the desktop app lives under
    /// C:\Program Files\WindowsApps, which refuses directory listing to an
    /// unelevated process — the binary reads fine, it is the enumeration that is
    /// blocked, so searching for it always came up empty and the check that most
    /// needed to run was the one that skipped itself. A process already running
    /// tells us its own path for free.
    ///
    /// Null is a perfectly good answer: on a machine where neither is running the
    /// caller skips rather than fails.
    /// </summary>
    private static string? RunningClaudeUnder(string folderName)
    {
        foreach (var process in Process.GetProcessesByName("claude"))
        {
            try
            {
                var path = process.MainModule?.FileName;

                if (path is not null && path.Contains(folderName, StringComparison.OrdinalIgnoreCase))
                {
                    return path;
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                // A process that ended between the list and the question, or one
                // this user may not look inside. Neither is interesting here.
            }
            finally
            {
                process.Dispose();
            }
        }

        return null;
    }

    private static void Is(string what, AgentKind expected, string path, string? commandLine, bool console = true) =>
        Eq(what, expected, AgentClassifier.Identify(path, commandLine, console));

    private static void IsNot(string what, string path, string? commandLine, bool console = true) =>
        Eq(what, AgentKind.None, AgentClassifier.Identify(path, commandLine, console));

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Skip(string what) => Console.WriteLine($"  skip  {what}");

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }
}
