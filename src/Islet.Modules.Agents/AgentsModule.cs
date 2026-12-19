// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Agents;

/// <summary>
/// What the AI coding agents on this machine are doing, without hunting for their
/// windows.
///
/// Claude Code, Codex, Copilot CLI, Aider and the rest run as long-lived console
/// processes. Several at once is normal, they end up behind whatever you are
/// actually looking at, and there is no way to glance at them: you alt-tab through
/// terminals until you find the one that is waiting for you. This is one page that
/// says which agents are running, where each was started, how long it has been
/// there, what it is using, and whether anything is happening.
///
/// It reads a process list and nothing else. No transcript, no log, no arguments
/// beyond identifying which program it is and which folder it is in — see
/// <see cref="AgentClassifier"/> for why the command line is read and immediately
/// dropped, and <see cref="AgentProcess"/> for what is kept.
///
/// On by default, because on its own it changes nothing: it looks, and it looks
/// only while you are on the page.
/// </summary>
public sealed class AgentsModule : IModule, IWorkspaceModule
{
    private bool _running;

    public string Id => "agents";

    public string Name => "Coding agents";

    public string Description =>
        "Which AI coding agents are running, where each one was started, and whether it " +
        "is busy or waiting for you.";

    /// <summary>A Segoe Fluent Icons glyph for the sidebar — a command prompt.</summary>
    public string Glyph => "\uE756";

    /// <summary>
    /// On a fresh install. It reads the process list and changes nothing about how
    /// the machine behaves, and it does not even read that until the page is open.
    /// </summary>
    public bool EnabledByDefault => true;

    public void Start()
    {
        if (_running) return;
        _running = true;

        // Nothing to set up. The scan belongs to the view and runs only while the
        // view is on screen, which is the rule the rest of the app's pages follow:
        // a page nobody is looking at should cost nothing.
        Log.Write("agents: ready");
    }

    public void Stop() => _running = false;

    public object CreateWorkspaceView() => new AgentsView();
}
