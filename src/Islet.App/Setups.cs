// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.App;

/// <summary>A set of modules worth having together.</summary>
/// <param name="Name">As it is shown, in the language Islet speaks. It is never looked up or written down.</param>
/// <param name="For">Who it suits, in a sentence.</param>
/// <param name="ModuleIds">What it switches on. It never switches anything off.</param>
internal sealed record Setup(string Name, string For, IReadOnlyList<string> ModuleIds);

/// <summary>
/// The one-click setups, and what each of them would do here.
///
/// None of them contains anything that downloads, that uses the microphone or the camera,
/// that needs administrator, or that changes how the keyboard and mouse behave. Those are
/// in <see cref="Deliberate"/> with the reason, and a check compares the two, so that a
/// module cannot be added to a setup without somebody taking it out of there first.
/// </summary>
internal static class Setups
{
    /// <summary>Made the first time somebody looks, which is after Islet knows its language.</summary>
    internal static IReadOnlyList<Setup> All => _all ??=
    [
        new(Tr("Essentials"), Tr("The parts most people use every day."),
            ["dynamic-island", "quick-panel", "mixer", "palette", "clipboard", "timers"]),

        new(Tr("Windows and layouts"), Tr("For somebody who works with many windows at once."),
            ["snap", "layouts", "desk"]),

        new(Tr("Focus"), Tr("Blocks of work with breaks, and somewhere to put things down meanwhile."),
            ["dynamic-island", "pomodoro", "timers", "shelf"]),

        new(Tr("Battery and quiet"), Tr("Saves power away from the plug, and says so when something is wrong."),
            ["power", "alerts", "bluetooth", "display"]),

        new(Tr("Everything on screen"), Tr("The bar, the island and every panel that opens from them."),
            ["dynamic-island", "menu-bar", "quick-panel", "mixer", "palette", "tray-tidy", "watch"]),
    ];

    private static IReadOnlyList<Setup>? _all;

    /// <summary>Modules that stay a choice of their own, and why.</summary>
    // Not translated: it is read by whoever changes this file, and by a check.
    internal static IReadOnlyDictionary<string, string> Deliberate { get; } = new Dictionary<string, string>
    {
        ["dictation"] = "it opens the microphone, and downloads a speech engine",
        ["camera"] = "it opens the camera",
        ["audio"] = "it mutes microphones and changes which device plays",
        ["capture"] = "a recording can include the microphone",
        ["input"] = "it changes how the mouse and keyboard behave",
        ["text-replace"] = "it changes what is typed",
        ["text-tools"] = "it reads what is selected in other programs, and changes it",
        ["radial"] = "it takes over a held key",
        ["automations"] = "it does things nobody pressed a button for",
        ["folder-rules"] = "it moves files nobody is holding",
        ["preview"] = "it listens for the space bar, and other programs may answer it as well",
        ["presenter"] = "it is for somebody who is showing something to others",
        ["eye-breaks"] = "it interrupts, and Focus has breaks already",
        ["planner"] = "Windows has sticky notes, and most people a to-do list somewhere",
        ["focus-guard"] = "it interrupts, and does nothing until somebody has chosen the apps",
        ["upkeep"] = "it deletes files, and installs and updates apps",
        ["storage"] = "it can move files away, and is something to open now and then",
        ["network"] = "its speed test downloads",
        ["usage"] = "it keeps a record of what somebody does",
        ["game-mode"] = "it can close apps, and is something to turn on for a while",
    };

    /// <summary>What a setup would switch on, and what of it is on already.</summary>
    internal static SetupPlan Plan(Setup setup, Settings settings, IReadOnlyList<IModule> modules)
    {
        var plan = new SetupPlan(setup, [], [], []);
        foreach (var id in setup.ModuleIds)
        {
            // A module that has been taken out of Islet is no reason for a setup to fail.
            if (modules.FirstOrDefault(m => m.Id == id) is not { } module) continue;

            if (!module.IsAvailable) plan.CannotRun.Add(module);
            else if (settings.IsModuleEnabled(module)) plan.AlreadyOn.Add(module);
            else plan.WillSwitchOn.Add(module);
        }

        return plan;
    }

    /// <summary>
    /// The last setup that was used, for as long as Islet runs. Here and not on the page,
    /// so that it can still be undone after the window has been closed, and so that the one
    /// chosen in the welcome window can be undone too.
    /// </summary>
    internal static SetupRun? Last { get; set; }
}

internal sealed record SetupPlan(Setup Setup, List<IModule> WillSwitchOn, List<IModule> AlreadyOn, List<IModule> CannotRun)
{
    internal static string Names(IEnumerable<IModule> modules) => string.Join(", ", modules.Select(m => m.Name));
}

/// <summary>One use of a setup: what it switched on, and how to put that back.</summary>
internal sealed class SetupRun
{
    private readonly Settings _settings;

    /// <summary>Each module it switched on, with what the settings said about it before, which may be nothing.</summary>
    private readonly List<(IModule Module, bool? Before)> _switched = [];

    internal SetupRun(SetupPlan plan, Settings settings)
    {
        Setup = plan.Setup;
        _settings = settings;

        foreach (var module in plan.WillSwitchOn)
        {
            _switched.Add((module, settings.Modules.TryGetValue(module.Id, out var before) ? before : null));
            settings.SetModuleEnabled(module.Id, true);
        }

        settings.Save();
        Setups.Last = this;
    }

    internal Setup Setup { get; }

    internal IEnumerable<IModule> Modules => _switched.Select(s => s.Module);

    /// <summary>
    /// Starts them, one each time the caller comes back for the next, so that a window can
    /// draw in between. Six at once would hold it still for most of a second.
    /// </summary>
    internal IEnumerable<IModule> Start(ModuleHost host)
    {
        foreach (var (module, _) in _switched)
        {
            host.Start(module);
            yield return module;
        }
    }

    /// <summary>
    /// Switches off what this switched on, and nothing else. One that somebody has since
    /// switched off themselves is off already.
    /// </summary>
    internal void Undo(ModuleHost host)
    {
        foreach (var (module, before) in _switched)
        {
            host.Stop(module);
            if (before is { } was) _settings.SetModuleEnabled(module.Id, was);
            else _settings.Modules.Remove(module.Id);
        }

        _settings.Save();
        if (ReferenceEquals(Setups.Last, this)) Setups.Last = null;
    }
}
