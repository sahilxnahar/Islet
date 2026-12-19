using System.Windows;
using Islet.Core;

namespace Islet.Modules.Mixer;

/// <summary>
/// The per-app volume mixer.
///
/// On by default: it changes nothing about the machine until you move a slider,
/// and a mixer you have to switch on first is a mixer nobody finds.
/// </summary>
public sealed class MixerModule : IModule
{
    private MixerWindow? _window;

    public string Id => "mixer";

    public string Name => "Volume mixer";

    public string Description =>
        "Per-app volume and mute, from the tray. Windows caps this at 100%.";

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    public void Start()
    {
        // The window is built now but not shown: constructing it on first open
        // would put a visible pause between the click and anything appearing.
        _window = new MixerWindow();
    }

    public void Stop()
    {
        if (_window is null) return;

        _window.Close();
        _window = null;
    }

    /// <summary>Shows the mixer, or hides it if it is already up.</summary>
    public void Toggle()
    {
        if (_window is null) return;

        if (_window.IsVisible)
        {
            _window.Hide();
            return;
        }

        _window.ShowNearTray();
    }
}
