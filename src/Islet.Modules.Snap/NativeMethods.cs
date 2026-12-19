// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Snap;

/// <summary>
/// The Win32 surface this module needs, in one file so the contract is auditable
/// in one place.
///
/// Every entry is <c>LibraryImport</c>, which generates the marshalling at compile
/// time. The generator emits <c>ExactSpelling = true</c>, so unlike a
/// <c>DllImport(CharSet.Auto)</c> it does NOT append the "W" to a text API's name:
/// anything with an ANSI/Unicode pair below spells the "W" out in its EntryPoint,
/// or it builds cleanly and throws EntryPointNotFoundException the first time it
/// runs.
/// </summary>
internal static partial class NativeMethods
{
    // ---- geometry ------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
    }

    // ---- window queries ------------------------------------------------

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetShellWindow();

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetDesktopWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr hwnd);

    /// <summary>Minimised.</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(IntPtr hwnd);

    /// <summary>Maximised.</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsZoomed(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowRect", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetClassName(IntPtr hwnd, [Out] char[] buffer, int maxCount);

    /// <summary>
    /// GetWindowLongW rather than GetWindowLongPtrW: the pointer-sized variant is
    /// only exported on 64-bit Windows, and the two values this module reads —
    /// GWL_STYLE and GWL_EXSTYLE — are 32 bits wide on every architecture.
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    internal static partial int GetWindowLong(IntPtr hwnd, int index);

    internal const int GwlStyle = -16;
    internal const int GwlExStyle = -20;

    internal const int WsChild = 0x40000000;
    internal const int WsThickFrame = 0x00040000;
    internal const int WsCaption = 0x00C00000;

    internal const int WsExToolWindow = 0x00000080;
    internal const int WsExNoActivate = 0x08000000;

    // ---- moving and showing --------------------------------------------

    [LibraryImport("user32.dll", EntryPoint = "SetWindowPos", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(
        IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    internal const uint SwpNoZOrder = 0x0004;
    internal const uint SwpNoActivate = 0x0010;
    internal const uint SwpNoOwnerZOrder = 0x0200;
    internal const uint SwpNoCopyBits = 0x0100;

    [LibraryImport("user32.dll", EntryPoint = "ShowWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(IntPtr hwnd, int command);

    internal const int SwRestore = 9;
    internal const int SwMaximize = 3;

    // ---- monitors ------------------------------------------------------

    [LibraryImport("user32.dll")]
    internal static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    /// <summary>Fall back to the monitor nearest the window rather than failing.</summary>
    internal const uint MonitorDefaultToNearest = 0x00000002;

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    // ---- DWM -----------------------------------------------------------

    /// <summary>
    /// The rectangle DWM actually paints, which since Vista is inset from
    /// GetWindowRect by the invisible resize border — around 7 physical pixels a
    /// side at 100% on a standard-framed window. Snapping to GetWindowRect leaves
    /// a visible gap at the screen edge and an overlap between neighbours.
    /// </summary>
    internal const int DwmwaExtendedFrameBounds = 9;

    /// <summary>Non-zero for a window Windows is keeping alive but not showing.</summary>
    internal const int DwmwaCloaked = 14;

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(
        IntPtr hwnd, int attribute, out Rect value, int size);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(
        IntPtr hwnd, int attribute, out int value, int size);

    // ---- hot keys ------------------------------------------------------

    [LibraryImport("user32.dll", EntryPoint = "RegisterHotKey", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll", EntryPoint = "UnregisterHotKey", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterHotKey(IntPtr hwnd, int id);

    internal const uint ModAlt = 0x0001;
    internal const uint ModControl = 0x0002;
    internal const uint ModShift = 0x0004;
    internal const uint ModWin = 0x0008;

    /// <summary>
    /// Without this, holding a snap shortcut down repeats it many times a second.
    /// Harmless for a half-screen snap, but it makes the restore shortcut fight
    /// itself and it hammers every window procedure on the machine.
    /// </summary>
    internal const uint ModNoRepeat = 0x4000;

    internal const int WmHotKey = 0x0312;
}
