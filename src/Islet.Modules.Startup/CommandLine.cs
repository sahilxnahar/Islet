// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Startup;

internal enum FilePresence
{
    /// <summary>It is there.</summary>
    Present,

    /// <summary>Windows says there is no such file or folder.</summary>
    Missing,

    /// <summary>Nobody could say: no permission, a drive that is not plugged in, no file named at all.</summary>
    Unknown,
}

/// <summary>What a command line turned out to run.</summary>
/// <param name="Program">The program Windows will start, as a full path where one could be worked out.</param>
/// <param name="Arguments">What it is passed.</param>
/// <param name="Subject">
/// The file the entry is really about, when <paramref name="Program"/> is only a host for
/// it: the DLL behind rundll32, the script behind PowerShell. Otherwise the program itself.
/// </param>
/// <param name="Presence">Whether the program, and the subject if there is one, are there.</param>
/// <param name="IsHosted">True when a general-purpose Windows program runs something else.</param>
internal sealed record ParsedCommand(
    string Program, string Arguments, string Subject, FilePresence Presence, bool IsHosted);

/// <summary>
/// Working out which file a startup command runs.
///
/// Written over two functions, "what does this variable expand to" and "is this file
/// there", so every awkward case can be checked without having the file.
///
/// The awkward cases are ordinary. An unquoted path with a space in it is ambiguous:
/// <c>C:\Program Files\HP\Host Launcher\Hpseu.exe -x</c> could name five different
/// programs, and Windows settles it by trying each in turn, shortest first. So does this.
/// </summary>
internal sealed class CommandLine(
    Func<string, string> expand, Func<string, FilePresence> probe, IReadOnlyList<string> searchFolders)
{
    private static readonly string[] ProgramExtensions = [".exe", ".com", ".bat", ".cmd", ".scr", ".vbs", ".js", ".ps1", ".lnk"];

    internal ParsedCommand Parse(string? raw)
    {
        var command = expand((raw ?? "").Trim()).Trim();
        if (command.Length == 0) return new ParsedCommand("", "", "", FilePresence.Unknown, false);

        var (program, arguments, presence) = command[0] == '"' ? Quoted(command) : Unquoted(command);

        var subject = HostedFile(program, arguments);
        if (subject is null) return new ParsedCommand(program, arguments, program, presence, IsHost(program));

        // The host is part of Windows and always there. Whether this entry still does
        // anything depends on the file it was given.
        var (found, subjectPresence) = Locate(subject);
        return new ParsedCommand(program, arguments, found, subjectPresence, true);
    }

    private (string Program, string Arguments, FilePresence Presence) Quoted(string command)
    {
        var end = command.IndexOf('"', 1);
        var inside = end < 0 ? command[1..] : command[1..end];
        var rest = end < 0 ? "" : command[(end + 1)..].Trim();

        var (path, presence) = Locate(inside.Trim());
        return (path, rest, presence);
    }

    private (string Program, string Arguments, FilePresence Presence) Unquoted(string command)
    {
        (string, string, FilePresence)? unsure = null;

        // Every place a space could be the end of the program, shortest first, which
        // is the order CreateProcess tries them in.
        for (var at = NextBreak(command, 0); ; at = NextBreak(command, at + 1))
        {
            var candidate = command[..at].TrimEnd();
            var (path, presence) = Locate(candidate);
            var rest = command[at..].Trim();

            if (presence == FilePresence.Present) return (path, rest, presence);
            if (presence == FilePresence.Unknown && LooksLikeProgram(candidate)) unsure ??= (path, rest, presence);

            if (at >= command.Length) break;
        }

        if (unsure is { } answer) return answer;

        // Nothing is there. Name what was meant: up to the first program extension if
        // there is one, because "C:\Program" is not what anybody registered.
        for (var at = NextBreak(command, 0); ; at = NextBreak(command, at + 1))
        {
            var candidate = command[..at].TrimEnd();
            if (LooksLikeProgram(candidate)) return (candidate, command[at..].Trim(), FilePresence.Missing);
            if (at >= command.Length) break;
        }

        // A path with no extension anywhere is all path; a bare word ends at the space.
        var first = command.Contains('\\', StringComparison.Ordinal) && !command.Contains(" -", StringComparison.Ordinal)
                    && !command.Contains(" /", StringComparison.Ordinal)
            ? command.Length
            : NextBreak(command, 0);
        return (command[..first], command[first..].Trim(), FilePresence.Missing);
    }

    private static int NextBreak(string command, int from)
    {
        var at = command.IndexOf(' ', Math.Min(from, command.Length));
        return at < 0 ? command.Length : at;
    }

    private static bool LooksLikeProgram(string candidate) =>
        Array.Exists(ProgramExtensions, e => candidate.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The full path of a file as named, trying ".exe" and, for a bare name, the
    /// folders Windows searches.
    /// </summary>
    private (string Path, FilePresence Presence) Locate(string named)
    {
        if (named.Length == 0) return (named, FilePresence.Unknown);

        var hasExtension = Path.HasExtension(named);

        if (named.Contains('\\', StringComparison.Ordinal) || named.Contains('/', StringComparison.Ordinal))
        {
            // "C:\Program" is a folder-shaped guess on the way to the real path; only
            // the ".exe" form of it can be a program.
            if (hasExtension)
            {
                var direct = probe(named);
                if (direct != FilePresence.Missing) return (named, direct);
            }

            var withExe = probe(named + ".exe");
            return withExe == FilePresence.Present ? (named + ".exe", withExe) : (named, FilePresence.Missing);
        }

        foreach (var folder in searchFolders)
        {
            var full = Path.Combine(folder, hasExtension ? named : named + ".exe");
            if (probe(full) == FilePresence.Present) return (full, FilePresence.Present);
        }

        return (named, FilePresence.Missing);
    }

    // ---- hosts -------------------------------------------------------------

    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "rundll32.exe", "regsvr32.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe",
        "cscript.exe", "mshta.exe", "msiexec.exe", "explorer.exe", "conhost.exe", "svchost.exe",
    };

    /// <summary>
    /// A program that runs whatever it is given. Its processes cannot be told apart by
    /// their path, so nothing running may be credited to an entry on that evidence.
    /// </summary>
    internal static bool IsHost(string program) => Hosts.Contains(FileName(program));

    internal static string FileName(string path)
    {
        var at = path.LastIndexOfAny(['\\', '/']);
        return at < 0 ? path : path[(at + 1)..];
    }

    private static string? HostedFile(string program, string arguments)
    {
        if (arguments.Length == 0) return null;

        switch (FileName(program).ToUpperInvariant())
        {
            case "RUNDLL32.EXE":
            {
                // rundll32 "C:\a b\x.dll",Entry args  — the comma ends the file name.
                var file = arguments[0] == '"' ? FirstToken(arguments) : arguments.Split(',')[0].Trim();
                var comma = file.IndexOf(',', StringComparison.Ordinal);
                if (comma >= 0) file = file[..comma];
                if (file.Length == 0) return null;
                return Path.HasExtension(file) ? file : file + ".dll";
            }

            case "REGSVR32.EXE":
            case "WSCRIPT.EXE":
            case "CSCRIPT.EXE":
            case "MSHTA.EXE":
                return FirstFile(Tokens(arguments));

            case "POWERSHELL.EXE":
            case "PWSH.EXE":
            {
                var tokens = Tokens(arguments);
                for (var i = 0; i + 1 < tokens.Count; i++)
                {
                    if (tokens[i].Equals("-File", StringComparison.OrdinalIgnoreCase)
                        || tokens[i].Equals("-f", StringComparison.OrdinalIgnoreCase)) return tokens[i + 1];
                }

                return null;
            }

            case "CMD.EXE":
            {
                // "cmd /c start "" x.exe" can run anything at all. Only the plain case,
                // a file straight after the switch, is worth claiming to understand.
                var tokens = Tokens(arguments);
                var at = tokens.FindIndex(t => t.Equals("/c", StringComparison.OrdinalIgnoreCase)
                                               || t.Equals("/k", StringComparison.OrdinalIgnoreCase));
                if (at < 0 || at + 1 >= tokens.Count) return null;
                var next = tokens[at + 1].Trim('"');
                return next.Contains('\\', StringComparison.Ordinal) && LooksLikeProgram(next) ? next : null;
            }

            default:
                return null;
        }
    }

    private static string? FirstFile(List<string> tokens) =>
        tokens.Find(t => t.Length > 0 && t[0] is not ('/' or '-') && Path.HasExtension(t));

    private static string FirstToken(string text) => Tokens(text) is [var first, ..] ? first : "";

    /// <summary>Split on spaces, keeping quoted runs together and dropping the quotes.</summary>
    internal static List<string> Tokens(string text)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        var any = false;

        foreach (var c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (c == ' ' && !quoted)
            {
                if (any) tokens.Add(current.ToString());
                current.Clear();
                any = false;
            }
            else
            {
                current.Append(c);
                any = true;
            }
        }

        if (any) tokens.Add(current.ToString());
        return tokens;
    }
}
