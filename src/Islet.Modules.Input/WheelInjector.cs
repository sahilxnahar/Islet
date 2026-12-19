// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// Sends the replacement wheel events, on a thread of its own.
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
/// </summary>
internal sealed class WheelInjector : IDisposable
{
    /// <summary>
    /// How many replacements may be waiting. A backlog means something is already
    /// wrong, and a scroll that arrives late is worse than one that never arrives:
    /// past this, events are dropped and counted rather than queued.
    /// </summary>
    internal const int QueueLimit = 64;

    private readonly BlockingCollection<(int Delta, bool Horizontal)> _queue =
        new(new ConcurrentQueue<(int, bool)>(), QueueLimit);

    private readonly Thread _thread;
    private bool _disposed;

    internal WheelInjector()
    {
        _thread = new Thread(Pump)
        {
            IsBackground = true,
            Name = "Islet wheel injector",

            // Above normal: this thread stands between a scroll and the screen
            // moving, and a scroll that stutters under load is the one complaint
            // this feature could plausibly attract.
            Priority = ThreadPriority.AboveNormal,
        };

        _thread.Start();
    }

    /// <summary>Replacements that went out.</summary>
    internal long SentCount { get; private set; }

    /// <summary>Replacements SendInput refused.</summary>
    internal long FailedCount { get; private set; }

    /// <summary>Replacements dropped because the queue was full.</summary>
    internal long DroppedCount { get; private set; }

    /// <summary>
    /// Queues one replacement. Called from the hook callback, so it never blocks
    /// and never allocates beyond the queue node.
    /// </summary>
    internal bool Queue(int delta, bool horizontal)
    {
        if (_disposed) return false;

        try
        {
            if (_queue.TryAdd((delta, horizontal))) return true;
        }
        catch (InvalidOperationException)
        {
            // Completed while we were adding; the module is stopping.
            return false;
        }

        DroppedCount++;
        return false;
    }

    private void Pump()
    {
        try
        {
            foreach (var (delta, horizontal) in _queue.GetConsumingEnumerable())
            {
                if (Send(delta, horizontal)) SentCount++;
                else FailedCount++;
            }
        }
        catch (Exception ex)
        {
            // This thread is nobody's child: an exception escaping it takes the
            // process with it, and what it does is a convenience.
            Log.Write($"input: wheel injector stopped ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>
    /// One wheel event, marked as ours. No position is given, so it lands on the
    /// window under the pointer — the same window the original was going to.
    /// </summary>
    private static bool Send(int delta, bool horizontal)
    {
        var inputs = new NativeMethods.Input[1];
        inputs[0].type = NativeMethods.InputMouse;
        inputs[0].u.mi = new NativeMethods.MouseInput
        {
            mouseData = unchecked((uint)delta),
            dwFlags = horizontal ? NativeMethods.MouseeventfHwheel : NativeMethods.MouseeventfWheel,
            dwExtraInfo = ScrollInverter.Signature,
        };

        return NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.Input>()) == 1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _queue.CompleteAdding();

        // Not joined. If SendInput is wedged — which is a state this machine has
        // actually been in — joining here would hang whoever switched the module
        // off, which is the last thing a module being switched off should do.
        _queue.Dispose();
    }
}
