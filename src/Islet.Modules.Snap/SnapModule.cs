// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Snap;

/// <summary>
/// Window snapping: a shortcut puts the window in front into half the screen, a
/// corner, a third, or back where it was.
///
/// The module owns two things — a set of global shortcuts on a message-only
/// window, and a memory of where each window was before it was first snapped.
/// Nothing is installed until <see cref="Start"/>, and after <see cref="Stop"/>
/// the only thing left is the settings file.
/// </summary>
public sealed partial class SnapModule : IModule, IConfigurableModule, IDisposable
{
    private readonly WindowSnapper _snapper = new();

    private SnapOptions _options = new();
    private ShortcutHost? _shortcuts;
    private WindowFeatures? _windows;

    public string Id => "snap";

    public string Name => "Window snapping";

    public string Description =>
        "Hold Ctrl+Alt and press an arrow to put the window in front into half the screen, " +
        "or a numpad key for a corner. Ctrl+Alt+Backspace puts it back.";

    /// <summary>
    /// Off until asked for. This module claims shortcuts across the whole machine
    /// and moves windows about; a first run must do neither without being asked.
    /// </summary>
    public bool EnabledByDefault => false;

    /// <summary>Shortcuts another program already had. Shown on the settings page.</summary>
    internal IReadOnlyList<(SnapPosition Position, SnapShortcut Shortcut)> RejectedShortcuts =>
        _shortcuts?.Rejected ?? [];

    internal bool IsRunning => _shortcuts is not null;

    /// <summary>How many hot keys this instance holds. See ShortcutHost.RegisteredCount.</summary>
    internal int RegisteredShortcutCount => _shortcuts?.RegisteredCount ?? 0;

    /// <summary>
    /// The switcher, the tab strip, quit on close and close protection. Null until
    /// the module starts; every one of them is separately off until asked for.
    /// </summary>
    internal WindowFeatures? Windows => _windows;

    public void Start()
    {
        if (_shortcuts is not null) return;

        _options = SnapOptions.Load();

        // Registered on this thread, which is the UI thread: a hot key is owned by
        // the thread that claimed it, and that thread has to be the one pumping.
        _shortcuts = new ShortcutHost(OnShortcut);
        _shortcuts.Start(_options);

        // The four window features claim their shortcuts through the shared
        // registry instead, so they appear on the Shortcuts page. None of them has
        // a shortcut out of the box.
        _windows = new WindowFeatures(_options);
        _windows.Start();
    }

    public void Stop()
    {
        _shortcuts?.Dispose();
        _shortcuts = null;

        _windows?.Dispose();
        _windows = null;

        // The remembered rectangles are only meaningful while the module is the
        // thing moving windows; keeping them across a stop would mean restoring a
        // window to where it sat before a session the user has since forgotten.
        _snapper.Forget();
    }

    /// <summary>
    /// Stopping already releases everything, so this exists for the sake of the
    /// rule rather than as a second code path: the host switches modules off with
    /// <see cref="Stop"/>, never by disposing them.
    /// </summary>
    public void Dispose() => Stop();

    public object CreateSettingsView() => new SnapSettingsView(_options, this);

    // ------------------------------------------------------------------

    /// <summary>
    /// Re-reads the options into the running module, re-claiming the shortcuts.
    /// Called by the settings page after a save, so a change takes effect without
    /// stopping the module.
    /// </summary>
    internal void ApplyOptions(SnapOptions options)
    {
        _options = options;
        _options.Save();

        _windows?.ApplyOptions(_options);

        if (_shortcuts is null) return;

        _shortcuts.Start(_options);
    }

    /// <summary>The options in force. For the settings page and the harness.</summary>
    internal SnapOptions Options => _options;

    /// <summary>
    /// Releases the shortcuts while the settings page is listening for one.
    ///
    /// Without this, pressing Ctrl+Alt+Left to record it never reaches the window:
    /// a registered hot key is consumed by Windows before any application sees the
    /// key, including the application that registered it.
    /// </summary>
    internal void SuspendShortcuts() => _shortcuts?.Stop();

    internal void ResumeShortcuts()
    {
        if (_shortcuts is null) return;
        _shortcuts.Start(_options);
    }

    private void OnShortcut(SnapPosition position)
    {
        if (!_options.Enabled) return;

        var outcome = _snapper.Snap(position, _options.Gap);
        WindowSnapper.Log(position, outcome);
    }

    /// <summary>Runs a position as though its shortcut had been pressed. For the harness.</summary>
    internal SnapOutcome SnapForegroundWindow(SnapPosition position) =>
        _snapper.Snap(position, _options.Gap);

    internal SnapOutcome SnapWindow(IntPtr hwnd, SnapPosition position) =>
        _snapper.Snap(hwnd, position, _options.Gap);

    internal SnapOutcome SnapWindow(IntPtr hwnd, SnapPosition position, int gap) =>
        _snapper.Snap(hwnd, position, gap);
}
