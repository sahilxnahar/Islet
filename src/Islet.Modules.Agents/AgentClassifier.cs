// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Agents;

/// <summary>Which coding agent a process is, if it is one at all.</summary>
internal enum AgentKind
{
    None = 0,
    ClaudeCode,
    Codex,
    CopilotCli,
    Aider,
    GeminiCli,
    CursorAgent,
    OpenCode,
}

/// <summary>
/// Deciding whether a process is a coding agent, from its executable and its
/// command line — and nothing else.
///
/// The whole difficulty is false positives, and it is not hypothetical. On the
/// machine this was written on there are twenty processes called
/// <c>claude.exe</c>: twelve of them are the Claude desktop app and its Electron
/// helpers, and eight are Claude Code. A classifier that matched the word "claude"
/// anywhere would report all twenty, and a person glancing at the page would be
/// told they have twelve agents running that do not exist.
///
/// So the rules are deliberately narrow, and there are only three of them.
///
/// 1. **The executable's file name, exactly.** <c>claude.exe</c> matches;
///    <c>claude-helper.exe</c> does not, and neither does anything at all in a
///    folder called <c>claude</c>. A name is matched against a table, never
///    searched for inside a string.
///
/// 2. **It has to be a console program.** Agents are long-lived console
///    processes; that is the premise of the module. The Claude desktop app is a
///    GUI binary, and the subsystem in its PE header says so — which is what
///    separates those twelve processes from the eight, cleanly, without a list of
///    folders to distrust. The caller reads the header; this file only takes the
///    answer, so the rule stays checkable without a file on disk.
///
/// 3. **Interpreters are matched by package, not by word.** An agent installed
///    from npm runs as <c>node.exe</c> with a script path, so for a known
///    interpreter the command line's path-like tokens are split into segments and
///    matched against an exact, adjacent pair — <c>@anthropic-ai</c> then
///    <c>claude-code</c>. A project folder called <c>my-claude-code-clone</c> is
///    one segment and is not equal to <c>claude-code</c>, so it does not match,
///    and that is the entire point of doing it by segment.
///
/// The command line is read here and goes no further. Nothing in this file returns
/// any part of it: the answer is an enum. Command lines carry secrets passed as
/// flags — an API key, a token, a password in a URL — and the way to be sure none
/// of that is ever displayed, logged or written down is for there to be no path by
/// which it could be.
/// </summary>
internal static class AgentClassifier
{
    /// <summary>
    /// Programs that are an agent by name. Stems, so without the .exe.
    ///
    /// Each of these is a name somebody chose for a coding agent and would be a
    /// strange name for anything else. Even so, rule 2 still applies: a game called
    /// <c>codex.exe</c> is a GUI program and is not reported.
    /// </summary>
    private static readonly (string Stem, AgentKind Kind)[] Binaries =
    [
        ("claude", AgentKind.ClaudeCode),
        ("codex", AgentKind.Codex),
        ("copilot", AgentKind.CopilotCli),
        ("aider", AgentKind.Aider),
        ("gemini", AgentKind.GeminiCli),
        ("cursor-agent", AgentKind.CursorAgent),
        ("opencode", AgentKind.OpenCode),
    ];

    /// <summary>
    /// Programs that run somebody else's code, and so say nothing by themselves
    /// about what is running.
    ///
    /// <c>pythonw</c> is deliberately absent: it is the windowless Python, which an
    /// agent you are talking to in a terminal is not.
    /// </summary>
    private static readonly string[] Interpreters =
    [
        "node", "bun", "deno", "python", "python3", "py",
    ];

    /// <summary>
    /// Package paths, as adjacent path segments. Both segments must be present,
    /// next to each other, and equal — not contained in, not starting with.
    /// </summary>
    private static readonly (string First, string Second, AgentKind Kind)[] Packages =
    [
        ("@anthropic-ai", "claude-code", AgentKind.ClaudeCode),
        ("@openai", "codex", AgentKind.Codex),
        ("@google", "gemini-cli", AgentKind.GeminiCli),
        ("@github", "copilot", AgentKind.CopilotCli),
        // Aider is a Python package, so it is a folder with an entry point in it
        // rather than a scoped npm name.
        ("aider", "__main__.py", AgentKind.Aider),
        ("aider", "main.py", AgentKind.Aider),
    ];

    /// <summary>
    /// Python modules started with <c>-m</c>. An exact token, so <c>-m aider</c>
    /// matches and <c>-m aider_extras</c> does not.
    /// </summary>
    private static readonly (string Module, AgentKind Kind)[] Modules =
    [
        ("aider", AgentKind.Aider),
    ];

    /// <summary>
    /// Which agent this process is, or <see cref="AgentKind.None"/>.
    /// </summary>
    /// <param name="executablePath">
    /// The full path to the running image. Only its file name is used for the
    /// match — the folders it sits in are not evidence of anything, which is the
    /// rule that keeps <c>C:\Users\me\claude\notes\build.exe</c> out.
    /// </param>
    /// <param name="commandLine">
    /// The whole command line, used only to identify an interpreter's payload. It
    /// is not kept, returned, or looked at for any other purpose. Null is fine and
    /// means an agent can still be recognised by rule 1.
    /// </param>
    /// <param name="isConsoleProgram">
    /// Whether the executable's PE header says it is a console program. Passed in
    /// rather than read here so that this stays a pure function over its inputs.
    /// </param>
    internal static AgentKind Identify(string? executablePath, string? commandLine, bool isConsoleProgram)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return AgentKind.None;

        // A GUI program is not one of these, whatever it is called. This is the
        // rule that tells the Claude desktop app from Claude Code, and it is first
        // because it is the one that is load-bearing.
        if (!isConsoleProgram) return AgentKind.None;

        var stem = Stem(executablePath);
        if (stem.Length == 0) return AgentKind.None;

        foreach (var (name, kind) in Binaries)
        {
            if (string.Equals(stem, name, StringComparison.Ordinal)) return kind;
        }

        if (string.IsNullOrWhiteSpace(commandLine)) return AgentKind.None;

        var tokens = Tokenise(commandLine);

        // `gh copilot …`. The subcommand has to be the first thing that is not a
        // flag, so `gh pr list` and `gh --help` are not mistaken for it.
        if (string.Equals(stem, "gh", StringComparison.Ordinal))
        {
            return FirstNonFlag(tokens) is "copilot" ? AgentKind.CopilotCli : AgentKind.None;
        }

        var isInterpreter = false;
        foreach (var name in Interpreters)
        {
            if (!string.Equals(stem, name, StringComparison.Ordinal)) continue;
            isInterpreter = true;
            break;
        }

        if (!isInterpreter) return AgentKind.None;

        return FromInterpreterArguments(tokens);
    }

    /// <summary>
    /// What a known interpreter has been asked to run, by package path or by
    /// <c>-m</c> module. The first token is skipped: it is the interpreter itself,
    /// and its own path is not evidence about its payload.
    /// </summary>
    private static AgentKind FromInterpreterArguments(List<string> tokens)
    {
        for (var i = 1; i < tokens.Count; i++)
        {
            var token = tokens[i];

            if (string.Equals(token, "-m", StringComparison.Ordinal) && i + 1 < tokens.Count)
            {
                var module = tokens[i + 1].ToLowerInvariant();
                foreach (var (name, kind) in Modules)
                {
                    if (string.Equals(module, name, StringComparison.Ordinal)) return kind;
                }

                continue;
            }

            var found = FromPath(token);
            if (found != AgentKind.None) return found;
        }

        return AgentKind.None;
    }

    /// <summary>
    /// A path broken into segments and matched against the package table.
    ///
    /// Segments, and adjacent ones, because that is the difference between
    /// recognising an installed package and recognising a word. <c>claude-code</c>
    /// on its own appears in plenty of folder names that have nothing to do with
    /// the package; <c>@anthropic-ai</c> immediately followed by <c>claude-code</c>
    /// is what npm actually lays down on disk.
    /// </summary>
    private static AgentKind FromPath(string token)
    {
        if (token.Length == 0 || token[0] == '-') return AgentKind.None;

        var segments = token.ToLowerInvariant().Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2) return AgentKind.None;

        for (var i = 0; i + 1 < segments.Length; i++)
        {
            foreach (var (first, second, kind) in Packages)
            {
                if (kind == AgentKind.None) continue;
                if (!string.Equals(segments[i], first, StringComparison.Ordinal)) continue;
                if (!string.Equals(segments[i + 1], second, StringComparison.Ordinal)) continue;

                return kind;
            }
        }

        return AgentKind.None;
    }

    private static string? FirstNonFlag(List<string> tokens)
    {
        for (var i = 1; i < tokens.Count; i++)
        {
            if (tokens[i].Length == 0 || tokens[i][0] == '-') continue;
            return tokens[i].ToLowerInvariant();
        }

        return null;
    }

    /// <summary>The file name without its extension, lowercased.</summary>
    private static string Stem(string path)
    {
        try
        {
            // The path can be a quoted first token, so the quotes come off first.
            var trimmed = path.Trim().Trim('"');
            return Path.GetFileNameWithoutExtension(trimmed).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            // A path with characters Path refuses. Not an agent, and not worth
            // throwing over.
            return string.Empty;
        }
    }

    /// <summary>
    /// Splits a command line on spaces, keeping quoted runs together, which is
    /// what makes <c>"C:\Program Files\nodejs\node.exe"</c> one token.
    ///
    /// Not a full implementation of the Windows rules — backslash-escaped quotes
    /// are not unwound — and it does not need to be. It is used to find a path
    /// among the arguments and for nothing else, and the result is thrown away
    /// before this method's caller returns.
    /// </summary>
    internal static List<string> Tokenise(string commandLine)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        foreach (var c in commandLine)
        {
            if (c == '"') { inQuotes = !inQuotes; continue; }

            if (!inQuotes && char.IsWhiteSpace(c))
            {
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }

    /// <summary>What to call an agent on screen.</summary>
    internal static string DisplayName(AgentKind kind) => kind switch
    {
        AgentKind.ClaudeCode => "Claude Code",
        AgentKind.Codex => "Codex",
        AgentKind.CopilotCli => "Copilot CLI",
        AgentKind.Aider => "Aider",
        AgentKind.GeminiCli => "Gemini CLI",
        AgentKind.CursorAgent => "Cursor Agent",
        AgentKind.OpenCode => "OpenCode",
        _ => "Not an agent",
    };

    /// <summary>A Segoe Fluent Icons glyph per agent, for the list.</summary>
    internal static string Glyph(AgentKind kind) => kind switch
    {
        AgentKind.None => "\uE783",
        _ => "\uE756",
    };
}
