// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>One synthesised key event.</summary>
/// <param name="VirtualKey">The key.</param>
/// <param name="Down">True for a press, false for a release.</param>
/// <param name="Extended">
/// Whether it is an extended key. Both Windows keys are, as are the right-hand
/// modifiers and the arrow cluster; getting this wrong sends a key that looks
/// right in a spy tool and is ignored by half of Windows.
/// </param>
internal readonly record struct KeyStroke(ushort VirtualKey, bool Down, bool Extended);

/// <summary>
/// Sends synthesised keystrokes, on a thread of its own.
///
/// <para><b>The thread is not an optimisation.</b> Measured on this machine, and
/// it cost four unkillable processes and a restart to establish: calling
/// <c>SendInput</c> from the thread that owns a low-level hook, while that thread
/// is inside a hook callback and therefore not pumping, deadlocks inside the
/// kernel. The process cannot be killed — not by <c>TerminateProcess</c>, not by
/// <c>Stop-Process -Force</c> — its hook stays in the system chain, and from that
/// moment every injected mouse event on the machine blocks for every program until
/// a restart. <see cref="WheelInjector"/> says the same thing at greater length
/// and for the same reason.</para>
///
/// <para>So nothing here is ever called from a hook callback except
/// <see cref="Queue(KeyStroke)"/>, which only puts an item on a queue.</para>
///
/// <para><b>Order is the whole contract.</b> The super key swallows a press and
/// sends two in its place — the Windows key it held back, then the key that was
/// actually pressed — and those must arrive in that order or Win+E types an E. One
/// thread takes items off one queue, so they do.</para>
/// </summary>
internal sealed class KeyInjector : IDisposable
{
    /// <summary>
    /// How many keystrokes may be waiting. A backlog means something is wrong, and
    /// a keystroke that arrives late is worse than one that never arrives: past
    /// this, strokes are dropped and counted.
    /// </summary>
    internal const int QueueLimit = 64;

    private readonly BlockingCollection<KeyStroke> _queue =
        new(new ConcurrentQueue<KeyStroke>(), QueueLimit);

    private readonly Thread _thread;
    private bool _disposed;

    internal KeyInjector()
    {
        _thread = new Thread(Pump)
        {
            IsBackground = true,
            Name = "Islet key injector",

            // Above normal: this thread stands between a key press and the letter
            // appearing, and a keystroke that arrives visibly late is the one
            // complaint the super key could plausibly attract.
            Priority = ThreadPriority.AboveNormal,
        };

        _thread.Start();
    }

    internal long SentCount { get; private set; }

    internal long FailedCount { get; private set; }

    internal long DroppedCount { get; private set; }

    /// <summary>
    /// Queues one keystroke. Safe from a hook callback: it never blocks and
    /// allocates nothing beyond the queue node.
    /// </summary>
    internal bool Queue(KeyStroke stroke)
    {
        if (_disposed) return false;

        try
        {
            if (_queue.TryAdd(stroke)) return true;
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
    /// Queues a whole chord, press order then release order. All or nothing: a
    /// chord half of which was queued would leave a modifier held down, which is
    /// the worst failure this class has available to it, so the room is checked
    /// before anything goes in.
    /// </summary>
    internal bool QueueChord(ReadOnlySpan<ushort> modifiers, ushort key)
    {
        if (_disposed) return false;
        if (_queue.Count + (modifiers.Length * 2) + 2 > QueueLimit) { DroppedCount++; return false; }

        foreach (var modifier in modifiers)
        {
            if (!Queue(new KeyStroke(modifier, true, IsExtended(modifier)))) return false;
        }

        if (!Queue(new KeyStroke(key, true, IsExtended(key)))) return false;
        if (!Queue(new KeyStroke(key, false, IsExtended(key)))) return false;

        // Released in reverse, as a hand would.
        for (var i = modifiers.Length - 1; i >= 0; i--)
        {
            if (!Queue(new KeyStroke(modifiers[i], false, IsExtended(modifiers[i])))) return false;
        }

        return true;
    }

    /// <summary>
    /// Whether Windows considers a key extended. The list is short and it matters:
    /// the Windows keys, the right-hand Alt and Control, the navigation cluster
    /// and the numeric-keypad divide.
    /// </summary>
    internal static bool IsExtended(ushort virtualKey) => virtualKey switch
    {
        NativeMethods.VkLwin or NativeMethods.VkRwin => true,
        NativeMethods.VkRcontrol or NativeMethods.VkRmenu => true,
        0x21 or 0x22 or 0x23 or 0x24 => true,                 // PgUp PgDn End Home
        0x25 or 0x26 or 0x27 or 0x28 => true,                 // arrows
        0x2D or 0x2E => true,                                 // Insert Delete
        0x90 or 0x6F => true,                                 // NumLock, NumPad divide
        _ => false,
    };

    private void Pump()
    {
        try
        {
            foreach (var stroke in _queue.GetConsumingEnumerable())
            {
                if (Send(stroke)) SentCount++;
                else FailedCount++;
            }
        }
        catch (Exception ex)
        {
            // This thread is nobody's child: an exception escaping it takes the
            // process with it.
            Log.Write($"input: key injector stopped ({ex.GetType().Name}: {ex.Message})");
        }
    }

    private static bool Send(KeyStroke stroke)
    {
        var flags = 0u;
        if (!stroke.Down) flags |= NativeMethods.KeyeventfKeyup;
        if (stroke.Extended) flags |= NativeMethods.KeyeventfExtendedkey;

        var inputs = new NativeMethods.Input[1];
        inputs[0].type = NativeMethods.InputKeyboard;
        inputs[0].u.ki = new NativeMethods.KeybdInput
        {
            wVk = stroke.VirtualKey,
            dwFlags = flags,
            dwExtraInfo = InjectionMark.Value,
        };

        return NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.Input>()) == 1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _queue.CompleteAdding();

        // Not joined, for the same reason WheelInjector is not: if SendInput is
        // wedged — a state this machine has genuinely been in — joining here would
        // hang whoever switched the module off.
        _queue.Dispose();
    }
}
