// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;

namespace Islet.Modules.DynamicIsland;

/// <summary>Which part of the cycle a timer is in.</summary>
public enum IslandTimerPhase
{
    /// <summary>Nothing is running. The island shows no timer at all.</summary>
    Idle = 0,

    /// <summary>A focus block.</summary>
    Focus = 1,

    /// <summary>The short break that follows most focus blocks.</summary>
    ShortBreak = 2,

    /// <summary>The longer break that follows a run of them.</summary>
    LongBreak = 3,

    /// <summary>A timer somebody set for something of their own. Nothing comes after it.</summary>
    Countdown = 4,
}

/// <summary>
/// What the island should be showing for a timer, at this instant.
///
/// A value, not a handle on the timer. The island draws it and knows nothing else:
/// it cannot ask the timer a question, and it cannot be given one that is still
/// changing under it.
/// </summary>
/// <param name="Phase">Which part of the cycle, or <see cref="IslandTimerPhase.Idle"/>.</param>
/// <param name="Remaining">How much of this block is left.</param>
/// <param name="Total">How long this block was asked to be, for the progress arc.</param>
/// <param name="IsPaused">True while the block is held.</param>
/// <param name="CompletedBlocks">Focus blocks finished so far in this run.</param>
public readonly record struct IslandTimerState(
    IslandTimerPhase Phase,
    TimeSpan Remaining,
    TimeSpan Total,
    bool IsPaused,
    int CompletedBlocks)
{
    /// <summary>What a <see cref="IslandTimerPhase.Countdown"/> is called. The others have names of their own.</summary>
    public string? Name { get; init; }

    /// <summary>Whether there is a next part of the cycle to skip to.</summary>
    public bool CanSkip => Phase is IslandTimerPhase.Focus or IslandTimerPhase.ShortBreak or IslandTimerPhase.LongBreak;

    /// <summary>Nothing running. What the island starts at and goes back to.</summary>
    public static IslandTimerState Idle => new(IslandTimerPhase.Idle, TimeSpan.Zero, TimeSpan.Zero, false, 0);

    /// <summary>Whether there is anything worth drawing.</summary>
    public bool IsRunning => Phase != IslandTimerPhase.Idle;

    /// <summary>mm:ss, or h:mm:ss for a block an hour or longer.</summary>
    public string Clock
    {
        get
        {
            // Rounded up, not down. A block with 0.4 seconds left reading 0:00 for
            // most of a second looks like a timer that has stopped early; this way
            // 0:00 appears only when the block has actually ended.
            var left = Remaining < TimeSpan.Zero ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Ceiling(Remaining.TotalSeconds));

            return left.TotalHours >= 1
                ? $"{(int)left.TotalHours}:{left.Minutes:00}:{left.Seconds:00}"
                : $"{(int)left.TotalMinutes}:{left.Seconds:00}";
        }
    }

    /// <summary>What the island calls this block.</summary>
    public string Label => Phase switch
    {
        IslandTimerPhase.Focus => "Focus",
        IslandTimerPhase.ShortBreak => "Break",
        IslandTimerPhase.LongBreak => "Long break",
        IslandTimerPhase.Countdown => string.IsNullOrWhiteSpace(Name) ? "Timer" : Name,
        _ => "",
    };

    /// <summary>How far through the block, 0 to 1. Zero for a block with no length.</summary>
    public double Fraction
    {
        get
        {
            if (Total <= TimeSpan.Zero) return 0;

            var done = (Total - Remaining).TotalSeconds / Total.TotalSeconds;
            return Math.Clamp(done, 0, 1);
        }
    }
}

/// <summary>What the island's own buttons ask the timer to do.</summary>
public enum IslandTimerCommand
{
    /// <summary>Begin a focus block, or carry on with a held one.</summary>
    StartOrResume = 0,

    /// <summary>Hold the block where it is.</summary>
    Pause = 1,

    /// <summary>End this block and go straight to the next part of the cycle.</summary>
    Skip = 2,

    /// <summary>End the run. The island goes back to being a clock.</summary>
    Stop = 3,
}

/// <summary>
/// One timer's place on the island. Whoever keeps the timer holds this, says what it reads,
/// and is told what the island's buttons were pressed for while it was the one on show.
/// </summary>
/// <param name="commanded">Told what was pressed. Never for another timer.</param>
/// <param name="read">
/// For a timer that can be asked. The island asks once a second, on a tick it has anyway, so
/// that its keeper needs none; and with no island there is nobody asking.
/// </param>
public sealed class IslandTimerSeat(Action<IslandTimerCommand> commanded, Func<IslandTimerState>? read = null)
{
    internal IslandTimerState State { get; private set; } = IslandTimerState.Idle;

    internal bool Offers { get; private set; }

    /// <summary>When it ends, on the clock <see cref="IslandTimer.Now"/> reads.</summary>
    internal TimeSpan Ends { get; private set; }

    /// <summary>
    /// Publishes a reading. Called once a second while a block runs, and once more
    /// whenever it is paused, skipped or stopped.
    ///
    /// Cheap, because the state is a record struct: a reading that has not moved compares
    /// equal and nothing is drawn.
    /// </summary>
    public void Publish(IslandTimerState state)
    {
        Take(state);
        IslandTimer.Choose();
    }

    /// <summary>Takes this timer off the island. For one that is over, or a module stopping.</summary>
    public void Clear() => Publish(IslandTimerState.Idle);

    /// <summary>
    /// Says whether this can start something when it has nothing running. The island offers a
    /// Start button only while somebody is there to take it up.
    /// </summary>
    public void SetAvailable(bool available)
    {
        Offers = available;
        IslandTimer.Seat(this);
        IslandTimer.Choose();
    }

    internal void Ask()
    {
        if (read is not null) Take(read());
    }

    internal void Tell(IslandTimerCommand command) => commanded(command);

    private void Take(IslandTimerState state)
    {
        State = state;
        Ends = IslandTimer.Now() + state.Remaining;
        IslandTimer.Seat(this);
    }
}

/// <summary>
/// The timers on the island, and the second of the island's two extension points.
///
/// <see cref="IslandSurface"/> was the first, and it is the wrong shape for this. A
/// surface is one slot holding somebody else's visual tree, and whoever is in it
/// draws whatever they like; a timer is a few fields and three buttons that have to
/// look like the rest of the island, in the pill as well as the panel. Handing the
/// Pomodoro module a <c>UIElement</c> would mean it owning a piece of the island's
/// typography, its palette and its collapsed-pill layout, and it would have evicted
/// the Watch module from the one slot there is.
///
/// So this passes a value instead of a visual. The module owns the clock and says
/// what it reads; the island owns every pixel and draws it. Commands go the other
/// way, which is what lets the island start a block without knowing what a Pomodoro
/// is.
///
/// There is room for one at a time. Of several it is the one that ends first, then a held
/// one, then the offer to start one; and whichever somebody has picked or is using stays
/// until they close the panel.
///
/// Static, like <see cref="IslandSurface"/>, and for the same reason: the island is
/// rebuilt whenever its settings are applied, so anything a module hands it has to
/// outlive the window. Everything here is for the UI thread; the module marshals
/// before it publishes.
/// </summary>
public static class IslandTimer
{
    /// <summary>
    /// Two timers this close together do not take the island from each other. Their readings
    /// are taken a moment apart, so which is first could change from one second to the next.
    /// </summary>
    private static readonly TimeSpan TooCloseToCall = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// How long the buttons are dead after another timer has moved in under them. A second
    /// press on Stop would otherwise end somebody's focus block, or start one.
    /// </summary>
    internal static readonly TimeSpan SettlesIn = TimeSpan.FromSeconds(0.6);

    /// <summary>Those that are running, held or offering. The rest are not kept.</summary>
    private static readonly List<IslandTimerSeat> Seats = [];

    private static IslandTimerSeat? _shown;
    private static IslandTimerSeat? _picked;
    private static TimeSpan? _movedInAt;
    private static (IslandTimerSeat? Seat, IslandTimerState State, bool Available, string? Next) _told =
        (null, IslandTimerState.Idle, false, null);

    /// <summary>A clock nobody can set. The checks have their own.</summary>
    internal static Func<TimeSpan> Now { get; set; } = static () => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>What the island should be drawing. <see cref="IslandTimerState.Idle"/> when nothing is.</summary>
    public static IslandTimerState State => _told.State;

    /// <summary>
    /// Whether anything is there to run a block at all.
    ///
    /// The island offers a Start button when nothing is counting down, and that
    /// offer is only honest while a module is listening for it. False — a suite with
    /// the Pomodoro module switched off, or not built at all — and the island is
    /// exactly the island that was there before any of this: no row, no button,
    /// nothing reserved.
    /// </summary>
    public static bool IsAvailable => _told.Available;

    /// <summary>What <see cref="ShowNext"/> would show, or null when there is only one. Empty for the offer.</summary>
    internal static string? Next => _told.Next;

    /// <summary>Raised when the state changes, so the island can take the new one.</summary>
    public static event EventHandler<IslandTimerState>? Changed;

    /// <summary>
    /// Raised when a block ends. The island shows it the same way it shows a
    /// finished download — the notice pill, with its own clock — rather than through
    /// a tray balloon or a toast, which is a second thing to configure and a second
    /// thing to be irritated by.
    /// </summary>
    public static event EventHandler<IslandTimerAnnouncement>? Announced;

    /// <summary>Asks the timer on show for something, and only that one. Called by the island's buttons.</summary>
    public static void Send(IslandTimerCommand command)
    {
        if (_shown is not { } seat) return;
        if (_movedInAt is { } at && Now() - at < SettlesIn) return;

        // One that is held ends after everything that is running, and it would be a poor
        // Pause button that took away the way to carry on.
        _picked = command == IslandTimerCommand.Stop ? null : seat;
        seat.Tell(command);
        Choose();
    }

    /// <summary>Says something on the island. Called by the timer when a block ends.</summary>
    public static void Announce(IslandTimerAnnouncement announcement) =>
        Announced?.Invoke(null, announcement);

    /// <summary>Asks the timers that can be asked. Called by the island once a second.</summary>
    internal static void Refresh()
    {
        foreach (var seat in Seats.ToArray()) seat.Ask();
        Choose();
    }

    /// <summary>Goes round them, in the order they end.</summary>
    internal static void ShowNext()
    {
        var order = InOrder();
        if (order.Count < 2) return;

        _picked = After(order);
        Choose(asked: true);
    }

    /// <summary>Back to whichever ends first. Called when the panel closes.</summary>
    internal static void ShowFirst()
    {
        _picked = null;
        Choose(asked: true);
    }

    /// <summary>Keeps a seat for as long as there is something in it.</summary>
    internal static void Seat(IslandTimerSeat seat)
    {
        if (!seat.State.IsRunning && !seat.Offers)
        {
            Seats.Remove(seat);
            if (_picked == seat) _picked = null;
        }
        else if (!Seats.Contains(seat))
        {
            Seats.Add(seat);
        }
    }

    /// <param name="asked">True when somebody asked for another one, and so is expecting it.</param>
    internal static void Choose(bool asked = false)
    {
        var order = InOrder();
        var before = _shown;

        _shown = _picked ?? order.FirstOrDefault();

        if (_picked is null && before is not null && before != _shown && Seats.Contains(before) &&
            IsCounting(before) && before.Ends - _shown!.Ends < TooCloseToCall) _shown = before;

        // The state last told is what was on show: a timer that has just ended is idle by now.
        if (asked || _shown is null) _movedInAt = null;
        else if (_shown != before && _told.State.IsRunning) _movedInAt = Now();

        var next = order.Count < 2 ? null : After(order).State.Label;
        var now = (_shown, _shown?.State ?? IslandTimerState.Idle, Seats.Exists(static s => s.Offers), next);
        if (now == _told) return;

        _told = now;
        Changed?.Invoke(null, now.Item2);
    }

    private static List<IslandTimerSeat> InOrder() =>
        [.. Seats.OrderBy(static s => IsCounting(s) ? 0 : s.State.IsRunning ? 1 : 2)
            .ThenBy(static s => IsCounting(s) ? s.Ends : s.State.Remaining)];

    private static IslandTimerSeat After(List<IslandTimerSeat> order) =>
        order[(order.IndexOf(_shown!) + 1) % order.Count];

    private static bool IsCounting(IslandTimerSeat seat) => seat.State is { IsRunning: true, IsPaused: false };
}

/// <summary>
/// Something a timer wants said on the island, briefly.
///
/// Deliberately not <c>IslandNotice</c>, which is internal and is about a file. This
/// is the public shape of the same idea; the island turns one into the other.
/// </summary>
/// <param name="Glyph">A Segoe Fluent Icons character.</param>
/// <param name="Title">One short line.</param>
/// <param name="Detail">A second, quieter line.</param>
public readonly record struct IslandTimerAnnouncement(string Glyph, string Title, string Detail);
