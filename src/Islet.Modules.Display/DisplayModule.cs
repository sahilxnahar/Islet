// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Display;

/// <summary>
/// Per-display brightness.
///
/// Windows has a brightness slider, and it moves the built-in panel only. An
/// external monitor has to be adjusted with the buttons under its bezel, one
/// screen at a time, through an on-screen menu designed in about 2006. This
/// module puts every attached screen on one page.
///
/// It starts enabled, because on its own it changes nothing: it reads what each
/// screen is at and waits. Restoring brightness at sign-in is the part that acts
/// without being asked, and that is off until somebody switches it on.
/// </summary>
public sealed partial class DisplayModule : IModule, IConfigurableModule, IDisposable
{
    private readonly Dictionary<string, DimOverlay> _overlays = [];
    private DisplayOptions _options = new();
    private bool _running;

    public string Id => "display";

    public string Name => "Display brightness";

    public string Description =>
        "One slider per screen, including the external monitors Windows cannot reach.";

    public bool EnabledByDefault => true;

    public void Start()
    {
        if (_running) return;
        _running = true;

        _options = DisplayOptions.Load();

        var screens = Screens.All();

        // Asking a monitor whether it can be dimmed takes from 50 ms to a second, and
        // the answer here is only for the log. It used to hold up everything that
        // starts after this module.
        _ = Task.Run(() =>
        {
            try
            {
                var adjustable = screens.Count(s => Brightness.Describe(s).IsAdjustable);
                Log.Write($"display: {screens.Count} screen(s), {adjustable} adjustable");
            }
            catch (Exception ex)
            {
                Log.Write($"display: could not ask the screens about brightness: {ex.Message}");
            }
        });

        if (_options.RestoreOnStart) Restore(screens);
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        ClearDimming();
    }

    public object CreateSettingsView() => new DisplaySettingsView(this);

    // ---- what the settings page drives ----

    internal DisplayOptions Options => _options;

    internal static IReadOnlyList<ScreenInfo> Screens_All() => Screens.All();

    /// <summary>Sets a screen's hardware brightness and remembers it.</summary>
    internal bool SetBrightness(ScreenInfo screen, int percent)
    {
        ArgumentNullException.ThrowIfNull(screen);

        var ok = Brightness.Write(screen, percent);
        if (!ok) return false;

        var setting = _options.For(screen.Id);
        setting.Label = screen.Label;
        setting.Brightness = percent;
        _options.Save();
        return true;
    }

    /// <summary>Sets the software sheet over a screen, and remembers it.</summary>
    internal void SetDim(ScreenInfo screen, double amount)
    {
        ArgumentNullException.ThrowIfNull(screen);

        amount = Math.Clamp(amount, 0, DimOverlay.MaximumDim);

        if (amount <= 0.001)
        {
            if (_overlays.Remove(screen.Id, out var gone)) gone.Dispose();
        }
        else
        {
            if (!_overlays.TryGetValue(screen.Id, out var overlay))
            {
                // Built on first use, not at startup: a person who never dims pays
                // nothing, and a layered topmost window is not free.
                overlay = new DimOverlay(screen);
                _overlays[screen.Id] = overlay;
            }

            overlay.Cover(screen);
            overlay.SetDim(amount);
        }

        var setting = _options.For(screen.Id);
        setting.Label = screen.Label;
        setting.Dim = amount;
        _options.Save();
    }

    /// <summary>
    /// Takes every sheet away. Called when the module stops and when the app quits,
    /// unconditionally — a dimming layer that outlives its owner would leave the
    /// desktop darkened with nothing left to undo it.
    /// </summary>
    internal void ClearDimming()
    {
        foreach (var overlay in _overlays.Values) overlay.Dispose();
        _overlays.Clear();
    }

    private void Restore(IReadOnlyList<ScreenInfo> screens)
    {
        foreach (var screen in screens)
        {
            if (!_options.Screens.TryGetValue(screen.Id, out var setting)) continue;

            if (setting.Brightness is { } level) Brightness.Write(screen, level);
            if (setting.Dim > 0.001) SetDim(screen, setting.Dim);
        }
    }

    public void Dispose()
    {
        ClearDimming();
        GC.SuppressFinalize(this);
    }
}
