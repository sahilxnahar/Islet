// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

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
    private readonly Settings _settings;
    private IslandWindow? _window;

    public DynamicIslandModule(Settings settings) => _settings = settings;

    /// <summary>Hidden --expanded switch: opens the island without a mouse, for screenshots.</summary>
    public bool StartExpanded { get; init; }

    public string Id => "dynamic-island";

    public string Name => "Dynamic Island";

    public string Description =>
        "A small pill at the top of your screen showing the time and your battery. Point at it for more.";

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
    }

    public void Stop()
    {
        var window = _window;
        _window = null;
        window?.Close();
    }

    /// <summary>Re-reads the settings that affect placement and content, without a restart.</summary>
    public object CreateSettingsView() => new IslandSettingsView(_settings, ApplySettings);

    public void ApplySettings()
    {
        if (_window is null) return;

        // Anything structural — whether the meters exist at all — is simplest and
        // least bug-prone to handle by rebuilding the window rather than by mutating
        // a live visual tree.
        Stop();
        Start();
    }
}
