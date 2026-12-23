// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// A pill at the top of the screen that expands when you point at it.
///
/// This is the one feature on the list that Windows genuinely does not have in any
/// form, which is why it is first. It also needs no administrator rights, no kernel
/// driver and no hardware poking — unlike fan control, which needs all three.
/// </summary>
public sealed class DynamicIslandModule : IModule, IConfigurableModule
{
    /// <summary>
    /// The shortcut that gives the island to the keyboard.
    ///
    /// The island is the one thing in the suite with no keyboard route at all: it
    /// is reached by pointing at it, and someone who navigates by keyboard cannot
    /// point. Everything on it — the clock, the battery, the meters, the fans, the
    /// transport controls, a finished download — was unreachable without a mouse.
    ///
    /// A stable id, because it goes in the saved shortcuts file: renaming it would
    /// silently drop whatever somebody had bound to it.
    /// </summary>
    public const string FocusShortcutId = "island.focus";

    private readonly Settings _settings;
    private IslandWindow? _window;

    public DynamicIslandModule(Settings settings) => _settings = settings;

    /// <summary>Hidden --expanded switch: opens the island without a mouse, for screenshots.</summary>
    public bool StartExpanded { get; init; }

    public string Id => "dynamic-island";

    public string Name => "Dynamic Island";

    public string Description =>
        "A small pill at the top of your screen showing the time and your battery. Point at it for more.";

    // The island is what the app is named after, and it only shows things.
    public bool EnabledByDefault => true;

    public bool IsAvailable => WindowsVersion.IsSupported;

    public string? UnavailableReason => IsAvailable
        ? null
        : $"Needs Windows 10 version 1809 or newer. This is {WindowsVersion.Describe()}.";

    public void Start()
    {
        if (_window is not null) return;

        _window = new IslandWindow(_settings) { StartExpanded = StartExpanded };
        _window.Closed += (_, _) => _window = null;
        _window.Show();

        // Bound to nothing out of the box, like every other shortcut added since
        // the registry existed. A module that claims a combination on first run is
        // a module that breaks something the person already relies on; the
        // shortcuts page is where this gets a key.
        ShortcutRegistry.Shared.Add(
            new ShortcutAction(FocusShortcutId, "Tools", "Focus the Dynamic Island", default),
            OnFocusShortcut);
    }

    public void Stop()
    {
        ShortcutRegistry.Shared.Remove(FocusShortcutId);

        var window = _window;
        _window = null;
        window?.Close();
    }

    /// <summary>
    /// The shortcut's callback can arrive on the hot key service's own thread, and
    /// a window may only be touched from the thread that made it.
    /// </summary>
    private void OnFocusShortcut()
    {
        if (Application.Current?.Dispatcher is not { } dispatcher) return;

        dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => _window?.TakeKeyboard()));
    }

    public object CreateSettingsView() => new IslandSettingsView(_settings, ApplySettings, ApplyDisplaySettings);

    /// <summary>
    /// Rebuilds the island. For the two settings that are decided in its constructor
    /// and cannot be changed in place: auto-hide, which is a timer that either exists
    /// or does not, and the watchers, which hold a folder watch and a device poll.
    /// </summary>
    public void ApplySettings()
    {
        if (_window is null) return;

        Stop();
        Start();
    }

    /// <summary>
    /// Hands the island its settings again without closing it.
    ///
    /// Everything about what the island draws — which readouts, where it sits, what
    /// the media row shows, whether the focus timer appears — lands this way. The
    /// window stays, so a notice being read, a focus block counting down and whatever
    /// the Watch module has in the slot all survive somebody ticking a box, and the
    /// pill does not blink out and back for every change.
    /// </summary>
    public void ApplyDisplaySettings() => _window?.ApplyLive();
}
