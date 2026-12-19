// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// Two things Windows will not do: invert the wheel on a mouse without inverting
/// the trackpad as well, and switch the keyboard off for a minute so the screen
/// can be wiped.
///
/// <para><b>Scroll inversion.</b> Windows has one switch, <c>FlipFlopWheel</c>, a
/// registry value per device that needs administrator rights and a re-enumeration
/// of the device to take effect. People who want macOS-style scrolling on a wheel
/// and ordinary scrolling on a trackpad cannot have it. This does it with a
/// low-level mouse hook and raw input, which needs neither rights nor a driver.
/// <see cref="ScrollInverter"/> and <see cref="WheelClassifier"/> are where the
/// work is.</para>
///
/// <para><b>Cleaning mode.</b> Swallows every key and every click for a set number
/// of seconds behind a full-screen countdown. <see cref="InputLock"/> explains the
/// four independent ways out, which matter more than the feature does.</para>
///
/// Nothing is installed until <see cref="Start"/>, and <see cref="Stop"/> leaves
/// nothing behind but a settings file.
/// </summary>
public sealed class InputModule : IModule, IConfigurableModule, IDisposable
{
    private InputOptions _options = new();
    private WheelClassifier? _classifier;
    private RawInputWatcher? _watcher;
    private ScrollInverter? _inverter;
    private InputLock? _lock;
    private bool _running;

    public string Id => "input";

    public string Name => "Mouse and keyboard";

    public string Description =>
        "Reverse the scroll direction on a mouse wheel without touching the trackpad, " +
        "and lock input for a moment so you can wipe the screen.";

    /// <summary>
    /// Off until asked for. It installs system-wide hooks and changes which way
    /// the screen moves when you scroll; neither is something to do to somebody on
    /// a first run.
    /// </summary>
    public bool EnabledByDefault => false;

    internal InputOptions Options => _options;

    internal ScrollInverter? Inverter => _inverter;

    internal RawInputWatcher? Watcher => _watcher;

    /// <summary>True while cleaning mode is holding input.</summary>
    public bool IsCleaning => _lock?.IsLocked == true;

    public void Start()
    {
        if (_running) return;
        _running = true;

        _options = InputOptions.Load();

        _classifier = new WheelClassifier();
        _watcher = new RawInputWatcher(_classifier);
        _inverter = new ScrollInverter(_classifier, _watcher);

        ApplyToInverter();

        // Raw input first: the classifier wants device evidence waiting for the
        // very first scroll, not arriving a moment after it.
        _watcher.Start();

        if (_options.WantsScrollHook) StartInverter();

        var devices = _watcher.Devices.Count;
        Log.Write($"input: started, {devices} pointing device(s) seen, " +
                  $"scroll inversion {(_inverter.IsRunning ? "on" : "off")}");
    }

    public void Stop()
    {
        _running = false;

        // Order matters, and the lock comes first by a long way: everything else
        // here is tidying up, and that one is somebody's keyboard.
        if (_lock is not null)
        {
            _lock.Cancel();
            _lock.Dispose();
            _lock = null;
        }

        _inverter?.Dispose();
        _inverter = null;

        _watcher?.Dispose();
        _watcher = null;

        _classifier = null;
    }

    /// <summary>
    /// Stopping already releases everything; this exists for the sake of the rule
    /// rather than as a second path. The host switches modules off with
    /// <see cref="Stop"/>, never by disposing them.
    /// </summary>
    public void Dispose() => Stop();

    public object CreateSettingsView()
    {
        // The page can be opened before the module has ever run, so load the
        // settings without starting anything that watches input.
        if (!_running) _options = InputOptions.Load();
        return new InputSettingsView(this);
    }

    // ---- scroll ---------------------------------------------------------

    private void StartInverter()
    {
        if (_inverter is null || _inverter.IsRunning) return;

        try
        {
            _inverter.Start();
        }
        catch (InvalidOperationException ex)
        {
            // A module whose hook will not install should say so and go on being a
            // module, not take the host down.
            Log.Write($"input: {ex.Message}");
        }
    }

    private void ApplyToInverter()
    {
        if (_inverter is null) return;

        _inverter.InvertWheel = _options.InvertWheel;
        _inverter.InvertTouchpad = _options.InvertTouchpad;
        _inverter.InvertHorizontal = _options.InvertHorizontal;
        _inverter.InvertUnknown = _options.InvertUnknown;
        _inverter.ProcessInjected = _options.ProcessInjected;
    }

    /// <summary>
    /// Takes new settings while running. Called by the settings page after a save,
    /// so a change applies without stopping the module.
    /// </summary>
    internal void ApplyOptions(InputOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _options.Save();

        ApplyToInverter();

        if (!_running) return;

        if (_options.WantsScrollHook) StartInverter();
        else _inverter?.Stop();
    }

    // ---- cleaning -------------------------------------------------------

    /// <summary>
    /// Locks input and shows the countdown. Does not return until input is back,
    /// which is deliberate — see <see cref="InputLock"/>.
    ///
    /// Must be called on the UI thread: it needs a message pump, because a
    /// low-level hook whose thread stops pumping is taken out by Windows.
    /// </summary>
    public void StartCleaning() => StartCleaning(_options.CleaningSeconds);

    internal LockOutcome StartCleaning(int seconds)
    {
        if (!_running || _lock is not null) return LockOutcome.NotStarted;

        var input = new InputLock();
        var overlay = new CleaningOverlay();
        _lock = input;

        try
        {
            // Built here and nowhere else: a module nobody has asked to clean
            // anything should not be carrying a window per screen.
            overlay.Show(Countdown.Clamp(seconds));

            var progress = 0;
            input.EscapeProgress += (_, value) => progress = value;
            input.Tick += (_, countdown) => overlay.Update(countdown, Environment.TickCount64, progress);

            var outcome = input.Run(seconds);
            Log.Write($"input: cleaning mode ended ({outcome})");
            return outcome;
        }
        finally
        {
            // Both unconditional. The lock gives input back in its own finally as
            // well, so this is the second of two; the overlay has only this one,
            // and a panel left over a working machine looks exactly like a frozen
            // one.
            overlay.Dispose();
            input.Dispose();
            _lock = null;
        }
    }
}
