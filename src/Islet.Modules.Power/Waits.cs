// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Islet.Modules.Power;

/// <summary>Runs something once, after a wait. A seam, so the checks do not have to wait.</summary>
internal interface IDelay
{
    /// <summary>Forgets any earlier wait.</summary>
    void Start(TimeSpan wait, Action then);

    void Cancel();
}

/// <summary>A timer that exists only while it is waiting.</summary>
internal sealed class DispatcherDelay : IDelay
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private DispatcherTimer? _timer;

    public void Start(TimeSpan wait, Action then)
    {
        Cancel();
        _timer = new DispatcherTimer(wait, DispatcherPriority.Background, (_, _) =>
        {
            Cancel();
            then();
        }, _dispatcher);
    }

    public void Cancel()
    {
        _timer?.Stop();
        _timer = null;
    }
}

/// <summary>Rings once, at a time on the clock. A seam, like <see cref="IDelay"/>.</summary>
internal interface IAlarm : IDisposable
{
    /// <summary>Raised on the thread that made this.</summary>
    event Action? Rang;

    /// <summary>Replaces whatever it was set for.</summary>
    void Set(DateTime utc);

    void Clear();
}

/// <summary>
/// One Windows timer given a date and time rather than a length of time.
///
/// A length of time stops counting while the computer is asleep, so a timer started for
/// "in six hours" at lunch comes hours late after an afternoon with the lid shut. A date
/// does not have that problem: if it passed during sleep, the timer goes off on waking.
/// It belongs to Windows' own thread pool and holds no thread while it waits.
/// </summary>
internal sealed partial class ClockAlarm : IAlarm
{
    /// <summary>How late Windows may be, so that it can wake once for several timers.</summary>
    private const uint LeewayMs = 1000;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    /// <summary>Held in a field: Windows keeps only the pointer, and would call into a collected delegate.</summary>
    private readonly TimerCallback _callback;

    private IntPtr _timer;

    public ClockAlarm() => _callback = OnTimer;

    public event Action? Rang;

    public void Set(DateTime utc)
    {
        if (_timer == IntPtr.Zero)
        {
            _timer = CreateThreadpoolTimer(Marshal.GetFunctionPointerForDelegate(_callback), IntPtr.Zero, IntPtr.Zero);
            if (_timer == IntPtr.Zero)
            {
                Core.Log.Write($"power: Windows refused a timer, error {Marshal.GetLastPInvokeError()}");
                return;
            }
        }

        var due = utc.ToFileTimeUtc();
        SetThreadpoolTimer(_timer, ref due, 0, LeewayMs);
    }

    public void Clear()
    {
        if (_timer != IntPtr.Zero) StopThreadpoolTimer(_timer, IntPtr.Zero, 0, 0);
    }

    public void Dispose()
    {
        if (_timer == IntPtr.Zero) return;

        Clear();

        // The callback only posts to the dispatcher and never waits for it, so this cannot
        // wait for something that is waiting for this.
        WaitForThreadpoolTimerCallbacks(_timer, cancelPendingCallbacks: true);
        CloseThreadpoolTimer(_timer);
        _timer = IntPtr.Zero;
    }

    private void OnTimer(IntPtr instance, IntPtr context, IntPtr timer) =>
        _dispatcher.BeginInvoke(() =>
        {
            if (_timer != IntPtr.Zero) Rang?.Invoke();
        });

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void TimerCallback(IntPtr instance, IntPtr context, IntPtr timer);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateThreadpoolTimer(IntPtr callback, IntPtr context, IntPtr environment);

    /// <summary>A due time above nought is a moment in UTC; below nought it would be a length of time.</summary>
    [LibraryImport("kernel32.dll")]
    private static partial void SetThreadpoolTimer(IntPtr timer, ref long dueTime, uint period, uint window);

    [LibraryImport("kernel32.dll", EntryPoint = "SetThreadpoolTimer")]
    private static partial void StopThreadpoolTimer(IntPtr timer, IntPtr noDueTime, uint period, uint window);

    [LibraryImport("kernel32.dll")]
    private static partial void WaitForThreadpoolTimerCallbacks(
        IntPtr timer, [MarshalAs(UnmanagedType.Bool)] bool cancelPendingCallbacks);

    [LibraryImport("kernel32.dll")]
    private static partial void CloseThreadpoolTimer(IntPtr timer);
}
