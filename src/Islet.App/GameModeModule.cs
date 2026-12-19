// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.App;

/// <summary>
/// Game mode as a module, so the tray menu's tick is the switch: on enters it, off
/// puts everything back.
/// </summary>
public sealed class GameModeModule(Settings settings) : IModule, IConfigurableModule
{
    private readonly Settings _settings = settings;

    public string Id => "game-mode";

    public string Name => "Game mode";

    public string Description =>
        "High performance power plan, notification banners off, and optionally closes " +
        "apps you have chosen. Switching it off puts all of it back.";

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    /// <summary>
    /// Off until asked for. This one changes the power plan and silences
    /// notifications; doing that to someone who has just opened the app for the
    /// first time would be indefensible.
    /// </summary>
    public bool EnabledByDefault => false;

    public object CreateSettingsView() => new GameModeSettingsView(_settings);

    public void Start()
    {
        GameMode.Enter(new GameModeOptions
        {
            HighPerformancePower = _settings.GameModeHighPerformance,
            SilenceNotifications = _settings.GameModeSilenceNotifications,
            AppsToClose = _settings.GameModeAppsToClose,
        });
    }

    public void Stop() => GameMode.Leave();
}
