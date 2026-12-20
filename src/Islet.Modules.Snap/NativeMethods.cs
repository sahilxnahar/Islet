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

    // ---- listing windows -----------------------------------------------
    //
    // Everything from here down is what the switcher, the tab strip, quit on
    // close and close protection need. Note what is NOT here: SetParent. No part
    // of this module reparents another process's window, and the one place that
    // call appears in this repository is the harness experiment that measured why
    // not. Keeping it out of the module's Win32 surface is deliberate — see the
    // README.

    /// <summary>
    /// DllImport rather than LibraryImport: the generator cannot marshal a
    /// delegate parameter, and a callback is the whole shape of this API.
    /// </summary>
    internal delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetWindowText(IntPtr hwnd, [Out] char[] text, int maxCount);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    internal static partial int GetWindowTextLength(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    /// <summary>
    /// Walks owner and parent links. GA_ROOTOWNER is how the task switcher decides
    /// which window of a group is "the" window: a dialog's root owner is the
    /// application window behind it, so only one of the two is ever listed.
    /// </summary>
    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetAncestor(IntPtr hwnd, uint flags);

    internal const uint GaRootOwner = 3;

    /// <summary>
    /// GA_PARENT. The real parent, which is NOT what GetParent returns: GetParent
    /// gives the owner for any window without WS_CHILD, and SetParent famously
    /// does not add WS_CHILD. A window can therefore have a parent that GetParent
    /// and IsChild both deny — see the reparenting experiment in the harness.
    /// </summary>
    internal const uint GaParent = 1;

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetLastActivePopup(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetParent(IntPtr hwnd);

    internal const int WsExAppWindow = 0x00040000;

    // ---- activating and closing ----------------------------------------

    [LibraryImport("user32.dll", EntryPoint = "SetForegroundWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    internal const int WmClose = 0x0010;

    internal const int SwMinimize = 6;

    /// <summary>Show without activating — raising a tab without taking focus from it.</summary>
    internal const int SwShowNoActivate = 4;

    internal const uint SwpShowWindow = 0x0040;

    /// <summary>HWND_TOP, for raising a window to the front of its band.</summary>
    internal static readonly IntPtr HwndTop = IntPtr.Zero;

    /// <summary>HWND_TOPMOST, for the tab strip.</summary>
    internal static readonly IntPtr HwndTopmost = new(-1);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    /// <summary>
    /// PROCESS_QUERY_LIMITED_INFORMATION rather than PROCESS_QUERY_INFORMATION:
    /// the limited right is granted for processes at a higher integrity level,
    /// which is the difference between reading the path of an elevated program and
    /// getting access denied for it.
    /// </summary>
    internal const uint ProcessQueryLimitedInformation = 0x1000;

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(IntPtr handle);

    // ---- DWM thumbnails ------------------------------------------------
    //
    // A thumbnail is a live view the compositor draws over a destination window:
    // DWM already has the source window's redirection surface, so this costs a
    // register and a rectangle. The alternative — PrintWindow or BitBlt on a timer
    // — copies pixels out of another process many times a second, misses anything
    // rendered by the GPU, and shows a blank or stale frame for a minimised window.

    [StructLayout(LayoutKind.Sequential)]
    internal struct ThumbnailProperties
    {
        public uint dwFlags;
        public Rect rcDestination;
        public Rect rcSource;
        public byte opacity;
        /// <summary>
        /// Win32 BOOL: a four-byte int, written as one so the whole structure stays
        /// blittable. A bool with [MarshalAs] would need runtime marshalling turned on
        /// for the assembly, which LibraryImport refuses to generate against.
        /// </summary>
        public int fVisible;
        public int fSourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Size
    {
        public int Width;
        public int Height;
    }

    internal const uint TnpRectDestination = 0x00000001;
    internal const uint TnpOpacity = 0x00000004;
    internal const uint TnpVisible = 0x00000008;
    internal const uint TnpSourceClientAreaOnly = 0x00000010;

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmUnregisterThumbnail(IntPtr thumbnail);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties properties);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out Size size);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>DWMWA_WINDOW_CORNER_PREFERENCE. Windows 11 only; older builds return an error and nothing happens.</summary>
    internal const int DwmwaWindowCornerPreference = 33;

    /// <summary>DWMWCP_ROUND.</summary>
    internal const int DwmwcpRound = 2;

    // ---- our own overlay windows ---------------------------------------

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static partial int SetWindowLong(IntPtr hwnd, int index, int value);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll", EntryPoint = "GetClientRect", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetClientRect(IntPtr hwnd, out Rect rect);

    [LibraryImport("user32.dll", EntryPoint = "ClientToScreen")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClientToScreen(IntPtr hwnd, ref Point point);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out Point point);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr MonitorFromPoint(Point point, uint flags);
}
