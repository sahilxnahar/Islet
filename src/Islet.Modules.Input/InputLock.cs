// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>How a lock ended.</summary>
internal enum LockOutcome
{
    /// <summary>The hooks would not install. Nothing was ever locked.</summary>
    NotStarted = 0,

    /// <summary>The timer ran out, which is the ordinary way.</summary>
    Expired = 1,

    /// <summary>Somebody pressed the escape sequence.</summary>
    Escaped = 2,

    /// <summary>Something threw. Input was given back on the way out.</summary>
    Faulted = 3,

    /// <summary>The watchdog ended it because nothing else had.</summary>
    WatchdogReleased = 4,
}

/// <summary>
/// Locks the keyboard, the mouse and the trackpad for a fixed number of seconds so
/// that the screen can be wiped.
///
/// <para><b>Why hooks and not BlockInput.</b> <c>BlockInput</c> is the API for
/// this and it does not work here: measured on this machine it returns FALSE from
/// an ordinary process, and the documentation agrees that it needs UIAccess or
/// better. So everything is swallowed in a low-level keyboard hook and a low-level
/// mouse hook instead, which need no rights at all.</para>
///
/// <para><b>Why this is dangerous and what is done about it.</b> A bug in here
/// locks somebody out of their own computer. There are four independent ways out,
/// and they do not share a failure:</para>
///
/// <list type="number">
/// <item><b>The hooks themselves check the deadline.</b> Every swallowed event
/// first asks whether the time is up, so the lock cannot outlive its deadline by
/// more than one keystroke even if every timer in the process has stopped.</item>
/// <item><b>A timer on the UI thread</b> ends it at the deadline in the ordinary
/// case, and draws the countdown while it does.</item>
/// <item><b>A watchdog thread</b> of its own, which owes nothing to the dispatcher,
/// unhooks directly a second after the deadline if nothing else has.</item>
/// <item><b>try/finally.</b> The whole locked period is lexically inside one try,
/// so an exception anywhere — in a timer tick, in the panel, in Windows — lands in
/// the finally that unhooks.</item>
/// </list>
///
/// <para>That last one is why <see cref="Run"/> blocks on a nested dispatcher
/// frame rather than returning and leaving a timer to clean up. A lock that is
/// held across a method boundary has no finally covering it; one held inside a
/// frame does. The thread goes on pumping messages throughout, which it must —
/// a low-level hook whose thread stops pumping is removed by Windows.</para>
/// </summary>
internal sealed class InputLock : IDisposable
{
    /// <summary>
    /// How long after the deadline the watchdog waits before taking over. Long
    /// enough that it never races the ordinary path, short enough that nobody is
    /// left wondering.
    /// </summary>
    internal const int WatchdogGraceMs = 1000;

    private readonly NativeMethods.HookProc _keyboardProc;
    private readonly NativeMethods.HookProc _mouseProc;
    private readonly EscapeSequence _escape = new();

    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;

    private long _deadlineMs;
    private volatile bool _finishing;
    private LockOutcome _outcome;
    private DispatcherFrame? _frame;
    private bool _disposed;

    internal InputLock()
    {
        _keyboardProc = KeyboardCallback;
        _mouseProc = MouseCallback;
    }

    /// <summary>True while input is being swallowed.</summary>
    internal bool IsLocked => _keyboardHook != IntPtr.Zero || _mouseHook != IntPtr.Zero;

    /// <summary>How many events were swallowed, for the checks and the log.</summary>
    internal long SwallowedCount { get; private set; }

    /// <summary>Raised on the UI thread every time the countdown should be redrawn.</summary>
    internal event EventHandler<Countdown>? Tick;

    /// <summary>Raised when the escape sequence makes progress, so the panel can show it.</summary>
    internal event EventHandler<int>? EscapeProgress;

    /// <summary>
    /// For the checks only: run after the hooks are installed and before the frame
    /// is pushed. Throwing from here is how the crash path is exercised — the
    /// point being to prove that input comes back when it happens.
    /// </summary>
    internal Action? AfterInstallForTests { get; set; }

    /// <summary>
    /// Locks input for <paramref name="seconds"/> and does not return until it is
    /// unlocked again. Must be called on a thread with a message pump.
    /// </summary>
    internal LockOutcome Run(int seconds) => RunMilliseconds(Countdown.Clamp(seconds) * 1000);

    /// <summary>
    /// The same thing without the clamp to whole seconds. Exists for the checks,
    /// which have to prove that a lock really does expire on its own — and the
    /// shortest lock the module offers is five seconds, which is five seconds of
    /// somebody's keyboard to prove a point. At 600 ms the proof is the same.
    /// </summary>
    internal LockOutcome RunMilliseconds(int totalMs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsLocked) return LockOutcome.NotStarted;

        var countdown = new Countdown(Environment.TickCount64, Math.Max(1, totalMs));

        _escape.Reset();
        _finishing = false;
        _outcome = LockOutcome.Expired;
        _deadlineMs = countdown.DeadlineMs;
        SwallowedCount = 0;

        if (!Install())
        {
            Release();
            return LockOutcome.NotStarted;
        }

        DispatcherTimer? timer = null;
        Thread? watchdog = null;

        try
        {
            AfterInstallForTests?.Invoke();

            timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(100),
            };

            timer.Tick += (_, _) =>
            {
                var now = Environment.TickCount64;
                Tick?.Invoke(this, countdown);
                if (countdown.IsOver(now)) Finish(LockOutcome.Expired);
            };

            timer.Start();
            Tick?.Invoke(this, countdown);

            // Owes nothing to the dispatcher, so it still fires if the UI thread is
            // wedged — which is precisely the case the other three ways out miss.
            watchdog = new Thread(() =>
            {
                var waitMs = Math.Max(0, _deadlineMs + WatchdogGraceMs - Environment.TickCount64);
                Thread.Sleep((int)Math.Min(waitMs, int.MaxValue));

                if (!IsLocked) return;

                Log.Write("input: cleaning-mode watchdog released the lock");
                _outcome = LockOutcome.WatchdogReleased;
                ReleaseHooks();
                _finishing = true;

                // The frame is told to stop as well, but the hooks are already gone
                // by this point: the machine is usable whether or not this lands.
                var frame = _frame;
                if (frame is not null) frame.Continue = false;
            })
            {
                IsBackground = true,
                Name = "Islet cleaning watchdog",
            };

            watchdog.Start();

            _frame = new DispatcherFrame();
            Dispatcher.PushFrame(_frame);

            return _outcome;
        }
        catch (Exception ex)
        {
            Log.Write($"input: cleaning mode faulted ({ex.GetType().Name}: {ex.Message}); input released");
            _outcome = LockOutcome.Faulted;
            throw;
        }
        finally
        {
            // Unconditional, and first. Everything else here is tidiness; this is
            // the difference between a bug and a person who cannot use their
            // computer.
            Release();

            timer?.Stop();
            _frame = null;

            // Not joined. It is a background thread that does nothing but sleep,
            // and waiting up to a second for it on the way out of a lock would be
            // a freeze nobody asked for.
            _ = watchdog;
        }
    }

    /// <summary>Ends a running lock early, from the UI thread.</summary>
    internal void Cancel() => Finish(LockOutcome.Escaped);

    private void Finish(LockOutcome outcome)
    {
        if (_finishing) return;
        _finishing = true;
        _outcome = outcome;

        // Give input back here rather than waiting for the frame to unwind: there
        // is no reason for the keyboard to stay dead for the length of a render.
        ReleaseHooks();

        var frame = _frame;
        if (frame is not null) frame.Continue = false;
    }

    private bool Install()
    {
        var module = NativeMethods.GetModuleHandle(IntPtr.Zero);

        _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WhKeyboardLl, _keyboardProc, module, 0);
        if (_keyboardHook == IntPtr.Zero)
        {
            Log.Write($"input: cleaning mode could not hook the keyboard " +
                      $"(Win32 error {Marshal.GetLastWin32Error()}); nothing was locked");
            return false;
        }

        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WhMouseLl, _mouseProc, module, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            // Half a lock is worse than none: the keyboard would be dead and the
            // mouse would be clicking things.
            Log.Write($"input: cleaning mode could not hook the mouse " +
                      $"(Win32 error {Marshal.GetLastWin32Error()}); nothing was locked");
            ReleaseHooks();
            return false;
        }

        Log.Write("input: cleaning mode locked the keyboard and mouse");
        return true;
    }

    /// <summary>Takes the hooks out. Safe to call any number of times, from any thread.</summary>
    private void ReleaseHooks()
    {
        var keyboard = Interlocked.Exchange(ref _keyboardHook, IntPtr.Zero);
        if (keyboard != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(keyboard);

        var mouse = Interlocked.Exchange(ref _mouseHook, IntPtr.Zero);
        if (mouse != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(mouse);
    }

    private void Release()
    {
        var wasLocked = IsLocked;
        ReleaseHooks();
        if (wasLocked) Log.Write($"input: cleaning mode released input ({SwallowedCount} event(s) swallowed)");
    }

    // ---- the hooks ------------------------------------------------------

    private IntPtr KeyboardCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        var hook = _keyboardHook;
        if (code != NativeMethods.HcAction) return NativeMethods.CallNextHookEx(hook, code, wParam, lParam);

        // Way out number one. Asked before anything is swallowed, so a stopped
        // dispatcher costs one keystroke rather than the rest of the lock.
        if (Environment.TickCount64 >= _deadlineMs)
        {
            Finish(LockOutcome.Expired);
            return NativeMethods.CallNextHookEx(hook, code, wParam, lParam);
        }

        var message = wParam.ToInt32();
        if (message is NativeMethods.WmKeydown or NativeMethods.WmSyskeydown)
        {
            var data = Marshal.PtrToStructure<NativeMethods.KbdllHookStruct>(lParam);

            if (_escape.KeyDown((int)data.vkCode, Environment.TickCount64))
            {
                Finish(LockOutcome.Escaped);
                return new IntPtr(1);
            }

            EscapeProgress?.Invoke(this, _escape.Progress);
        }

        SwallowedCount++;
        return new IntPtr(1);
    }

    private IntPtr MouseCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        var hook = _mouseHook;
        if (code != NativeMethods.HcAction) return NativeMethods.CallNextHookEx(hook, code, wParam, lParam);

        if (Environment.TickCount64 >= _deadlineMs)
        {
            Finish(LockOutcome.Expired);
            return NativeMethods.CallNextHookEx(hook, code, wParam, lParam);
        }

        SwallowedCount++;
        return new IntPtr(1);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _finishing = true;
        var frame = _frame;
        if (frame is not null) frame.Continue = false;

        Release();
    }
}
