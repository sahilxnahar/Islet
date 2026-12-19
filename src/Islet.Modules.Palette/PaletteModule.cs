// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Palette;

/// <summary>
/// A search box for the machine: press the shortcut, type a few letters, press
/// Enter.
///
/// The commands are the ones that are otherwise buried — the Explorer toggles
/// four dialogs deep, "what has port 3000", keeping the laptop awake for a
/// download. Nothing here is a feature of its own: every command drives something
/// Islet.Core already does, which is the point. A palette is worth having because
/// it collects what exists, not because it adds anything.
/// </summary>
public sealed class PaletteModule : IModule, IConfigurableModule
{
    /// <summary>The name this module's shortcut is registered under.</summary>
    internal const string HotKeyId = "palette.open";

    private readonly PaletteSettings _settings;
    private PaletteWindow? _window;
    private bool _running;

    public PaletteModule() => _settings = PaletteSettings.Load();

    public string Id => "palette";

    public string Name => "Command palette";

    public string Description =>
        "A search box over everything, on a shortcut. Type a few letters to toggle hidden " +
        "files, find what is using a port, keep the PC awake, or jump into a settings page.";

    /// <summary>
    /// Off until asked for. It takes a global shortcut, and a shortcut taken on a
    /// first run is a shortcut stolen from whatever the user already had on it.
    /// </summary>
    public bool EnabledByDefault => false;

    /// <summary>
    /// How the last attempt at taking the shortcut went, for the settings page to
    /// show. A clash is not a failure to start — the module is still there, it just
    /// has no way in until the shortcut is changed.
    /// </summary>
    public HotKeyResult LastShortcutResult { get; private set; }

    public PaletteSettings Settings => _settings;

    public void Start()
    {
        if (_running) return;

        _running = true;

        ApplyShortcut();
    }

    public void Stop()
    {
        _running = false;
        HotKeys.Shared.Unregister(HotKeyId);

        // Close rather than hide: Stop means the module is giving everything back,
        // and a hidden window still keeps a handle and a render target alive.
        _window?.Close();
        _window = null;
    }

    /// <summary>
    /// Takes the shortcut named in settings, replacing whatever was held before.
    /// Safe to call while running — which is what the settings page does.
    /// </summary>
    public HotKeyResult ApplyShortcut()
    {
        if (!_running)
        {
            LastShortcutResult = new HotKeyResult(
                HotKeyOutcome.Refused, default, "The palette is not running.");
            return LastShortcutResult;
        }

        // The application dispatcher, not the window's: the window is built on first
        // use now, and the hot key has to be registrable before it exists.
        var dispatcher = System.Windows.Application.Current.Dispatcher;

        // The callback arrives on the hot key service's own thread unless a
        // synchronisation context was captured, and a window may only be touched
        // from the thread that made it. Going through the dispatcher by hand means
        // this is right however the module was started.
        LastShortcutResult = HotKeys.Shared.Register(
            HotKeyId,
            _settings.Shortcut,
            () => dispatcher.BeginInvoke(DispatcherPriority.Normal, Toggle));

        return LastShortcutResult;
    }

    /// <summary>Whether the palette is on screen right now.</summary>
    public bool IsOpen => _window?.IsOpen ?? false;

    /// <summary>Opens the palette, or closes it if it is already up.</summary>
    public void Toggle()
    {
        if (!_running) return;

        _window ??= new PaletteWindow(_settings);
        _window.Toggle();
    }

    public object CreateSettingsView() => new PaletteSettingsView(this);
}
