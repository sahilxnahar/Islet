// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// The pointer and keyboard behaviour Windows either has not got or has buried,
/// in one module. Everything here is independently switchable and every one of it
/// is off until somebody asks, because a mouse that behaves differently after an
/// update is indistinguishable from a mouse that has broken.
///
/// <para><b>Scroll direction.</b> Windows has one switch, <c>FlipFlopWheel</c>, a
/// registry value per device that needs administrator rights and a re-enumeration
/// of the device to take effect. People who want macOS-style scrolling on a wheel
/// and ordinary scrolling on a trackpad cannot have it. This does it with a
/// low-level mouse hook and raw input, which needs neither rights nor a driver.
/// <see cref="MouseFilter"/> and <see cref="WheelClassifier"/> are where the work
/// is.</para>
///
/// <para><b>Scroll feel.</b> Linear scrolling, so one notch is one distance
/// however fast the wheel is spun; and smooth scrolling, which turns each notch
/// into a short glide. <see cref="ScrollShaper"/> has the arithmetic and
/// <see cref="MouseInjector"/> the clock.</para>
///
/// <para><b>Pointer.</b> Acceleration and focus-follows-mouse are system settings
/// rather than event streams, so they are set properly and put back on the way
/// out: <see cref="PointerSystemSettings"/>.</para>
///
/// <para><b>Buttons and keys.</b> The side buttons pointed at anything Islet can
/// already do; a filter for a worn mouse switch and a debounce for a failing key,
/// both with a visible count of what they have thrown away; and the Windows key,
/// tapped alone, opening the command palette without breaking a single one of its
/// combinations. <see cref="SuperKeyWatcher"/> explains how that last one is
/// possible at all.</para>
///
/// <para><b>Cleaning mode.</b> Swallows every key and every click for a set number
/// of seconds behind a full-screen countdown. <see cref="InputLock"/> explains the
/// four independent ways out, which matter more than the feature does.</para>
///
/// Nothing is installed until <see cref="Start"/>, and <see cref="Stop"/> leaves
/// nothing behind but a settings file — including every machine-wide setting it
/// changed.
/// </summary>
public sealed partial class InputModule : IModule, IConfigurableModule, IDisposable
{
    private InputOptions _options = new();
    private WheelClassifier? _classifier;
    private RawInputWatcher? _watcher;
    private MouseFilter? _mouse;
    private KeyboardFilter? _keyboard;
    private KeyInjector? _keys;
    private PointerSystemSettings? _pointer;
    private InputLock? _lock;
    private bool _running;

    public string Id => "input";

    public string Name => "Mouse and keyboard";

    public string Description =>
        "Reverse the scroll direction on a mouse wheel without touching the trackpad, " +
        "smooth and flatten scrolling, fix a worn mouse switch or a failing key, and " +
        "lock input for a moment so you can wipe the screen.";

    /// <summary>
    /// Off until asked for. It installs system-wide hooks and changes which way
    /// the screen moves when you scroll; neither is something to do to somebody on
    /// a first run.
    /// </summary>
    public bool EnabledByDefault => false;

    internal InputOptions Options => _options;

    internal MouseFilter? Mouse => _mouse;

    internal KeyboardFilter? Keyboard => _keyboard;

    internal PointerSystemSettings? Pointer => _pointer;

    internal RawInputWatcher? Watcher => _watcher;

    /// <summary>True while cleaning mode is holding input.</summary>
    public bool IsCleaning => _lock?.IsLocked == true;

    public void Start()
    {
        if (_running) return;
        _running = true;

        _options = InputOptions.Load();

        // Before anything else: a snapshot in the settings file is a machine-wide
        // setting Islet changed and never put back, which means the last run did
        // not get to Stop. Undo it, then start from the machine as it should be.
        RestoreOrphanedPointerSettings();

        _classifier = new WheelClassifier();
        _watcher = new RawInputWatcher(_classifier);
        _keys = new KeyInjector();
        _mouse = new MouseFilter(_classifier, _watcher) { Keys = _keys };
        _keyboard = new KeyboardFilter(_keys);
        _pointer = new PointerSystemSettings();

        ApplyToFilters();

        // Raw input first: the classifier wants device evidence waiting for the
        // very first scroll, not arriving a moment after it.
        _watcher.Start();

        ApplyHooks();
        ApplyPointerSettings();

        var devices = _watcher.Devices.Count;
        Log.Write($"input: started, {devices} pointing device(s) seen, " +
                  $"mouse hook {(_mouse.IsRunning ? "on" : "off")}, " +
                  $"keyboard hook {(_keyboard.IsRunning ? "on" : "off")}");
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

        // Second, and before the hooks, because this is the other thing that
        // outlives the process: a pointer setting Islet changed is still changed
        // until it is changed back.
        if (_pointer is not null)
        {
            _pointer.Restore();
            _pointer = null;
        }

        _options.PointerRestore = null;
        _options.Save();

        _keyboard?.Dispose();
        _keyboard = null;

        _mouse?.Dispose();
        _mouse = null;

        _keys?.Dispose();
        _keys = null;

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

    // ---- wiring ---------------------------------------------------------

    private void ApplyToFilters()
    {
        if (_mouse is not null)
        {
            _mouse.InvertWheel = _options.InvertWheel;
            _mouse.InvertTouchpad = _options.InvertTouchpad;
            _mouse.InvertHorizontal = _options.InvertHorizontal;
            _mouse.InvertUnknown = _options.InvertUnknown;
            _mouse.ProcessInjected = _options.ProcessInjected;

            _mouse.LinearScroll = _options.LinearScroll;
            _mouse.SmoothScroll = _options.SmoothScroll;
            _mouse.SmoothTouchpad = _options.SmoothTouchpad;
            _mouse.Exclusions.Text = _options.SmoothExclusions;
            _mouse.LeaveAlone.Text = _options.LeaveAlone;

            _mouse.Injector.TickMs = _options.SmoothTickMs;
            _mouse.Injector.NotchGapMs = _options.SmoothNotchGapMs;
            _mouse.Injector.DrainPercent = _options.SmoothDrainPercent;
            _mouse.Injector.FineSteps = _options.SmoothFineSteps;

            _mouse.FilterExtraClicks = _options.FilterExtraClicks;
            _mouse.Clicks.ThresholdMs = _options.ClickFilterMs;

            _mouse.MiddleClickFromModifier = _options.MiddleClickFromModifier;
            _mouse.MiddleClickModifier = _options.MiddleClickModifier;
            _mouse.SidewaysScroll = _options.SidewaysScroll;
            _mouse.SidewaysScrollModifier = _options.SidewaysScrollModifier;

            _mouse.X1Target = _options.X1Target;
            _mouse.X2Target = _options.X2Target;

            // Only wired while the super key is actually on: a hook that calls into
            // a watcher with nothing to say is a cost on every click for nothing.
            _mouse.OnButtonDown = _options.SuperKeyOpens && _keyboard is not null
                ? _keyboard.NoticeButtonDown
                : null;
        }

        if (_keyboard is null) return;

        _keyboard.Debounce = _options.DebounceKeys;
        _keyboard.Debouncer.ThresholdMs = _options.KeyDebounceMs;
        _keyboard.SuperKey = _options.SuperKeyOpens;
        _keyboard.SuperKeyTarget = _options.SuperKeyTarget;
        _keyboard.Super.TapMs = _options.SuperKeyTapMs;
        _keyboard.ProcessInjected = _options.ProcessInjected;
    }

    private void ApplyHooks()
    {
        if (_options.WantsMouseHook) StartHook(_mouse);
        else _mouse?.Stop();

        if (_options.WantsKeyboardHook) StartHook(_keyboard);
        else _keyboard?.Stop();
    }

    private static void StartHook(MouseFilter? filter)
    {
        if (filter is null || filter.IsRunning) return;

        try
        {
            filter.Start();
        }
        catch (InvalidOperationException ex)
        {
            // A module whose hook will not install should say so and go on being a
            // module, not take the host down.
            Log.Write($"input: {ex.Message}");
        }
    }

    private static void StartHook(KeyboardFilter? filter)
    {
        if (filter is null || filter.IsRunning) return;

        try
        {
            filter.Start();
        }
        catch (InvalidOperationException ex)
        {
            Log.Write($"input: {ex.Message}");
        }
    }

    // ---- pointer settings -----------------------------------------------

    private void ApplyPointerSettings()
    {
        if (_pointer is null) return;

        if (!_options.WantsPointerSettings)
        {
            // Nothing wanted. If something was set earlier in this session, put it
            // back; if nothing ever was, this does nothing at all.
            _pointer.Restore();
            _options.PointerRestore = null;
            _options.Save();
            return;
        }

        _pointer.Capture();

        _pointer.SetAcceleration(!_options.DisablePointerAcceleration);
        _pointer.SetFocusFollowsMouse(_options.FocusFollowsMouse,
            _options.FocusFollowsMouseDelayMs, _options.FocusFollowsMouseRaise);

        // Written down as well as held, so a crash in this session can be undone by
        // starting the module again rather than by signing out.
        if (_pointer.Original.Captured)
        {
            _options.PointerRestore = SavedPointerSettings.From(_pointer.Original);
            _options.Save();
        }
    }

    /// <summary>
    /// Puts back a setting a previous run changed and never restored. Only ever
    /// finds something after a crash — <see cref="Stop"/> clears the record — and
    /// does nothing at all in the ordinary case.
    /// </summary>
    private void RestoreOrphanedPointerSettings()
    {
        if (_options.PointerRestore is not { } saved) return;

        var restorer = new PointerSystemSettings();
        restorer.AdoptSnapshot(saved.ToSnapshot());
        restorer.Restore();

        _options.PointerRestore = null;
        _options.Save();
        Log.Write("input: put back pointer settings left over from an earlier run");
    }

    /// <summary>
    /// Takes new settings while running. Called by the settings page after a save,
    /// so a change applies without stopping the module.
    /// </summary>
    internal void ApplyOptions(InputOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _options.Save();

        ApplyToFilters();

        if (!_running) return;

        ApplyHooks();
        ApplyPointerSettings();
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
