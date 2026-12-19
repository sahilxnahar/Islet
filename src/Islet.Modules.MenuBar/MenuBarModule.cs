// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.MenuBar;

/// <summary>
/// A strip across the top of the screen with the time and the machine's vitals,
/// in the spirit of the macOS menu bar.
/// </summary>
public sealed class MenuBarModule : IModule, IConfigurableModule
{
    private readonly Settings _settings;
    private MenuBarWindow? _window;

    public MenuBarModule(Settings settings) =>
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public string Id => "menu-bar";

    public string Name => "Menu bar";

    public string Description =>
        "A strip across the top of the screen with the clock, CPU, memory and battery. " +
        "Reserves its own space, so maximised windows stop below it.";

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    /// <summary>
    /// Off until asked for. Reserving a strip at the top of the screen moves every
    /// window the user already has open, which is not something to do uninvited.
    /// </summary>
    public bool EnabledByDefault => false;

    public void Start()
    {
        if (_window is not null) return;

        _window = new MenuBarWindow(_settings);
        _window.Show();
    }

    /// <summary>Picks up a changed tick rate without restarting the module.</summary>
    public object CreateSettingsView() => new MenuBarSettingsView(_settings, ApplySettings);

    public void ApplySettings() => _window?.ApplySettings();

    public void Stop()
    {
        // Close() runs the Closing handler, which hands the reserved strip back to
        // Windows. Skipping it would leave a dead band at the top of the screen.
        _window?.Close();
        _window = null;
    }
}
