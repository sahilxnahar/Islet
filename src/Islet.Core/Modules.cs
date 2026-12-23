// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>
/// What every feature in the suite implements.
///
/// Modules live in ONE process, not one process each. That is the whole memory
/// strategy: PowerToys runs a process per module and ends up in the hundreds of
/// megabytes, which is exactly the outcome this project exists to avoid. The cost
/// of sharing a process is that a module which throws can take the host down with
/// it, so <see cref="ModuleHost"/> isolates every call it makes into one.
/// </summary>
public interface IModule
{
    /// <summary>Stable identifier. Used as a settings key, so never change it.</summary>
    string Id { get; }

    /// <summary>Shown in the settings list.</summary>
    string Name { get; }

    /// <summary>One line, plain language, no jargon.</summary>
    string Description { get; }

    /// <summary>
    /// False when the machine cannot run this module at all — a feature needing
    /// Windows 11 rounded corners on a Windows 10 box, say. An unavailable module is
    /// shown greyed with <see cref="UnavailableReason"/> rather than hidden, because
    /// silently missing features look like bugs.
    /// </summary>
    bool IsAvailable => true;

    string? UnavailableReason => null;

    /// <summary>
    /// Whether this module runs on a fresh install, before anyone has chosen
    /// anything. True for a module that only shows you something. False for any
    /// module that changes how the machine behaves: a first run must not silently
    /// swap your power plan, mute your notifications or move your windows about.
    /// </summary>
    /// <remarks>
    /// There is deliberately no default. Five modules once ran on a fresh install
    /// only because nobody had said either way; leaving it out no longer compiles.
    /// </remarks>
    bool EnabledByDefault { get; }

    /// <summary>
    /// Switch the module on. Called on the UI thread. Nothing expensive should happen
    /// before this: a module the user has not enabled must cost nothing but the few
    /// bytes of its own instance.
    /// </summary>
    void Start();

    /// <summary>Switch it off and release everything it holds.</summary>
    void Stop();
}

/// <summary>A module that contributes a page to the settings window.</summary>
public interface IConfigurableModule : IModule
{
    object CreateSettingsView();
}

public enum ModuleState
{
    Stopped = 0,
    Running = 1,
    /// <summary>Start() threw. The module is off and the host has logged why.</summary>
    Failed = 2,
    Unavailable = 3,
}

/// <summary>
/// A module with a working surface — something you use, not just switch on.
///
/// Separate from <see cref="IConfigurableModule"/> because the two answer different
/// questions. A clipboard history has a settings page (how many entries to keep) and
/// a workspace (the entries themselves), and the app window needs to show them in
/// different places: tools near the top, where you reach for them, and settings with
/// the other settings.
/// </summary>
public interface IWorkspaceModule : IModule
{
    /// <summary>A Segoe Fluent Icons glyph for the sidebar.</summary>
    string Glyph { get; }

    /// <summary>The view to host in the app window. Built once, then kept.</summary>
    object CreateWorkspaceView();
}

/// <summary>
/// A view holding work that would be lost if it were thrown away — a conversion
/// running, edits not yet saved.
///
/// The app window drops the views of pages you are not looking at when it closes,
/// because keeping fifteen visual trees alive for a window that spends most of its
/// life hidden was costing around 45 MB. A view that implements this can say no.
/// </summary>
public interface IRetainsWork
{
    /// <summary>True while throwing this view away would lose something.</summary>
    bool IsHoldingWork { get; }
}
