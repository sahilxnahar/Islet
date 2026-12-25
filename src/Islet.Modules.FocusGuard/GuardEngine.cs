// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Modules.Usage;

namespace Islet.Modules.FocusGuard;

/// <summary>What a Pomodoro is doing, as far as this is concerned.</summary>
internal enum Focus
{
    /// <summary>None, or a break.</summary>
    None = 0,

    /// <summary>A block, and somebody has paused it.</summary>
    Held,

    /// <summary>It cannot be seen at the moment. A block that was on counts as held.</summary>
    Hidden,

    Running,
}

internal enum Said
{
    /// <summary>One is in front. What about it?</summary>
    Offer = 0,

    /// <summary>It was put away, because that is what was chosen.</summary>
    PutAway,

    /// <summary>It should have been, and it is still there.</summary>
    WouldNot,
}

internal sealed record Saying(Said What, ProgramId About, IntPtr Window);

/// <summary>
/// All of the rules, with no window, timer or Windows in it.
///
/// There is a <see cref="IGuardWorld"/> only while a block is on. Before and after there is
/// nothing listening to anything.
/// </summary>
internal sealed class GuardEngine(Func<IGuardWorld> open, FocusGuardOptions options) : IDisposable
{
    internal static readonly TimeSpan LaterFor = TimeSpan.FromMinutes(5);

    /// <summary>
    /// A letter typed as a window goes away ends up in the next one, so it waits for a pause
    /// in the keys and the mouse.
    /// </summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(0.6);

    /// <summary>Without a pause for this long it asks, and still puts it away at the first one.</summary>
    internal static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(3);

    internal static readonly TimeSpan SaidFor = TimeSpan.FromSeconds(8);

    /// <summary>Windows is asked, not told, and the window does the rest in its own time.</summary>
    internal static readonly TimeSpan GoneBy = TimeSpan.FromSeconds(1);

    /// <summary>A program that comes back this often by itself is not argued with. It is asked about instead.</summary>
    internal const int MostTimes = 3;

    internal static readonly TimeSpan MostTimesWithin = TimeSpan.FromSeconds(30);

    /// <summary>How soon to look again whether a call or a film is over. Nothing says so by itself.</summary>
    internal static readonly TimeSpan HeldLook = TimeSpan.FromSeconds(15);

    /// <summary>The same while a notice is up, because one that is up when a film goes full screen is in its way.</summary>
    internal static readonly TimeSpan ShownLook = TimeSpan.FromSeconds(3);

    private readonly HashSet<string> _allowed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TimeSpan> _later = new(StringComparer.Ordinal);
    private readonly HashSet<string> _wouldNot = new(StringComparer.Ordinal);
    private readonly List<(string Key, TimeSpan At)> _times = [];

    private FocusGuardOptions _options = options;
    private IGuardWorld? _world;
    private TimeSpan? _ends;
    private Focus _focus;
    private TimeSpan _focusLeft;
    private bool _stoodDown;
    private TimeSpan? _waitingSince;
    private (IntPtr Window, ProgramId About, TimeSpan At)? _check;
    private TimeSpan _saidUntil;

    /// <summary>Anything below is different.</summary>
    internal event Action? Changed;

    /// <summary>A block started here ran its time.</summary>
    internal event Action? Finished;

    internal Saying? Saying { get; private set; }

    /// <summary>Why the program in front is left alone, when it is one of the chosen.</summary>
    internal Hold Hold { get; private set; }

    /// <summary>A block is on, and chosen programs are looked out for.</summary>
    internal bool IsWatching => _ends is not null || (_focus == Focus.Running && !_stoodDown);

    /// <summary>There is something to stop.</summary>
    internal bool CanStop => _ends is not null || (_focus != Focus.None && !_stoodDown);

    internal bool IsOwn => _ends is not null;

    /// <summary>Stopped here, while the Pomodoro block goes on.</summary>
    internal bool IsStoodDown => _stoodDown && _focus != Focus.None;

    /// <summary>What is left of a block started here.</summary>
    internal TimeSpan? Left => _ends is { } ends && _world is { } world ? Later(ends - world.Now.Elapsed, TimeSpan.Zero) : null;

    internal bool HasWorld => _world is not null;

    // ---- blocks ----

    internal void StartOwn(TimeSpan length)
    {
        if (length <= TimeSpan.Zero) return;
        if (!CanStop) Forget();
        _stoodDown = false;
        Open();
        _ends = _world!.Now.Elapsed + length;
        Look();
        Changed?.Invoke();
    }

    /// <summary>Always possible, and at once. A Pomodoro goes on by itself, without this.</summary>
    internal void Stop()
    {
        if (!CanStop) return;
        _ends = null;
        _stoodDown = _focus != Focus.None;
        Settle();
    }

    /// <summary>Told as often as anybody likes. Only a difference matters.</summary>
    internal void Follow(Focus focus, TimeSpan left)
    {
        if (focus == Focus.Hidden)
        {
            if (_focus == Focus.None) return;
            focus = Focus.Held;
        }

        // More time left than before is another block, whatever was missed in between.
        var another = focus == Focus.Running && left > _focusLeft + TimeSpan.FromSeconds(2);
        if (focus == Focus.Running) _focusLeft = left;
        if (focus == Focus.None) _focusLeft = TimeSpan.Zero;
        if (focus == _focus && !another) return;

        _focus = focus;
        if (focus == Focus.None || another)
        {
            _stoodDown = false;
            if (_ends is null) Forget();
        }

        Settle();
    }

    internal void Apply(FocusGuardOptions options)
    {
        _options = options;
        Look();
        Changed?.Invoke();
    }

    // ---- answers ----

    /// <summary>Puts away the one that is asked about, if it is still what was asked about.</summary>
    internal void BackToWork()
    {
        if (Saying is not { What: Said.Offer or Said.WouldNot } saying || _world is not { } world) return;
        var front = world.Front();
        Say(null);

        // Islet's palette may be in front of it. Anything else, and somebody has gone on already.
        if (front is { IsIslet: false } && front.Value.Window != saying.Window) return;
        Hold = world.Busy(new InFront(saying.Window, saying.About));
        if (Hold == Hold.None)
        {
            if (world.PutAway(saying.Window, saying.About.Key)) _check = (saying.Window, saying.About, world.Now.Elapsed + GoneBy);
            else WouldNot(saying.About, saying.Window);
        }

        Plan();
        Changed?.Invoke();
    }

    internal void FiveMinutes()
    {
        if (Saying is not { } saying || _world is not { } world) return;
        _later[saying.About.Key] = world.Now.Elapsed + LaterFor;
        Let(world, saying);
    }

    internal void Allow()
    {
        if (Saying is not { } saying || _world is not { } world) return;
        _allowed.Add(saying.About.Key);
        Let(world, saying);
    }

    /// <summary>Takes the notice away and leaves everything as it is. It comes again with the program.</summary>
    internal void Close() => Say(null);

    private void Let(IGuardWorld world, Saying saying)
    {
        Say(null);
        _check = null;
        if (saying.What == Said.PutAway) world.BringBack(saying.Window);
        Look();
    }

    // ---- looking ----

    private void Look()
    {
        if (_world is not { } world) return;
        var now = world.Now.Elapsed;
        if (_ends is { } ends && now >= ends)
        {
            _ends = null;
            Settle();
            if (!IsWatching) Finished?.Invoke();
            return;
        }

        foreach (var key in _later.Where(l => now >= l.Value).Select(static l => l.Key).ToList()) _later.Remove(key);
        if (Saying is { What: Said.PutAway } && now >= _saidUntil) Say(null);

        var front = world.Front();
        if (_check is { } check && now >= check.At)
        {
            _check = null;
            if (front?.Window == check.Window && !world.IsAway(check.Window))
            {
                WouldNot(check.About, check.Window);
            }
        }

        // Islet in front is somebody answering, with the palette or on the page.
        if (front is { IsIslet: true })
        {
        }
        else if (front is { } one && IsGuarded(one.Program.Key))
        {
            Consider(world, one, now);
        }
        else
        {
            _waitingSince = null;
            if (Saying is { What: not Said.PutAway }) Say(null);
            if (Hold != Hold.None)
            {
                Hold = Hold.None;
                Changed?.Invoke();
            }
        }

        Plan();
    }

    /// <summary>For the rest of the block there is no trying again, only asking.</summary>
    private void WouldNot(ProgramId about, IntPtr window)
    {
        _wouldNot.Add(about.Key);
        Say(new Saying(Said.WouldNot, about, window));
    }

    private bool IsGuarded(string key) =>
        _options.Has(key) && !Surfaces.IsOffLimits(key) && !_allowed.Contains(key) && !_later.ContainsKey(key);

    private void Consider(IGuardWorld world, InFront front, TimeSpan now)
    {
        // It is on its way out already.
        if (_check is { } check && check.Window == front.Window) return;

        var hold = world.Busy(front);
        if (hold != Hold)
        {
            Hold = hold;
            Changed?.Invoke();
        }

        if (hold != Hold.None)
        {
            _waitingSince = null;
            Say(null);
            return;
        }

        var key = front.Program.Key;
        _times.RemoveAll(t => now - t.At > MostTimesWithin);
        if (_options.Strict && !_wouldNot.Contains(key) && _times.Count(t => t.Key == key) < MostTimes)
        {
            if (world.Now.Idle >= Pause)
            {
                _waitingSince = null;
                if (world.PutAway(front.Window, key))
                {
                    _times.Add((key, now));
                    _saidUntil = now + SaidFor;
                    _check = (front.Window, front.Program, now + GoneBy);
                    Say(new Saying(Said.PutAway, front.Program, front.Window));
                    return;
                }

                WouldNot(front.Program, front.Window);
                return;
            }

            _waitingSince ??= now;
            if (now - _waitingSince < LongestWait) return;
        }

        // Not said again for the same window, and what would not go away stays said.
        if (Saying is { What: Said.Offer or Said.WouldNot } said && said.Window == front.Window) return;
        Say(new Saying(_wouldNot.Contains(key) ? Said.WouldNot : Said.Offer, front.Program, front.Window));
    }

    /// <summary>When to look again without having been told to. Mostly never.</summary>
    private void Plan()
    {
        if (_world is not { } world) return;
        var now = world.Now.Elapsed;
        TimeSpan? next = null;
        if (_ends is { } ends) Sooner(ends - now);
        if (_later.Count > 0) Sooner(_later.Values.Min() - now);
        if (_check is { } check) Sooner(check.At - now);
        if (Saying is { What: Said.PutAway }) Sooner(_saidUntil - now);
        if (Saying is { What: not Said.PutAway }) Sooner(ShownLook);
        if (Hold != Hold.None) Sooner(HeldLook);
        if (_waitingSince is not null) Sooner(TimeSpan.FromSeconds(0.25));
        world.WakeAfter(next is { } wait ? Later(wait, TimeSpan.FromMilliseconds(50)) : null);

        void Sooner(TimeSpan other)
        {
            if (next is null || other < next) next = other;
        }
    }

    // ---- between blocks ----

    private void Settle()
    {
        if (!CanStop && _focus == Focus.None) Forget();
        if (IsWatching)
        {
            Open();
            Look();
        }
        else
        {
            Shut();
        }

        Changed?.Invoke();
    }

    private void Forget()
    {
        _allowed.Clear();
        _later.Clear();
        _wouldNot.Clear();
        _times.Clear();
    }

    private void Open()
    {
        if (_world is not null) return;
        _world = open();
        _world.Fronted += Look;
        _world.Woke += Look;
    }

    private void Shut()
    {
        if (_world is null) return;
        _world.Fronted -= Look;
        _world.Woke -= Look;
        _world.Dispose();
        _world = null;
        Hold = Hold.None;
        _waitingSince = null;
        _check = null;
        Say(null);
    }

    private void Say(Saying? saying)
    {
        if (saying == Saying) return;
        Saying = saying;
        Changed?.Invoke();
    }

    private static TimeSpan Later(TimeSpan a, TimeSpan b) => a > b ? a : b;

    public void Dispose()
    {
        _ends = null;
        _focus = Focus.None;
        Shut();
        Forget();
    }
}
