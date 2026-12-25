// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Shared;

/// <summary>
/// What Windows' own word that a program has the whole screen is worth.
///
/// Windows says so of any window that covers a screen, and some of those are glass: they show a
/// glow or a pointer over everything, and a click goes straight through to what is under them.
/// Programs that control the screen or draw over games keep one up for as long as they run. While
/// one was, Eye breaks and Focus guard waited for a film that nobody was watching.
/// </summary>
internal static partial class WholeScreen
{
    /// <summary>What <c>SHQueryUserNotificationState</c> says for a full-screen program, and for an ordinary moment.</summary>
    private const int Busy = 2, Ordinary = 5;

    /// <summary>Cover the screen and are not programs: the desktop, and Task View. What Windows calls them inside.</summary>
    private static readonly string[] Shell =
    [
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame", "ForegroundStaging", "Windows.UI.Core.CoreWindow",
    ];

    /// <summary>A window that covers a screen.</summary>
    internal readonly record struct Cover(uint Style, uint ExtendedStyle, string ClassName);

    /// <summary>What Windows says, or an ordinary moment where all it can mean is a sheet of glass. Zero is no answer.</summary>
    internal static int State()
    {
        if (SHQueryUserNotificationState(out var state) != 0) return 0;
        return state == Busy && IsOnlyGlass(Covers()) ? Ordinary : state;
    }

    /// <summary>
    /// Only where there is glass to explain it. With nothing covering a screen Windows means something
    /// else, such as its presentation settings, and is believed.
    /// </summary>
    internal static bool IsOnlyGlass(IEnumerable<Cover> covers)
    {
        const uint maximised = 0x01000000, caption = 0x00C00000, clicksGoThrough = 0x20;

        var glass = false;
        foreach (var one in covers)
        {
            if ((one.ExtendedStyle & clicksGoThrough) != 0) glass = true;
            else if (Array.IndexOf(Shell, one.ClassName) < 0 && !((one.Style & maximised) != 0 && (one.Style & caption) == caption)) return false;
        }

        return glass;
    }

    /// <summary>Every window that can be seen and covers the screen it is on.</summary>
    internal static List<Cover> Covers()
    {
        const int style = -16, extendedStyle = -20, cloaked = 14;
        const uint nearest = 2;

        var found = new List<Cover>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window) || !GetWindowRect(window, out var r)) return true;

            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(MonitorFromWindow(window, nearest), ref info)) return true;
            if (r.Left > info.Screen.Left || r.Top > info.Screen.Top || r.Right < info.Screen.Right || r.Bottom < info.Screen.Bottom) return true;

            // On another virtual desktop, or a Store app that is asleep: visible by name only.
            if (DwmGetWindowAttribute(window, cloaked, out var hidden, sizeof(int)) == 0 && hidden != 0) return true;

            var name = new char[128];
            var length = GetClassName(window, name, name.Length);
            found.Add(new Cover((uint)GetWindowLong(window, style), (uint)GetWindowLong(window, extendedStyle), new string(name, 0, Math.Max(0, length))));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool EachWindow(IntPtr window, IntPtr nothing);

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Edges Screen, Work;
        public uint Flags;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(EachWindow each, IntPtr nothing);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Edges rect);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromWindow(IntPtr window, uint which);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int size);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
