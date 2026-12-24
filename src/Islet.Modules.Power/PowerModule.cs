// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Islet.Core;

namespace Islet.Modules.Power;

/// <summary>
/// What the laptop does when it is unplugged, and which theme Windows wears at what time of
/// day. Two parts with a switch each, both off until somebody switches them on.
///
/// With both off it holds nothing. Battery mode adds one registration with Windows, and a
/// timer for three seconds after a cable moves. The theme adds one Windows timer, set for
/// the next change.
/// </summary>
public sealed partial class PowerModule : IModule, IConfigurableModule, IDisposable
{
    internal const string ModuleId = "power";

    /// <summary>How long a slider has to be still before the screen follows it.</summary>
    private static readonly TimeSpan SliderPause = TimeSpan.FromMilliseconds(300);

    private readonly IPowerPlans _plans;
    private readonly BatteryMode _mode;
    private IDelay? _slider;
    private PowerOptions? _options;
    private BatteryWatch? _watch;
    private ThemeSchedule? _schedule;

    public PowerModule()
        : this(new WindowsPlans(), new WindowsTheme(), BatteryMode.DefaultNotePath)
    {
    }

    internal PowerModule(IPowerPlans plans, IWindowsTheme theme, string notePath)
    {
        _plans = plans;
        Theme = theme;
        _mode = new BatteryMode(plans, notePath);
    }

    public string Id => ModuleId;

    public string Name => "Battery mode and dark theme";

    public string Description =>
        "Saves power when the laptop is unplugged and puts everything back afterwards, and switches Windows between light and dark at times you choose.";

    /// <summary>It changes how the computer behaves, so it waits to be asked.</summary>
    public bool EnabledByDefault => false;

    // ---- the outside world, replaced by the checks ----

    internal Func<ICable> OpenCable { get; init; } = static () => new WindowsCable();

    internal Func<IWallClock> OpenClock { get; init; } = static () => new WindowsClock();

    internal Func<IAlarm> OpenAlarm { get; init; } = static () => new ClockAlarm();

    internal Func<IDelay> NewDelay { get; init; } = static () => new DispatcherDelay();

    // ---- what the page reads ----

    internal event Action? Changed;

    /// <summary>
    /// Read once and then kept, because a page that was opened before the module was
    /// switched on goes on editing the object it was given.
    /// </summary>
    internal PowerOptions Options => _options ??= PowerOptions.Load();

    internal IPowerPlans Plans => _plans;

    internal IWindowsTheme Theme { get; }

    internal IModulePauser? Modules => _mode.Modules;

    internal bool IsRunning { get; private set; }

    internal bool HasBattery
    {
        get
        {
            using var cable = OpenCable();
            return cable.HasBattery;
        }
    }

    /// <summary>Whether battery mode is on at the moment.</summary>
    internal bool IsBatteryModeOn => _mode.IsOn;

    /// <summary>Whether it can be switched on and off by hand at the moment.</summary>
    internal bool CanTurnBatteryMode => _watch?.CanBeUsed == true;

    /// <summary>What battery mode has changed, in words.</summary>
    internal IReadOnlyList<string> BatteryActions => _mode.Actions();

    internal ThemeChange? NextThemeChange => _schedule?.Next;

    // ---- the app ----

    /// <summary>
    /// Gives battery mode a way to stop other modules. Without it that one choice is
    /// missing from the page and everything else works.
    /// </summary>
    public void Connect(IModulePauser modules) => _mode.Modules = modules;

    /// <summary>
    /// Puts back what a copy of Islet that was killed on battery left behind. Call it once
    /// at start-up whether or not this module is on: the screen is dim either way.
    /// </summary>
    public static void RecoverIfInterrupted()
    {
        try
        {
            // Game mode's note first. It may be holding a plan that this one set.
            GameMode.RecoverIfInterrupted();
            new BatteryMode(new WindowsPlans(), BatteryMode.DefaultNotePath).RecoverIfInterrupted();
        }
        catch (Exception ex)
        {
            // Called while Islet is starting. A damaged note must not be why it does not.
            Log.Write($"Battery mode recovery failed: {ex.Message}");
        }
    }

    public void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        Apply();
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        Apply();
    }

    /// <summary>The same as stopping. The host stops modules and never disposes them.</summary>
    public void Dispose() => Stop();

    public object CreateSettingsView() => new PowerSettingsView(this);

    // ---- what the page and the command palette ask for ----

    /// <param name="soon">True for a slider, which asks many times on the way to one answer.</param>
    internal void EditBattery(Action<PowerOptions> edit, bool soon = false)
    {
        edit(Options);
        Options.Save();

        if (soon)
        {
            _slider ??= NewDelay();
            _slider.Start(SliderPause, Follow);
        }
        else
        {
            _slider?.Cancel();
            Follow();
        }

        void Follow()
        {
            _watch?.OptionsChanged();
            Apply();
        }
    }

    internal void EditTheme(Action<PowerOptions> edit)
    {
        var was = Options.ThemeByTime;

        if (_schedule is not null) _schedule.Edit(() => edit(Options));
        else edit(Options);

        // Switching it on is asking for the right theme now, not at the next change.
        if (Options.ThemeByTime && !was) Options.ThemeHandledUtc = null;

        Options.Save();
        Apply();
    }

    /// <summary>Until the cable next changes. See <see cref="BatteryWatch"/>.</summary>
    internal void TurnBatteryMode(bool on) => _watch?.Turn(on);

    private void Apply()
    {
        if (IsRunning && Options.BatteryMode)
        {
            // Without asking whether there is a battery. Some firmware cannot say for the first
            // moments after a start, and the watch asks again each time it matters.
            if (_watch is null)
            {
                _watch = new BatteryWatch(OpenCable(), NewDelay(), _mode, () => Options);
                _watch.Changed += Tell;
            }
        }
        else
        {
            _watch?.Dispose();
            _watch = null;
        }

        if (IsRunning && Options.ThemeByTime)
        {
            if (_schedule is null)
            {
                _schedule = new ThemeSchedule(OpenClock(), OpenAlarm(), Theme, Options, Options.Save);
                _schedule.Changed += Tell;
            }
        }
        else
        {
            _schedule?.Dispose();
            _schedule = null;
        }

        Tell();
    }

    private void Tell() => Changed?.Invoke();
}
