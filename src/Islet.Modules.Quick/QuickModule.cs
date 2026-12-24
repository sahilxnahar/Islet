// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Quick;

/// <summary>
/// A panel of the system settings Windows buries, plus a port manager.
///
/// On by default: opening it changes nothing, and a panel you have to switch on
/// before you can find it is a panel nobody finds.
/// </summary>
public sealed partial class QuickModule : IModule
{
    private QuickWindow? _window;
    private bool _running;

    public string Id => "quick-panel";

    public string Name => "Quick panel";

    public string Description =>
        "Dark mode, desktop icons, hidden files, keep awake, Recycle Bin — and what is listening on which port.";

    // Nothing happens until its window is opened from the tray.
    public bool EnabledByDefault => true;

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    public void Start() => _running = true;

    public void Stop()
    {
        // Any keep-awake hold is Islet's, not the user's: leaving the machine
        // unable to sleep after the app has gone would be a genuine fault.
        KeepAwake.Off();

        _running = false;
        _window?.Close();
        _window = null;
    }

    public void Toggle()
    {
        if (!_running) return;

        // Built on first use, not at startup: the panel is a few hundred controls
        // that most sessions never summon.
        _window ??= new QuickWindow();

        if (_window.IsVisible)
        {
            _window.Hide();
            return;
        }

        _window.ShowNearTray();
    }
}
