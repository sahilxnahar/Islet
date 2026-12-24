// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// Small things about the desktop itself, each with its own switch and each off until
/// somebody switches it on. With all of them off this reads one small file and holds
/// nothing: no window, no hook, no timer and no thread.
/// </summary>
public sealed class DeskModule : IModule, IConfigurableModule
{
    private DeskOptions _options = new();
    private HotCorners? _corners;
    private bool _running;

    public string Id => "desk";

    public string Name => "Desk";

    public string Description =>
        "Push the pointer into a corner of the screen to do something: show the desktop, lock, or open task view.";

    /// <summary>
    /// On, because the module being on changes nothing. Every feature in it has a switch
    /// of its own and every one of those starts off; a second switch in front of them
    /// would only be something to forget.
    /// </summary>
    public bool EnabledByDefault => true;

    internal DeskOptions Options => _options;

    internal HotCorners? Corners => _corners;

    /// <summary>What a corner does. Replaced by the harness, which must not lock the machine.</summary>
    internal Action<CornerAction> RunAction { get; init; } = DeskActions.Run;

    public void Start()
    {
        if (_running) return;
        _running = true;

        _options = DeskOptions.Load();
        Apply();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        _corners?.Dispose();
        _corners = null;
    }

    public object CreateSettingsView()
    {
        // The page can be opened before the module has ever run.
        if (!_running) _options = DeskOptions.Load();
        return new DeskSettingsView(this);
    }

    /// <summary>Called by the settings page whenever anything on it changes.</summary>
    internal void Save()
    {
        _options.Save();
        if (_running) Apply();
    }

    private void Apply()
    {
        if (_options.HotCorners)
        {
            _corners ??= new HotCorners(_options, RunAction);
            _corners.Apply();
            return;
        }

        _corners?.Dispose();
        _corners = null;
    }
}
