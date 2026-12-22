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
/// The timer's seat on the island, and the second of the island's two extension
/// points.
///
/// <see cref="IslandSurface"/> was the first, and it is the wrong shape for this. A
/// surface is one slot holding somebody else's visual tree, and whoever is in it
/// draws whatever they like; a timer is four fields and three buttons that have to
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
/// Static, like <see cref="IslandSurface"/>, and for the same reason: the island is
/// rebuilt whenever its settings are applied, so anything a module hands it has to
/// outlive the window. Everything here is for the UI thread; the module marshals
/// before it publishes.
/// </summary>
public static class IslandTimer
{
    private static IslandTimerState _state = IslandTimerState.Idle;
    private static bool _available;

    /// <summary>What the island should be drawing. <see cref="IslandTimerState.Idle"/> when nothing is.</summary>
    public static IslandTimerState State => _state;

    /// <summary>
    /// Whether anything is there to run a block at all.
    ///
    /// The island offers a Start button when nothing is counting down, and that
    /// offer is only honest while a module is listening for it. False — a suite with
    /// the Pomodoro module switched off, or not built at all — and the island is
    /// exactly the island that was there before any of this: no row, no button,
    /// nothing reserved.
    /// </summary>
    public static bool IsAvailable => _available;

    /// <summary>Raised when the state changes, so the island can take the new one.</summary>
    public static event EventHandler<IslandTimerState>? Changed;

    /// <summary>Raised when the island's own buttons are pressed. The timer listens.</summary>
    public static event EventHandler<IslandTimerCommand>? Commanded;

    /// <summary>
    /// Raised when a block ends. The island shows it the same way it shows a
    /// finished download — the notice pill, with its own clock — rather than through
    /// a tray balloon or a toast, which is a second thing to configure and a second
    /// thing to be irritated by.
    /// </summary>
    public static event EventHandler<IslandTimerAnnouncement>? Announced;

    /// <summary>
    /// Publishes a reading. Called once a second while a block runs, and once more
    /// whenever it is paused, skipped or stopped.
    ///
    /// The equality check is the whole reason this is cheap: the state is a record
    /// struct over four fields, the island redraws only when one of them moves, and
    /// a paused timer publishes the same value every second and costs nothing.
    /// </summary>
    public static void Publish(IslandTimerState state)
    {
        if (_state == state) return;

        _state = state;
        Changed?.Invoke(null, state);
    }

    /// <summary>Puts the island back to having no timer on it. For a module stopping.</summary>
    public static void Clear() => Publish(IslandTimerState.Idle);

    /// <summary>
    /// Says whether a timer module is listening. Called once when one starts and once
    /// when it stops; the island takes the offer of a Start button off its panel when
    /// nobody is there to take it up.
    /// </summary>
    public static void SetAvailable(bool available)
    {
        if (_available == available) return;

        _available = available;
        Changed?.Invoke(null, _state);
    }

    /// <summary>Asks the timer for something. Called by the island's buttons.</summary>
    public static void Send(IslandTimerCommand command) => Commanded?.Invoke(null, command);

    /// <summary>Says something on the island. Called by the timer when a block ends.</summary>
    public static void Announce(IslandTimerAnnouncement announcement) =>
        Announced?.Invoke(null, announcement);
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
