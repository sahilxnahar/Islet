// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Pomodoro;

/// <summary>What <see cref="PomodoroClock.Tick"/> noticed, if anything.</summary>
internal enum PomodoroEvent
{
    /// <summary>Nothing. Which is what nearly every tick returns.</summary>
    None = 0,

    /// <summary>A focus block reached its end.</summary>
    FocusEnded = 1,

    /// <summary>A break reached its end.</summary>
    BreakEnded = 2,

    /// <summary>
    /// A block ended while nobody was watching — the machine slept, or the process
    /// was suspended — and by the time anything noticed it was long past. Nothing is
    /// started in its place.
    /// </summary>
    Lapsed = 3,
}

/// <summary>
/// The timer itself: a function over the clock, with no timer in it.
///
/// There is no <c>DispatcherTimer</c> here and nothing that reads
/// <c>DateTimeOffset.Now</c> on its own. Every method that needs to know what time
/// it is gets told, which is what makes a twenty-five minute block something a check
/// can run through in a microsecond. The module beside this owns the real timer and
/// does nothing but hand this one <c>Now</c> once a second.
///
/// The state is two fields and the rules that move between them:
/// <list type="bullet">
///   <item><c>_endsAt</c>, when something is running: the instant this block is over.</item>
///   <item><c>_held</c>, when something is paused: what was left of it when it stopped.</item>
/// </list>
/// Exactly one of those is meaningful at a time, which <see cref="IsPaused"/> decides.
/// Storing an end time rather than counting down a remainder is what makes the clock
/// right after the machine has been asleep: a countdown that is only decremented by
/// ticks that happened loses every tick that did not.
/// </summary>
internal sealed class PomodoroClock
{
    /// <summary>
    /// How late a block's end may be noticed before the cycle stops rather than
    /// rolling on.
    ///
    /// The case is a laptop lid closed in the middle of a focus block and opened
    /// again at lunchtime. Rolling on would start a break nobody is having and then,
    /// a tick later, end it — so the island would announce two blocks that did not
    /// happen, for work that stopped hours ago. Two minutes is long enough to cover
    /// a tick that was merely late (a busy machine, a dispatcher queued behind a
    /// layout storm) and short enough that nothing which actually lapsed gets
    /// credited.
    /// </summary>
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(2);

    private DateTimeOffset _endsAt;
    private TimeSpan _held;

    internal PomodoroClock(PomodoroOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
    }

    /// <summary>The lengths and the two auto-start rules. Read on every transition.</summary>
    internal PomodoroOptions Options { get; set; }

    internal IslandTimerPhase Phase { get; private set; } = IslandTimerPhase.Idle;

    internal bool IsPaused { get; private set; }

    /// <summary>How long the block that is running was asked to be.</summary>
    internal TimeSpan Total { get; private set; }

    /// <summary>
    /// Focus blocks finished since the run began. What decides whether the next
    /// break is the long one, and what the island shows as a tally.
    /// </summary>
    internal int CompletedBlocks { get; private set; }

    internal bool IsRunning => Phase != IslandTimerPhase.Idle;

    /// <summary>How much of the current block is left, never below zero.</summary>
    internal TimeSpan Remaining(DateTimeOffset now)
    {
        if (Phase == IslandTimerPhase.Idle) return TimeSpan.Zero;
        if (IsPaused) return _held;

        var left = _endsAt - now;
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    /// <summary>What the island should be drawing right now.</summary>
    internal IslandTimerState Read(DateTimeOffset now) =>
        new(Phase, Remaining(now), Total, IsPaused, CompletedBlocks);

    /// <summary>
    /// Starts a focus block, resumes a held one, or does nothing.
    ///
    /// Doing nothing is the interesting case. A focus block already running is left
    /// alone: the hot key is one key press, people press it twice, and a timer that
    /// silently throws away eighteen minutes of a block because somebody pressed
    /// start again is a timer nobody trusts a second time. Starting focus during a
    /// break does abandon the break — that is somebody saying they have had enough
    /// of it, and there is nothing to lose.
    /// </summary>
    /// <returns>True if anything changed.</returns>
    internal bool StartOrResume(DateTimeOffset now)
    {
        if (IsPaused)
        {
            IsPaused = false;
            _endsAt = now + _held;
            _held = TimeSpan.Zero;
            return true;
        }

        if (Phase == IslandTimerPhase.Focus) return false;

        Begin(IslandTimerPhase.Focus, now);
        return true;
    }

    /// <summary>Holds the block. Nothing to do if nothing is running, or it is already held.</summary>
    internal bool Pause(DateTimeOffset now)
    {
        if (!IsRunning || IsPaused) return false;

        _held = Remaining(now);
        IsPaused = true;
        return true;
    }

    /// <summary>
    /// What the one hot key and the island's primary button do: start, hold, or
    /// carry on, whichever the timer is in a position for.
    /// </summary>
    internal bool Toggle(DateTimeOffset now) =>
        IsRunning && !IsPaused ? Pause(now) : StartOrResume(now);

    /// <summary>Ends the run and forgets the tally. Back to an island with no timer on it.</summary>
    internal bool Stop()
    {
        if (!IsRunning) return false;

        Phase = IslandTimerPhase.Idle;
        IsPaused = false;
        Total = TimeSpan.Zero;
        _held = TimeSpan.Zero;
        CompletedBlocks = 0;
        return true;
    }

    /// <summary>
    /// Ends this block early and goes on to whatever came next, as though it had run
    /// out.
    ///
    /// A skipped focus block still counts. Somebody who finished the thing they sat
    /// down to do in eighteen minutes has had a focus block, and a tally that only
    /// credits people who sat through the whole twenty-five is a tally that rewards
    /// waiting.
    /// </summary>
    internal bool Skip(DateTimeOffset now)
    {
        if (!IsRunning) return false;

        if (Phase == IslandTimerPhase.Focus)
        {
            CompletedBlocks++;
            Begin(NextBreak(), now);
        }
        else
        {
            Begin(IslandTimerPhase.Focus, now);
        }

        IsPaused = false;
        return true;
    }

    /// <summary>
    /// The one call the module makes on a timer: has anything ended since last time?
    ///
    /// One transition per call. The module ticks once a second, so a cascade — a
    /// break that was already over by the time the focus block's end was noticed —
    /// resolves on the next tick rather than in a loop here, and <see cref="Lapse"/>
    /// catches the only case where that would ever be more than two.
    /// </summary>
    internal PomodoroEvent Tick(DateTimeOffset now)
    {
        if (!IsRunning || IsPaused) return PomodoroEvent.None;
        if (now < _endsAt) return PomodoroEvent.None;

        // Nobody was listening when this ended. Say so once and stop, rather than
        // marching through a cycle that finished while the machine was asleep.
        if (now - _endsAt > StaleAfter) return Lapse();

        if (Phase == IslandTimerPhase.Focus)
        {
            CompletedBlocks++;

            var next = NextBreak();

            if (Options.AutoStartBreaks) Begin(next, now);
            else Hold(next, now);

            return PomodoroEvent.FocusEnded;
        }

        if (Options.AutoStartFocus) Begin(IslandTimerPhase.Focus, now);
        else Hold(IslandTimerPhase.Focus, now);

        return PomodoroEvent.BreakEnded;
    }

    /// <summary>
    /// Which break comes after the focus block just finished.
    ///
    /// Counted off <see cref="CompletedBlocks"/> after it has been incremented, so
    /// the fourth block of four leads to the long one. A run of zero or one before
    /// the long break would mean every break is long, so the setting is clamped to
    /// at least two when it is read.
    /// </summary>
    private IslandTimerPhase NextBreak() =>
        CompletedBlocks > 0 && CompletedBlocks % Options.BlocksBeforeLongBreak == 0
            ? IslandTimerPhase.LongBreak
            : IslandTimerPhase.ShortBreak;

    private TimeSpan LengthOf(IslandTimerPhase phase) => phase switch
    {
        IslandTimerPhase.Focus => TimeSpan.FromMinutes(Options.FocusMinutes),
        IslandTimerPhase.ShortBreak => TimeSpan.FromMinutes(Options.ShortBreakMinutes),
        IslandTimerPhase.LongBreak => TimeSpan.FromMinutes(Options.LongBreakMinutes),
        _ => TimeSpan.Zero,
    };

    private void Begin(IslandTimerPhase phase, DateTimeOffset now)
    {
        Phase = phase;
        Total = LengthOf(phase);
        _endsAt = now + Total;
        _held = TimeSpan.Zero;
        IsPaused = false;
    }

    /// <summary>
    /// Sets the next block up but does not start it: the island shows it held at its
    /// full length, waiting for a button. What both auto-start settings being off
    /// means.
    /// </summary>
    private void Hold(IslandTimerPhase phase, DateTimeOffset now)
    {
        Begin(phase, now);
        _held = Total;
        IsPaused = true;
    }

    private PomodoroEvent Lapse()
    {
        // The focus block did happen — it ran to its end, and only the noticing was
        // late — so it is still credited before the run stops. Stop() clears the
        // tally, so the count is read out of it first.
        var wasFocus = Phase == IslandTimerPhase.Focus;
        if (wasFocus) CompletedBlocks++;

        Stop();
        return PomodoroEvent.Lapsed;
    }
}
