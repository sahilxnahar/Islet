// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Timers;
using Microsoft.Win32;

namespace Islet.Modules.Usage;

/// <param name="Key">The program's file name in small letters, such as chrome.exe. Never its folder, which can hold somebody's name.</param>
/// <param name="Name">What the program calls itself, such as Google Chrome.</param>
internal readonly record struct ProgramId(string Key, string Name);

/// <summary>Reasons nobody can be using a program, however recently a key was pressed.</summary>
[Flags]
internal enum Absence
{
    None = 0,
    Locked = 1,

    /// <summary>Somebody else is signed in at the screen.</summary>
    SwitchedAway = 2,

    Asleep = 4,
    Paused = 8,
}

/// <param name="Elapsed">Time since the computer started, sleep included. Nobody can set it.</param>
/// <param name="Idle">How long before that the keyboard, mouse or touch screen was last used.</param>
internal readonly record struct Moment(TimeSpan Elapsed, TimeSpan Idle);

/// <summary>Everything this module asks of Windows. A seam: the checks have a pretend one.</summary>
internal interface IDesk : IDisposable
{
    Moment Now { get; }

    DateTime UtcNow { get; }

    TimeZoneInfo Zone { get; }

    /// <summary>The program in front, or null for the desktop, the Start menu and the lock screen.</summary>
    ProgramId? Front();

    /// <summary>Whether something is asking Windows to keep the screen on, as a film or a call does.</summary>
    bool IsScreenHeldOn { get; }

    bool IsDoNotDisturb { get; }

    /// <summary>Another program came to the front.</summary>
    event Action? Fronted;

    /// <summary>
    /// It began, true, or ended, and when. When, because Windows may be asleep before this
    /// is dealt with, and then "now" would be the next morning.
    /// </summary>
    event Action<Absence, bool, Moment>? Absent;

    /// <summary>The clock on the wall was changed.</summary>
    event Action? ClockChanged;

    /// <summary>The time asked for with <see cref="WakeAfter"/> is up.</summary>
    event Action? Woke;

    /// <summary>Once, replacing whatever was asked for before. Null for never.</summary>
    void WakeAfter(TimeSpan? time);
}

internal sealed partial class WindowsDesk : IDesk
{
    private const uint EventForeground = 0x0003;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _wake = new(DispatcherPriority.Background);

    /// <summary>Held in a field: Windows keeps only the pointer, and would call into a collected delegate.</summary>
    private readonly WinEventProc _onForeground;

    private readonly ProgramNames _names = new();
    private DispatcherTimer? _again;
    private IntPtr _hook;
    private bool _disposed;

    internal WindowsDesk()
    {
        _wake.Tick += (_, _) =>
        {
            _wake.Stop();
            Woke?.Invoke();
        };

        _onForeground = (_, _, _, _, _, _, _) => OnForeground();
        _hook = SetWinEventHook(EventForeground, EventForeground, IntPtr.Zero, _onForeground, 0, 0, 0);
        if (_hook == IntPtr.Zero) Log.Write("usage: cannot hear which program comes to the front on this machine");

        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.TimeChanged += OnTime;
    }

    public event Action? Fronted;

    public event Action<Absence, bool, Moment>? Absent;

    public event Action? ClockChanged;

    public event Action? Woke;

    public DateTime UtcNow => DateTime.UtcNow;

    public TimeZoneInfo Zone => TimeZoneInfo.Local;

    public Moment Now
    {
        get
        {
            var ticks = GetTickCount64();
            var last = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };

            // It keeps only the lower half of the count, which goes round every 49 days.
            var idle = GetLastInputInfo(ref last) ? unchecked((uint)ticks - last.Time) : 0;

            // Used a moment after the count was read.
            if (idle > uint.MaxValue / 2) idle = 0;
            return new Moment(TimeSpan.FromMilliseconds(ticks), TimeSpan.FromMilliseconds(idle));
        }
    }

    public bool IsScreenHeldOn
    {
        get
        {
            const int systemExecutionState = 16;
            const uint displayRequired = 0x00000002;
            return CallNtPowerInformation(systemExecutionState, IntPtr.Zero, 0, out var state, sizeof(uint)) == 0 &&
                   (state & displayRequired) != 0;
        }
    }

    public bool IsDoNotDisturb => Quiet.IsOn();

    public void WakeAfter(TimeSpan? time)
    {
        _wake.Stop();
        if (time is not { } wait) return;
        _wake.Interval = wait;
        _wake.Start();
    }

    public ProgramId? Front()
    {
        var window = GetForegroundWindow();
        var program = Of(window, out var early);
        if (early) LookAgain();
        return program;
    }

    /// <param name="window">Any window at the top of its program.</param>
    /// <param name="early">A Store app's frame, with the app not in it yet.</param>
    internal ProgramId? Of(IntPtr window, out bool early)
    {
        early = false;
        if (window == IntPtr.Zero) return null;

        // The desktop and the taskbar belong to the same program as the folder windows do.
        if (ClassOf(window) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return null;

        _ = GetWindowThreadProcessId(window, out var process);
        var path = PathOf(process);
        if (!ProgramNames.IsFrameHost(path)) return _names.Of(path);

        // One program of Windows' own holds the windows of the older Store apps. The app is
        // the window inside, and that comes a moment after the frame does.
        for (var inside = FindWindowEx(window, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
             inside != IntPtr.Zero;
             inside = FindWindowEx(window, inside, "Windows.UI.Core.CoreWindow", null))
        {
            _ = GetWindowThreadProcessId(inside, out var app);
            if (app != process) return _names.Of(PathOf(app));
        }

        early = true;
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Static events: a forgotten handler would keep all of this alive for good.
        SystemEvents.SessionSwitch -= OnSession;
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.TimeChanged -= OnTime;

        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        _wake.Stop();
        _again?.Stop();
    }

    private void OnForeground()
    {
        _again?.Stop();
        _again = null;
        if (!_disposed) Fronted?.Invoke();
    }

    /// <summary>Once. If the app is still not there, the next look at the front finds it.</summary>
    private void LookAgain()
    {
        if (_again is not null || _disposed) return;
        _again = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            _again?.Stop();
            Fronted?.Invoke();
            _again = null;
        }, _dispatcher);
    }

    // ---- these three arrive on a thread of .NET's own ----

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock: Tell(Absence.Locked, true); break;
            case SessionSwitchReason.SessionUnlock: Tell(Absence.Locked, false); break;
            case SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect: Tell(Absence.SwitchedAway, true); break;
            case SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect: Tell(Absence.SwitchedAway, false); break;
        }
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Tell(Absence.Asleep, true);
        else if (e.Mode == PowerModes.Resume) Tell(Absence.Asleep, false);
    }

    private void Tell(Absence what, bool began)
    {
        var at = Now;
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed) Absent?.Invoke(what, began, at);
        });
    }

    private void OnTime(object? sender, EventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        if (_disposed) return;

        // .NET reads the time zone once and keeps it.
        TimeZoneInfo.ClearCachedData();
        ClockChanged?.Invoke();
    });

    // ---- Windows ----

    /// <summary>The kind of window, a fixed word chosen by the programmer. Its title is never read.</summary>
    private static string ClassOf(IntPtr window)
    {
        var name = new char[128];
        return new string(name, 0, GetClassName(window, name, name.Length));
    }

    private static string PathOf(uint process)
    {
        const uint queryLimitedInformation = 0x1000;
        var handle = OpenProcess(queryLimitedInformation, false, process);
        if (handle == IntPtr.Zero) return string.Empty;

        try
        {
            var path = new char[1024];
            var length = path.Length;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? new string(path, 0, length) : string.Empty;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private delegate void WinEventProc(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size;
        public uint Time;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback,
        uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWinEvent(IntPtr hook);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int length);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowEx(IntPtr parent, IntPtr after, string windowClass, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    [LibraryImport("kernel32.dll")]
    private static partial ulong GetTickCount64();

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] path, ref int length);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("powrprof.dll")]
    private static partial uint CallNtPowerInformation(int level, IntPtr input, uint inputLength, out uint output, uint outputLength);
}
