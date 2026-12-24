// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using Islet.Core;

namespace Islet.Modules.Mixer;

/// <summary>
/// The per-app volume mixer.
///
/// On by default: it changes nothing about the machine until you move a slider,
/// and a mixer you have to switch on first is a mixer nobody finds.
/// </summary>
public sealed partial class MixerModule : IModule
{
    private MixerWindow? _window;
    private bool _running;

    public string Id => "mixer";

    public string Name => "Volume mixer";

    public string Description =>
        "Per-app volume and mute, from the tray. Windows caps this at 100%.";

    // Nothing happens until its window is opened from the tray.
    public bool EnabledByDefault => true;

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    public void Start() => _running = true;

    public void Stop()
    {
        _running = false;

        if (_window is null) return;

        _window.Close();
        _window = null;
    }

    /// <summary>Shows the mixer, or hides it if it is already up.</summary>
    public void Toggle()
    {
        if (!_running) return;

        // Built on first use. The window was once made at startup to save a few
        // tens of milliseconds on the first open; it cost around 25 MB for every
        // session that never opened the mixer at all, which is most of them.
        _window ??= new MixerWindow();

        if (_window.IsVisible)
        {
            _window.Hide();
            return;
        }

        _window.ShowNearTray();
    }
}
