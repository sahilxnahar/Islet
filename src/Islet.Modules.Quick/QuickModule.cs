using Islet.Core;

namespace Islet.Modules.Quick;

/// <summary>
/// A panel of the system settings Windows buries, plus a port manager.
///
/// On by default: opening it changes nothing, and a panel you have to switch on
/// before you can find it is a panel nobody finds.
/// </summary>
public sealed class QuickModule : IModule
{
    private QuickWindow? _window;

    public string Id => "quick-panel";

    public string Name => "Quick panel";

    public string Description =>
        "Dark mode, desktop icons, hidden files, keep awake, Recycle Bin — and what is listening on which port.";

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    public void Start() => _window = new QuickWindow();

    public void Stop()
    {
        // Any keep-awake hold is Islet's, not the user's: leaving the machine
        // unable to sleep after the app has gone would be a genuine fault.
        KeepAwake.Off();

        _window?.Close();
        _window = null;
    }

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
