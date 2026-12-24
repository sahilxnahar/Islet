// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Pomodoro;

/// <summary>
/// A focus timer that lives on the island.
///
/// The island is the display, not the timer. Everything that counts down is in here
/// — the clock, the cycle, the lengths — and the window is handed a reading once a
/// second through <see cref="IslandTimer"/>. That split is the whole design, and it
/// is forced by something the island does: applying the island's settings closes
/// that window and opens another one. A timer owned by the window would lose twenty
/// minutes of somebody's focus block because they went to look at a checkbox. It
/// would also stop when auto-hide slid the island off the screen, which is exactly
/// when a focus timer is most use.
///
/// So the island can be closed, rebuilt, hidden, moved to another monitor or
/// switched off entirely, and the block carries on. If the island is not there to
/// show it, nothing shows it; the block still ends when it was always going to.
///
/// What it costs while nobody is using it: one object. There is no dispatcher timer
/// until a block starts, nothing is read from disk until the first block or the
/// first visit to the settings page, and the shortcut it registers is bound to
/// nothing out of the box.
/// </summary>
public sealed partial class PomodoroModule : IModule, IConfigurableModule
{
    /// <summary>
    /// Start a block, hold it, or carry on — whichever the timer is in a position
    /// for. One shortcut rather than three, because the three are never ambiguous:
    /// nothing running means start, running means hold, held means carry on.
    ///
    /// A stable id. It goes in the saved shortcuts file, so renaming it would
    /// silently drop whatever somebody had bound to it.
    /// </summary>
    public const string ToggleShortcutId = "pomodoro.toggle";

    /// <summary>The name this holds Do Not Disturb under. Not translated: it is a key, and goes in the log.</summary>
    private const string QuietFor = "a focus block";

    /// <summary>Segoe Fluent Icons: the stopwatch.</summary>
    private const string Glyph = "\uE916";

    private readonly IslandTimerSeat _seat;
    private PomodoroOptions _options = new();
    private PomodoroClock? _clock;
    private DispatcherTimer? _tick;
    private bool _running;
    private bool _optionsLoaded;

    /// <summary>Whether this block has asked for quiet. Asked once, not once a second.</summary>
    private bool _quiet;

    public PomodoroModule() => _seat = new IslandTimerSeat(OnCommanded);

    public string Id => "pomodoro";

    public string Name => Tr("Pomodoro");

    public string Description =>
        Tr("A focus timer in the island: a block of work, then a break, counting down in the pill.");

    /// <summary>
    /// On by default. It starts nothing, shows nothing and reads nothing until
    /// somebody asks for a block, and the shortcut it claims is bound to no key.
    /// </summary>
    public bool EnabledByDefault => true;

    public void Start()
    {
        if (_running) return;
        _running = true;

        // The island's Start button is an offer, and it is only honest while this is
        // here to take it up.
        _seat.SetAvailable(true);

        // Bound to nothing out of the box, like every shortcut added since the
        // registry existed. A module that claims a combination on first run is one
        // that breaks something the person already relies on.
        //
        // "Tools" is not translated here: the Shortcuts page groups by it, together with
        // modules that say it in English, and is the place to translate it.
        ShortcutRegistry.Shared.Add(
            new ShortcutAction(ToggleShortcutId, "Tools", Tr("Start or pause a focus block"), default),
            OnToggleShortcut);
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        ShortcutRegistry.Shared.Remove(ToggleShortcutId);

        StopTicking();

        _clock?.Stop();
        _clock = null;
        SyncQuiet();

        // The island outlives this module — it is a separate module and a static
        // slot — so leaving a countdown on it would be a timer nothing is driving,
        // and leaving the offer up would be a button that does nothing.
        _seat.Clear();
        _seat.SetAvailable(false);
    }

    public object CreateSettingsView() => new PomodoroSettingsView(Options, SaveOptions);

    /// <summary>
    /// What the tray entry calls: start a block, hold it, or carry on.
    ///
    /// Public because the tray lives in Islet.App and this is the one thing it needs
    /// to be able to do. Everything else about the timer is reached through the
    /// island or the settings page.
    /// </summary>
    public void Toggle()
    {
        if (!_running) return;

        Apply(c => c.Toggle(Now));
    }

    /// <summary>
    /// The lengths, supplied rather than read from <c>%APPDATA%\Islet\pomodoro.json</c>.
    /// For the harness only.
    ///
    /// The same bargain the island's <c>MediaOptions</c> makes. A harness that has to
    /// write somebody's real settings file in order to run a two-minute focus block,
    /// and then put it back, is a worse thing to do to a machine than one more init
    /// property.
    /// </summary>
    internal PomodoroOptions? SuppliedOptions { get; init; }

    /// <summary>Whether a block is counting down right now. For the tray's wording.</summary>
    public bool IsBlockRunning => _clock is { IsRunning: true, IsPaused: false };

    /// <summary>What the tray entry should say.</summary>
    public string MenuText => _clock switch
    {
        { IsRunning: true, IsPaused: true } => Tr("Carry on with the focus block"),
        { IsRunning: true } => Tr("Pause the focus block"),
        _ => Tr("Start a focus block"),
    };

    // ---- the clock ----

    /// <summary>
    /// One place that reads the wall clock, so that everything below it is a
    /// function of the instant it was given. The checks beside this module drive
    /// <see cref="PomodoroClock"/> directly and never reach this.
    /// </summary>
    private static DateTimeOffset Now => DateTimeOffset.Now;

    /// <summary>
    /// The lengths, read from disk on first use rather than at startup.
    ///
    /// First use is somebody starting a block or opening the settings page, both of
    /// which happen long after login. The island's own budget is half a second and
    /// all of it is WPF waking up; a module that reads a JSON file during Start()
    /// would be spending somebody else's budget on six numbers nobody has asked for
    /// yet.
    /// </summary>
    private PomodoroOptions Options
    {
        get
        {
            if (_optionsLoaded) return _options;

            _options = SuppliedOptions ?? PomodoroOptions.Load();
            _optionsLoaded = true;
            return _options;
        }
    }

    private PomodoroClock Clock => _clock ??= new PomodoroClock(Options);

    /// <summary>
    /// Saves the lengths and hands them to a block that may already be running.
    ///
    /// The clock keeps a reference to the options rather than a copy of the numbers,
    /// so a change to "how long is a focus block" lands on the block after this one
    /// and leaves the one in progress alone. That is the right way round: shortening
    /// a block that is already counting down would end it, possibly in the past.
    /// </summary>
    private void SaveOptions()
    {
        _options.Save();
        if (_clock is { } clock) clock.Options = _options;

        Publish();
    }

    /// <summary>
    /// Everything that changes the timer goes through here: do the thing, then put
    /// the result on the island and make sure the tick is running if and only if
    /// something is counting down.
    /// </summary>
    private void Apply(Func<PomodoroClock, bool> change)
    {
        var clock = Clock;

        if (!change(clock)) return;

        SyncTicking();
        Publish();
    }

    private void OnCommanded(IslandTimerCommand command)
    {
        if (!_running) return;

        switch (command)
        {
            case IslandTimerCommand.StartOrResume: Apply(c => c.StartOrResume(Now)); break;
            case IslandTimerCommand.Pause: Apply(c => c.Pause(Now)); break;
            case IslandTimerCommand.Skip: Apply(c => c.Skip(Now)); break;
            case IslandTimerCommand.Stop: Apply(c => c.Stop()); break;
            default: break;
        }
    }

    /// <summary>
    /// The shortcut's callback can arrive on the hot key service's own thread, and
    /// everything below it ends up touching a window.
    /// </summary>
    private void OnToggleShortcut()
    {
        if (Application.Current?.Dispatcher is not { } dispatcher) return;

        dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(Toggle));
    }

    /// <summary>
    /// A once-a-second timer that exists only while something is counting down.
    ///
    /// Not while something is merely set up and held: a paused block publishes the
    /// same reading every second, and a timer that wakes the process up to compare
    /// two equal values is a timer that keeps a laptop's cores from parking for no
    /// reason at all.
    /// </summary>
    private void SyncTicking()
    {
        var wanted = _clock is { IsRunning: true, IsPaused: false };

        if (wanted) StartTicking();
        else StopTicking();
    }

    private void StartTicking()
    {
        if (_tick?.IsEnabled == true) return;

        _tick ??= BuildTick();
        _tick.Start();
    }

    private DispatcherTimer BuildTick()
    {
        // Background priority, like the island's own tick: a countdown is never more
        // important than laying out whatever the person is actually looking at.
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };

        timer.Tick += (_, _) => OnTick();
        return timer;
    }

    private void StopTicking()
    {
        _tick?.Stop();
        _tick = null;
    }

    private void OnTick()
    {
        if (_clock is not { } clock) return;

        var what = clock.Tick(Now);

        if (what != PomodoroEvent.None)
        {
            SyncTicking();
            Say(what, clock);
        }

        Publish();
    }

    private void Publish()
    {
        var state = _clock?.Read(Now) ?? IslandTimerState.Idle;
        _seat.Publish(state);
        SyncQuiet();
    }

    /// <summary>
    /// Quiet is for a focus block that is actually counting down. A break is when
    /// somebody wants to see what came in, and a held block is not focus.
    /// </summary>
    internal static bool WantsQuiet(PomodoroOptions options, PomodoroClock? clock) =>
        options.SilenceNotifications &&
        clock is { IsRunning: true, IsPaused: false, Phase: IslandTimerPhase.Focus };

    /// <summary>
    /// Called wherever the reading is published, which is everywhere the answer can
    /// change. Acts only on a change of answer, so somebody who switches Do Not Disturb
    /// off by hand during a block does not have it switched back on a second later.
    /// </summary>
    private void SyncQuiet()
    {
        var wanted = WantsQuiet(_options, _clock);
        if (wanted == _quiet) return;

        _quiet = wanted;
        if (wanted) DoNotDisturb.Shared.Begin(QuietFor);
        else DoNotDisturb.Shared.End(QuietFor);
    }

    /// <summary>
    /// Says a block has ended, on the island, through the same pill a finished
    /// download uses.
    ///
    /// Not a toast and not a balloon. The island already has a way of saying
    /// something briefly and taking it back — it has its own clock, it waits while
    /// you are reading it, and it is in the one place on the screen this timer is
    /// already using. A second mechanism would be a second thing to configure, a
    /// second thing to silence, and a notification in the Action Centre an hour
    /// later saying a break ended.
    /// </summary>
    private static void Say(PomodoroEvent what, PomodoroClock clock)
    {
        // Whichever break the cycle moved to is already on the clock by the time this
        // runs, held or running, so the title can name the long one.
        var longBreak = clock.Phase == IslandTimerPhase.LongBreak;

        // Not translated: the log is read by somebody else, whatever the island said it in.
        var logged = what switch
        {
            PomodoroEvent.FocusEnded when longBreak => "focus block done \u2014 take the long break",
            PomodoroEvent.FocusEnded => "focus block done",
            PomodoroEvent.BreakEnded => "break over",
            PomodoroEvent.Lapsed => "the focus block ended while you were away",
            _ => "",
        };

        if (logged.Length == 0) return;

        Log.Write($"pomodoro: {logged} ({clock.CompletedBlocks} done)");
        IslandTimer.Announce(Notice(what, clock));
    }

    /// <summary>What the island is given to say.</summary>
    internal static IslandTimerAnnouncement Notice(PomodoroEvent what, PomodoroClock clock) => what switch
    {
        PomodoroEvent.FocusEnded => new(
            Glyph,
            clock.Phase == IslandTimerPhase.LongBreak
                ? Tr("Focus block done \u2014 take the long break")
                : Tr("Focus block done"),
            Describe(clock)),

        PomodoroEvent.BreakEnded => new(Glyph, Tr("Break over"), Describe(clock)),

        _ => new(
            Glyph,
            Tr("The focus block ended while you were away"),
            Tr("Nothing was started in its place.")),
    };

    /// <summary>
    /// The second line: what is happening now, in the fewest words that say it.
    ///
    /// Four whole sentences rather than one with "focus" or "break" dropped into it,
    /// because other languages change the words around those two as well.
    /// </summary>
    private static string Describe(PomodoroClock clock)
    {
        if (!clock.IsRunning) return "";

        var minutes = (int)Math.Round(clock.Total.TotalMinutes, MidpointRounding.AwayFromZero);

        return (clock.Phase == IslandTimerPhase.Focus, clock.IsPaused) switch
        {
            (true, true) => Tr($"A {minutes}-minute focus is ready when you are."),
            (true, false) => Tr($"A {minutes}-minute focus has started."),
            (false, true) => Tr($"A {minutes}-minute break is ready when you are."),
            (false, false) => Tr($"A {minutes}-minute break has started."),
        };
    }
}
