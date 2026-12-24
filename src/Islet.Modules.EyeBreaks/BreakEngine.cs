// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.EyeBreaks;

/// <summary>Why a break that is due does not come now.</summary>
internal enum Hold
{
    None = 0,

    /// <summary>A program, a game or a film has the whole screen, or Windows is presenting.</summary>
    FullScreen,

    /// <summary>A film or a call keeps the screen on.</summary>
    ScreenHeldOn,

    /// <summary>A program is listening to the microphone: a call, most of the time.</summary>
    Microphone,

    DoNotDisturb,
}

/// <summary>What the breaks go by. A pretend one in the checks.</summary>
internal interface IWorld
{
    /// <summary>A clock nobody can set, which goes on while the computer sleeps.</summary>
    TimeSpan Clock { get; }

    /// <summary>How long nobody has touched the mouse or the keyboard.</summary>
    TimeSpan Idle { get; }

    /// <summary>The lock screen or a screen saver is on, so nobody is looking at what is behind it.</summary>
    bool IsLocked { get; }

    /// <summary>Asked only when it matters, because some of the answers take a moment.</summary>
    /// <param name="quietToo">Also whether it is Do Not Disturb, which takes longer than the rest together.</param>
    Hold Busy(bool quietToo);
}

internal enum Phase
{
    /// <summary>Time in use is adding up.</summary>
    Counting = 0,

    /// <summary>One is due, and waits for what is going on to end.</summary>
    Waiting,

    /// <summary>One is due, and comes in five minutes because somebody asked for that.</summary>
    Later,

    /// <summary>This is one.</summary>
    Break,

    /// <summary>Nothing comes until somebody says so.</summary>
    Paused,
}

/// <summary>
/// The rules, and nothing else: no window, no timer, no Windows. Somebody calls
/// <see cref="Tick"/> now and then, and it says how soon it wants to be called again.
///
/// Only time in use counts. Two minutes without a touch is time away, unless a film or a call
/// is on, and time away is a rest from the screen already: it starts again from nothing.
/// </summary>
internal sealed class BreakEngine(IWorld world, EyeBreakOptions options)
{
    /// <summary>Slow. Nobody minds whether a break comes after 20 minutes or 20 and a quarter.</summary>
    internal static readonly TimeSpan Slow = TimeSpan.FromSeconds(15);

    /// <summary>Only during a break, whose seconds are shown.</summary>
    internal static readonly TimeSpan Quick = TimeSpan.FromSeconds(1);

    /// <summary>How often a break looks whether a call has come in.</summary>
    private static readonly TimeSpan Glance = TimeSpan.FromSeconds(3);

    /// <summary>Shorter than this is somebody reading.</summary>
    internal static readonly TimeSpan Away = TimeSpan.FromMinutes(2);

    internal static readonly TimeSpan Postponed = TimeSpan.FromMinutes(5);

    private TimeSpan _last = world.Clock;
    private TimeSpan _used;
    private TimeSpan _usedSinceLong;
    private TimeSpan _notBefore;
    private TimeSpan _ends;
    private TimeSpan _look;

    internal EyeBreakOptions Options { get; private set; } = options;

    internal Phase Phase { get; private set; }

    /// <summary>What a break that is due waits for.</summary>
    internal Hold Hold { get; private set; }

    /// <summary>Whether the break that is on, or due, is the longer one.</summary>
    internal bool IsLong { get; private set; }

    /// <summary>Somebody asked for this one, so it does not wait for anything.</summary>
    private bool _asked;

    internal TimeSpan Left => Phase == Phase.Break ? Positive(_ends - world.Clock) : TimeSpan.Zero;

    /// <summary>How much more use until the next one.</summary>
    internal TimeSpan UntilNext
    {
        get
        {
            var next = Every - _used;
            if (Options.LongBreaks) next = next < LongEvery - _usedSinceLong ? next : LongEvery - _usedSinceLong;
            return Positive(next);
        }
    }

    internal TimeSpan Next => Phase == Phase.Break ? Quick : Slow;

    /// <summary>Anything a page or a notice shows may be different.</summary>
    internal event Action? Changed;

    private TimeSpan Every => TimeSpan.FromMinutes(Options.EveryMinutes);

    private TimeSpan LongEvery => TimeSpan.FromMinutes(Options.LongEveryMinutes);

    private TimeSpan LongLength => TimeSpan.FromMinutes(Options.LongMinutes);

    private TimeSpan Length => IsLong ? LongLength : TimeSpan.FromSeconds(Options.Seconds);

    private static TimeSpan Positive(TimeSpan time) => time > TimeSpan.Zero ? time : TimeSpan.Zero;

    internal void Tick()
    {
        var now = world.Clock;
        var gone = now - _last;
        _last = now;

        switch (Phase)
        {
            case Phase.Paused:
                break;

            case Phase.Break:
                DuringBreak(now);
                break;

            default:
                Count(gone);
                Decide(now);
                break;
        }

        Changed?.Invoke();
    }

    private void Count(TimeSpan gone)
    {
        // The computer was asleep, or Islet was held up for that long. Nobody was looking.
        if (gone >= Away)
        {
            Rested(gone);
            return;
        }

        var idle = world.Idle;
        var locked = world.IsLocked;
        if (idle >= Away)
        {
            // Two hours of film without a touch is not two hours away from the screen.
            if (locked || world.Busy(quietToo: false) is not (Hold.FullScreen or Hold.ScreenHeldOn or Hold.Microphone))
            {
                Rested(idle);
                return;
            }
        }
        else if (locked)
        {
            return;
        }

        _used += gone;
        _usedSinceLong += gone;
    }

    private void Rested(TimeSpan away)
    {
        _used = TimeSpan.Zero;
        if (away >= LongLength) _usedSinceLong = TimeSpan.Zero;
        Phase = Phase.Counting;
        Hold = Hold.None;
    }

    private void Decide(TimeSpan now)
    {
        var isLong = Options.LongBreaks && _usedSinceLong >= LongEvery;
        if (!isLong && _used < Every)
        {
            // Also when somebody has just chosen a longer time.
            Phase = Phase.Counting;
            Hold = Hold.None;
            return;
        }

        IsLong = isLong;
        if (now < _notBefore)
        {
            Phase = Phase.Later;
            Hold = Hold.None;
            return;
        }

        Hold = world.Busy(quietToo: true);
        if (Hold != Hold.None)
        {
            Phase = Phase.Waiting;
            return;
        }

        Begin(now, asked: false);
    }

    private void Begin(TimeSpan now, bool asked)
    {
        _asked = asked;
        _notBefore = default;
        Hold = Hold.None;
        _ends = now + Length;
        _look = now + Glance;
        Phase = Phase.Break;
    }

    private void DuringBreak(TimeSpan now)
    {
        if (now >= _ends)
        {
            Done();
            return;
        }

        if (world.IsLocked)
        {
            // Gone from the screen altogether, which is the best kind.
            Done();
            return;
        }

        // A call has come in, or a film has begun: out of the way, and again afterwards.
        if (_asked || now < _look) return;
        _look = now + Glance;
        Hold = world.Busy(quietToo: true);
        if (Hold != Hold.None) Phase = Phase.Waiting;
    }

    /// <summary>It has had its time, or somebody skipped it. Either way the next one is a whole stretch away.</summary>
    private void Done()
    {
        _used = TimeSpan.Zero;
        if (IsLong) _usedSinceLong = TimeSpan.Zero;
        Phase = Phase.Counting;
        Hold = Hold.None;
        _notBefore = default;
    }

    // ---- what somebody can ask for ----

    internal void Skip()
    {
        if (Phase is Phase.Paused or Phase.Counting) return;
        Done();
        Changed?.Invoke();
    }

    internal void Later()
    {
        if (Phase is Phase.Paused or Phase.Counting) return;
        _notBefore = world.Clock + Postponed;

        // One that was asked for early becomes one that is due.
        if (_used < Every && !IsLong) _used = Every;
        if (IsLong && _usedSinceLong < LongEvery) _usedSinceLong = LongEvery;
        Phase = Phase.Later;
        Hold = Hold.None;
        Changed?.Invoke();
    }

    /// <summary>At once, whatever is going on: whoever asks knows.</summary>
    internal void Now()
    {
        if (Phase == Phase.Break) return;
        _last = world.Clock;
        IsLong = Options.LongBreaks && _usedSinceLong >= LongEvery;
        Begin(world.Clock, asked: true);
        Changed?.Invoke();
    }

    internal void Pause()
    {
        Phase = Phase.Paused;
        Hold = Hold.None;
        Changed?.Invoke();
    }

    internal void Resume()
    {
        if (Phase != Phase.Paused) return;
        _last = world.Clock;
        _notBefore = default;
        _used = _usedSinceLong = TimeSpan.Zero;
        Phase = Phase.Counting;
        Changed?.Invoke();
    }

    internal void Apply(EyeBreakOptions options)
    {
        Options = options;
        Changed?.Invoke();
    }
}
