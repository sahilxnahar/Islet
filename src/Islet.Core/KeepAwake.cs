// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Core;

/// <summary>
/// Stops Windows sleeping, dimming the screen, or starting the screensaver.
///
/// This is the documented, polite way to do it: SetThreadExecutionState tells
/// the power manager that something important is happening, and Windows keeps
/// that in its own accounting (powercfg /requests shows it). The rude ways —
/// jiggling the mouse on a timer, pressing F15 every minute, rewriting the
/// user's power plan — all have side effects that outlive the app, and the
/// power-plan one can leave a laptop awake forever if the app dies.
///
/// The flags are per-thread, so the continuous request must be made from a
/// thread that stays alive. A dedicated thread is the only reliable way to own
/// one: a thread-pool thread can be reused or retired underneath you, which
/// silently drops the request.
/// </summary>
public static partial class KeepAwake
{
    [Flags]
    private enum ExecutionState : uint
    {
        SystemRequired = 0x00000001,
        DisplayRequired = 0x00000002,
        Continuous = 0x80000000,
    }

    [LibraryImport("kernel32.dll")]
    private static partial ExecutionState SetThreadExecutionState(ExecutionState flags);

    private static readonly Lock Gate = new();
    private static Thread? _holder;
    private static ManualResetEventSlim? _stop;
    private static DateTime? _until;

    public static bool IsOn
    {
        get { lock (Gate) return _holder is not null; }
    }

    /// <summary>When the hold expires on its own, or null if it is indefinite.</summary>
    public static DateTime? Until
    {
        get { lock (Gate) return _until; }
    }

    /// <summary>Whether the screen is being held on as well as the machine.</summary>
    public static bool KeepsScreenOn { get; private set; }

    /// <summary>
    /// Starts holding the machine awake. <paramref name="duration"/> of null means
    /// until switched off. Calling it again replaces the existing hold.
    /// </summary>
    public static void On(bool keepScreenOn, TimeSpan? duration)
    {
        Off();

        lock (Gate)
        {
            KeepsScreenOn = keepScreenOn;
            _until = duration is { } d ? DateTime.Now.Add(d) : null;
            _stop = new ManualResetEventSlim(false);

            var stop = _stop;
            var deadline = duration;

            _holder = new Thread(() =>
            {
                var flags = ExecutionState.Continuous | ExecutionState.SystemRequired;
                if (keepScreenOn) flags |= ExecutionState.DisplayRequired;

                if (SetThreadExecutionState(flags) == 0)
                {
                    Log.Write("Keep awake: Windows refused the request");
                    return;
                }

                // Waiting on the event rather than sleeping means switching it off
                // is immediate instead of up to a minute later.
                stop.Wait(deadline ?? Timeout.InfiniteTimeSpan);

                // Clearing the flags releases the hold. Doing it on this same
                // thread is not optional: the state belongs to the thread.
                SetThreadExecutionState(ExecutionState.Continuous);
            })
            {
                IsBackground = true,
                Name = "Islet keep-awake",
            };

            _holder.Start();
            Log.Write($"Keep awake on (screen {(keepScreenOn ? "on" : "may sleep")}" +
                      (duration is { } t ? $", for {t.TotalMinutes:0} min)" : ", indefinite)"));
        }
    }

    public static void Off()
    {
        Thread? holder;
        ManualResetEventSlim? stop;

        lock (Gate)
        {
            if (_holder is null) return;

            holder = _holder;
            stop = _stop;
            _holder = null;
            _stop = null;
            _until = null;
        }

        stop?.Set();

        // The thread has to run its cleanup before the hold is really gone, so
        // wait briefly rather than assuming. A second is far longer than it needs.
        holder?.Join(TimeSpan.FromSeconds(1));
        stop?.Dispose();

        Log.Write("Keep awake off");
    }

    /// <summary>
    /// Drops a hold whose time is up. The holder thread wakes on its own, but the
    /// published state has to be cleared too or the UI keeps claiming it is on.
    /// </summary>
    public static void ExpireIfDue()
    {
        lock (Gate)
        {
            if (_holder is null || _until is not { } until || DateTime.Now < until) return;
        }

        Off();
    }
}
