// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;
using Islet.Shared;
using Microsoft.Win32;

namespace Islet.Modules.EyeBreaks;

/// <summary>The real one. Everything here is a question, and none of the answers is kept.</summary>
internal sealed partial class WindowsWorld : IWorld
{
    /// <summary>Longer than any call. Some programs never let go of the microphone.</summary>
    internal static readonly TimeSpan LongestCall = TimeSpan.FromHours(3);

    /// <summary>
    /// Windows that are the size of the screen and are not programs: the desktop, and Task View.
    /// Not translated: what Windows calls them inside.
    /// </summary>
    private static readonly HashSet<string> Shell = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame", "ForegroundStaging", "Windows.UI.Core.CoreWindow",
    };

    public TimeSpan Clock => TimeSpan.FromMilliseconds(Environment.TickCount64);

    public TimeSpan Idle
    {
        get
        {
            var info = new LastInput { Size = 8 };

            // Both are 32 bits and start again every 49 days. The difference is right all the same.
            return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
        }
    }

    public bool IsLocked => ShellState() == 1;

    public Hold Busy(bool quietToo)
    {
        // Two to four: a full-screen program or presentation settings, a game, presentation mode.
        if (ShellState() is 2 or 3 or 4 || FullScreenInFront()) return Hold.FullScreen;
        if (ScreenIsHeldOn(HeldOn(), KeepAwake.IsOn && KeepAwake.KeepsScreenOn)) return Hold.ScreenHeldOn;
        if (MicrophoneInUse() || OnACall()) return Hold.Microphone;
        return quietToo && Quiet.IsOn() ? Hold.DoNotDisturb : Hold.None;
    }

    /// <summary>
    /// Windows says that something keeps the screen on, and not what. While Islet's own Keep awake
    /// does, that is no sign of a film, and breaks would never come.
    /// </summary>
    internal static bool ScreenIsHeldOn(bool held, bool byIslet) => held && !byIslet;

    internal static bool HeldOn()
    {
        const int systemExecutionState = 16;
        const uint displayRequired = 2;
        return CallNtPowerInformation(systemExecutionState, IntPtr.Zero, 0, out var state, sizeof(uint)) == 0 && (state & displayRequired) != 0;
    }

    /// <summary>
    /// Whether one program both listens and plays, by asking the sound system. On the newest Windows
    /// the list below is there and has no times in it, and a call was never noticed. A program that
    /// only listens, as dictation does all day, holds nothing back.
    /// </summary>
    private static bool OnACall() => Calls.IsOn(front: "", NameOf);

    /// <summary>A call often listens with one part of a program and plays with another, so by name.</summary>
    private static string? NameOf(uint process)
    {
        try
        {
            using var one = System.Diagnostics.Process.GetProcessById((int)process);
            return one.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // It has ended since.
        }
    }

    /// <summary>
    /// What Windows' own microphone symbol on the taskbar went by: each program that may use it,
    /// with when it last began and when it stopped. Which program it is is not looked at.
    /// </summary>
    internal static bool MicrophoneInUse()
    {
        const string place = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        try
        {
            using var all = Registry.CurrentUser.OpenSubKey(place);
            return all is not null && (Any(all) || Within(all));
        }
        catch (Exception ex) when (ex is System.IO.IOException or System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }

        // Programs that are not from the Store are one level down.
        static bool Within(RegistryKey all)
        {
            using var others = all.OpenSubKey("NonPackaged");
            return others is not null && Any(others);
        }

        static bool Any(RegistryKey programs)
        {
            foreach (var name in programs.GetSubKeyNames())
            {
                using var one = programs.OpenSubKey(name);
                if (one?.GetValue("LastUsedTimeStart") is long began && one.GetValue("LastUsedTimeStop") is long stopped &&
                    IsListening(began, stopped, DateTime.UtcNow))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>One that crashed never says that it stopped, so what has gone on for longer than a call is not one.</summary>
    internal static bool IsListening(long began, long stopped, DateTime now) =>
        stopped == 0 && began > 0 && now - DateTime.FromFileTimeUtc(began) < LongestCall;

    /// <summary>
    /// A maximised window with a title bar is not full screen, even where the taskbar hides
    /// itself and the window reaches every edge. The question the Dynamic Island asks, in its
    /// <c>QuietMoment</c>, which is internal there.
    /// </summary>
    internal static bool IsFullScreen(ScreenRect window, ScreenRect screen, uint style, string className)
    {
        const uint maximised = 0x01000000;
        const uint caption = 0x00C00000;

        if (Shell.Contains(className)) return false;
        if ((style & maximised) != 0 && (style & caption) == caption) return false;
        return screen.FitsInside(window);
    }

    internal static bool FullScreenInFront()
    {
        const int style = -16;
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || !GetWindowRect(window, out var r) || Screens.FromWindow(window) is not { } screen) return false;

        var name = new char[128];
        var length = GetClassName(window, name, name.Length);
        return IsFullScreen(new ScreenRect(r.Left, r.Top, r.Right, r.Bottom), screen.Bounds, (uint)GetWindowLong(window, style), new string(name, 0, Math.Max(0, length)));
    }

    internal static int ShellState() => SHQueryUserNotificationState(out var state) == 0 ? state : 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size, Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    [LibraryImport("powrprof.dll")]
    private static partial uint CallNtPowerInformation(int level, IntPtr input, uint inputSize, out uint output, uint outputSize);

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Edges rect);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int length);
}
