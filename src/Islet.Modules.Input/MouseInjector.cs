// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// Sends every mouse event this module synthesises — replacement wheel notches,
/// the glide that smooth scrolling is made of, and the middle click a trackpad
/// does not have — on a thread of its own.
///
/// <para><b>Why not straight from the hook callback.</b> It is the obvious place
/// and it was the first thing tried. Two things argue against it, and the second
/// one is not theoretical.</para>
///
/// <para>Windows removes a low-level hook whose callback overruns
/// <c>LowLevelHooksTimeout</c> — 300 ms by default — and it does so silently, so
/// the symptom is a feature that simply stops working with nothing in any log.
/// Anything that can block therefore does not belong in the callback. This is the
/// same conclusion <c>Islet.Modules.TextReplace</c> reached, which is why its
/// typing happens on <c>TextInjector</c>'s thread rather than in its hook.</para>
///
/// <para>And <c>SendInput</c> genuinely can block. Measured on this machine: a
/// process that calls <c>SendInput</c> from the thread owning a WH_MOUSE_LL hook
/// while that thread is not pumping deadlocks against its own hook, and the stuck
/// thread survives <c>TerminateProcess</c>. Its hook then stays in the system's
/// chain, and from that moment every injected mouse event on the machine blocks —
/// for every process, until a restart. The probe's <c>sendinput</c> mode exists to
/// detect exactly that state.</para>
///
/// <para>So the callback does its arithmetic, drops a replacement in here and
/// returns. The cost is that the replacement goes out a fraction of a millisecond
/// later than the event it replaces; for scrolling that is not perceptible, and
/// order between replacements is preserved because there is only ever one thread
/// taking them off the queue.</para>
///
/// <para><b>The glide.</b> Smooth scrolling is this thread doing a second job. A
/// scroll handed to <see cref="Glide"/> is added to a running total rather than
/// sent, and the thread pays that total off a fraction at a time on a fixed tick
/// until it is gone. Overlapping scrolls merge into the one total, so a fast flick
/// of the wheel does not queue up half a second of movement after the fingers have
/// stopped — which is the failure every "expand one notch into eight scheduled
/// events" design has. See <see cref="ScrollShaper"/> for the arithmetic, which is
/// pure and checked; this file is only the clock and the syscall.</para>
/// </summary>
internal sealed class MouseInjector : IDisposable
{
    /// <summary>
    /// How many events may be waiting. A backlog means something is already wrong,
    /// and a scroll that arrives late is worse than one that never arrives: past
    /// this, events are dropped and counted rather than queued.
    /// </summary>
    internal const int QueueLimit = 64;

    /// <summary>How long the thread idles for between checks when nothing is owed.</summary>
    private const int IdleWaitMs = 50;

    private readonly BlockingCollection<(uint Flags, uint Data)> _queue =
        new(new ConcurrentQueue<(uint, uint)>(), QueueLimit);

    private readonly ManualResetEventSlim _wake = new(false);
    private readonly Thread _thread;

    private int _pendingVertical;
    private int _pendingHorizontal;
    private long _glideStartedMs;
    private volatile bool _disposed;

    internal MouseInjector()
    {
        _thread = new Thread(Pump)
        {
            IsBackground = true,
            Name = "Islet mouse injector",

            // Above normal: this thread stands between a scroll and the screen
            // moving, and a scroll that stutters under load is the one complaint
            // this feature could plausibly attract.
            Priority = ThreadPriority.AboveNormal,
        };

        _thread.Start();
    }

    /// <summary>How often the glide pays out. Clamped by <see cref="ScrollShaper"/>.</summary>
    internal int TickMs { get; set; } = ScrollShaper.DefaultTickMs;

    /// <summary>The share of what is outstanding paid on each tick.</summary>
    internal int DrainPercent { get; set; } = ScrollShaper.DefaultDrainPercent;

    /// <summary>
    /// Glide in fractions of a notch rather than whole ones. Off, and see
    /// <see cref="ScrollShaper.NotchStep"/> for the measurement behind that: a
    /// fine glide is the real thing in applications that measure the wheel and
    /// scrolls many times too far in the ones that only count it.
    /// </summary>
    internal bool FineSteps { get; set; }

    /// <summary>How long a whole-notch glide leaves between notches.</summary>
    internal int NotchGapMs { get; set; } = ScrollShaper.DefaultNotchGapMs;

    /// <summary>Events that went out.</summary>
    internal long SentCount { get; private set; }

    /// <summary>Events SendInput refused.</summary>
    internal long FailedCount { get; private set; }

    /// <summary>Events dropped because the queue was full.</summary>
    internal long DroppedCount { get; private set; }

    /// <summary>Scrolls that were turned into a glide rather than sent whole.</summary>
    internal long GlidedCount { get; private set; }

    /// <summary>What the glide still owes, for the settings page.</summary>
    internal int Outstanding => Math.Abs(Volatile.Read(ref _pendingVertical)) +
                                Math.Abs(Volatile.Read(ref _pendingHorizontal));

    /// <summary>
    /// Queues one wheel event to go out as it is. Called from the hook callback, so
    /// it never blocks and never allocates beyond the queue node.
    /// </summary>
    internal bool Queue(int delta, bool horizontal) =>
        QueueRaw(horizontal ? NativeMethods.MouseeventfHwheel : NativeMethods.MouseeventfWheel,
            unchecked((uint)delta));

    /// <summary>
    /// Queues one button event — the middle click a trackpad does not have. Same
    /// thread, same order and the same mark as a wheel event, for the same reasons.
    /// </summary>
    internal bool QueueButton(uint flags, uint data = 0) => QueueRaw(flags, data);

    private bool QueueRaw(uint flags, uint data)
    {
        if (_disposed) return false;

        try
        {
            if (_queue.TryAdd((flags, data)))
            {
                _wake.Set();
                return true;
            }
        }
        catch (InvalidOperationException)
        {
            // Completed while we were adding; the module is stopping.
            return false;
        }

        DroppedCount++;
        return false;
    }

    /// <summary>
    /// Adds a scroll to the glide instead of sending it. Called from the hook
    /// callback: one interlocked exchange and a set, nothing that can block.
    /// </summary>
    internal bool Glide(int delta, bool horizontal, long nowMs)
    {
        if (_disposed || delta == 0) return false;

        // Compare-and-swap rather than a plain add: Accumulate has a rule about a
        // scroll the other way replacing the glide rather than adding to it, and a
        // read-modify-write of a field another thread also writes has to be atomic
        // for that rule to hold.
        if (horizontal) Merge(ref _pendingHorizontal, delta);
        else Merge(ref _pendingVertical, delta);

        if (Interlocked.Read(ref _glideStartedMs) == 0)
            Interlocked.Exchange(ref _glideStartedMs, nowMs);

        GlidedCount++;
        _wake.Set();
        return true;
    }

    private static void Merge(ref int pending, int delta)
    {
        while (true)
        {
            var current = Volatile.Read(ref pending);
            var next = ScrollShaper.Accumulate(current, delta);
            if (Interlocked.CompareExchange(ref pending, next, current) == current) return;
        }
    }

    /// <summary>Throws away anything still owed. Used when smooth scrolling is switched off.</summary>
    internal void ClearGlide()
    {
        Interlocked.Exchange(ref _pendingVertical, 0);
        Interlocked.Exchange(ref _pendingHorizontal, 0);
        Interlocked.Exchange(ref _glideStartedMs, 0);
    }

    private void Pump()
    {
        try
        {
            while (!_disposed)
            {
                // Anything asked for whole goes first and in order: an inverted
                // notch must not be overtaken by a glide tick.
                while (_queue.TryTake(out var item))
                {
                    if (Send(item.Flags, item.Data)) SentCount++;
                    else FailedCount++;
                }

                if (_disposed) break;

                if (StepGlide())
                {
                    Thread.Sleep(ScrollShaper.ClampTick(FineSteps ? TickMs : NotchGapMs));
                    continue;
                }

                // Nothing owed. Wait to be woken, with a timeout so a missed set
                // costs 50 ms rather than the rest of the session.
                _wake.Wait(IdleWaitMs);
                _wake.Reset();
            }
        }
        catch (Exception ex)
        {
            // This thread is nobody's child: an exception escaping it takes the
            // process with it, and what it does is a convenience.
            Log.Write($"input: mouse injector stopped ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>One tick of the glide. True when something was owed and paid.</summary>
    private bool StepGlide()
    {
        var startedMs = Interlocked.Read(ref _glideStartedMs);
        var overrun = FineSteps && startedMs != 0 &&
                      Environment.TickCount64 - startedMs > ScrollShaper.GlideCutoffMs;

        var paid = StepOne(ref _pendingVertical, horizontal: false, overrun);
        paid |= StepOne(ref _pendingHorizontal, horizontal: true, overrun);

        if (!paid) Interlocked.Exchange(ref _glideStartedMs, 0);
        return paid;
    }

    private bool StepOne(ref int pending, bool horizontal, bool overrun)
    {
        var current = Volatile.Read(ref pending);
        if (current == 0) return false;

        // Past the cutoff the rest is paid at once. A geometric drain never quite
        // reaches zero, and a page still creeping half a second after the wheel
        // stopped reads as a fault rather than as momentum.
        var step = overrun
            ? current
            : FineSteps
                ? ScrollShaper.DrainStep(current, DrainPercent)
                : ScrollShaper.NotchStep(current);
        Interlocked.Add(ref pending, -step);

        var flags = horizontal ? NativeMethods.MouseeventfHwheel : NativeMethods.MouseeventfWheel;
        if (Send(flags, unchecked((uint)step))) SentCount++;
        else FailedCount++;

        return true;
    }

    /// <summary>
    /// One event, marked as ours. No position is given, so it lands on the window
    /// under the pointer — the same window the original was going to.
    /// </summary>
    private static bool Send(uint flags, uint data)
    {
        var inputs = new NativeMethods.Input[1];
        inputs[0].type = NativeMethods.InputMouse;
        inputs[0].u.mi = new NativeMethods.MouseInput
        {
            mouseData = data,
            dwFlags = flags,
            dwExtraInfo = InjectionMark.Value,
        };

        return NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.Input>()) == 1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        ClearGlide();
        _queue.CompleteAdding();

        // Woken rather than joined, and not disposed. If SendInput is wedged —
        // which is a state this machine has actually been in — joining here would
        // hang whoever switched the module off, and disposing the gate under a
        // thread still waiting on it would throw inside that thread.
        _wake.Set();
        _queue.Dispose();
    }
}
