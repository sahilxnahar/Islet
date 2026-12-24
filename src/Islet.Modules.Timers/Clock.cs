// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Timers;

/// <summary>What time it is, and how much time has passed. A seam, so the checks can change both.</summary>
internal interface IClock
{
    DateTime UtcNow { get; }

    TimeZoneInfo Zone { get; }

    /// <summary>
    /// Time since the computer started, sleep included. Nobody can set it, so a timer for
    /// ten minutes is ten minutes even if the clock on the wall is put right halfway.
    /// </summary>
    TimeSpan Elapsed { get; }

    /// <summary>
    /// The computer woke up, or the clock or the time zone was changed. Raised on the thread
    /// that called <see cref="Listen"/>, and only while listening.
    /// </summary>
    event Action? Jumped;

    void Listen(bool on);
}

/// <summary>Rings once, at a date and time.</summary>
internal interface IAlarm : IDisposable
{
    /// <summary>Raised on the thread that made this.</summary>
    event Action? Rang;

    /// <summary>Replaces whatever it was set for.</summary>
    void Set(DateTime utc);

    void Clear();
}

internal sealed partial class WindowsClock : IClock
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _listening;

    public event Action? Jumped;

    public DateTime UtcNow => DateTime.UtcNow;

    public TimeZoneInfo Zone => TimeZoneInfo.Local;

    // Asked of Windows and not of Environment.TickCount64: newer .NET versions take the
    // time asleep out of that one, and here it has to be in.
    public TimeSpan Elapsed => TimeSpan.FromMilliseconds(GetTickCount64());

    public void Listen(bool on)
    {
        if (on == _listening) return;
        _listening = on;

        if (on)
        {
            SystemEvents.TimeChanged += OnTime;
            SystemEvents.PowerModeChanged += OnPowerMode;
        }
        else
        {
            // Static events: a forgotten handler would keep all of this alive for good.
            SystemEvents.TimeChanged -= OnTime;
            SystemEvents.PowerModeChanged -= OnPowerMode;
        }
    }

    private void OnTime(object? sender, EventArgs e) => Post();

    private void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Post();
    }

    private void Post() => _dispatcher.BeginInvoke(() =>
    {
        if (!_listening) return;

        // .NET reads the time zone once and keeps it, so nine o'clock would otherwise stay
        // nine o'clock at home after a flight.
        TimeZoneInfo.ClearCachedData();
        Jumped?.Invoke();
    });

    [LibraryImport("kernel32.dll")]
    private static partial ulong GetTickCount64();
}

/// <summary>
/// One Windows timer given a date and time rather than a length of time.
///
/// A length of time stops counting while the computer is asleep. A date does not: if it
/// passed during sleep, this goes off on waking. It belongs to Windows' own thread pool and
/// holds no thread while it waits. The same as the one in the Power module, which is
/// internal there.
/// </summary>
internal sealed partial class ClockAlarm : IAlarm
{
    /// <summary>How late Windows may be, so that it can wake once for several timers.</summary>
    private const uint LeewayMs = 50;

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
                Log.Write($"timers: Windows refused a timer, error {Marshal.GetLastPInvokeError()}");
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
