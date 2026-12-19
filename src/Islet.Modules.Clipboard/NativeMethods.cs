// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Clipboard;

/// <summary>
/// The Win32 surface this module needs. Everything here is read-only observation of
/// the system or input the user explicitly asked for; nothing writes to another
/// process.
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>
    /// Parent handle that turns a window into a message-only window: no pixels, no
    /// z-order, no enumeration, but it still receives posted and sent messages. It is
    /// the right home for a clipboard listener, which must exist for the lifetime of
    /// the module whether or not any window is on screen.
    /// </summary>
    internal static readonly IntPtr HwndMessage = new(-3);

    internal const int WmClipboardupdate = 0x031D;
    internal const int WmHotkey = 0x0312;

    internal const int GwlStyle = -16;
    internal const int GwlExstyle = -20;

    /// <summary>
    /// A window with this extended style never takes the foreground, even when it
    /// is clicked. The toast needs it: it has a button on it, and a notice about
    /// the clipboard that stole focus from whatever you were typing into would be a
    /// worse interruption than the thing it is reporting.
    /// </summary>
    internal const int WsExNoactivate = 0x08000000;

    /// <summary>Keeps the toast out of Alt+Tab and off the taskbar.</summary>
    internal const int WsExToolwindow = 0x00000080;

    /// <summary>ES_PASSWORD, on an edit control.</summary>
    internal const int EsPassword = 0x0020;

    internal const int EmGetpasswordchar = 0x00D2;
    internal const uint SmtoAbortifhung = 0x0002;

    // RegisterHotKey modifiers.
    internal const uint ModAlt = 0x0001;
    internal const uint ModControl = 0x0002;
    internal const uint ModShift = 0x0004;
    internal const uint ModWin = 0x0008;

    /// <summary>Stops the hotkey auto-repeating while the key is held down.</summary>
    internal const uint ModNorepeat = 0x4000;

    internal const int VkShift = 0x10;
    internal const int VkControl = 0x11;
    internal const int VkMenu = 0x12;
    internal const int VkLwin = 0x5B;
    internal const int VkRwin = 0x5C;
    internal const ushort VkV = 0x56;

    internal const uint InputKeyboard = 1;
    internal const uint KeyeventfKeyup = 0x0002;

    internal const uint MonitorDefaulttonearest = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GuiThreadInfo
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public Rect rcCaret;
    }

    // SendInput takes a union. Only the keyboard arm is ever filled in here, but the
    // struct still has to be the size of the largest arm or the call is rejected.
    [StructLayout(LayoutKind.Sequential)]
    internal struct KeybdInput
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HardwareInput
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        [FieldOffset(0)] public MouseInput mi;
        [FieldOffset(0)] public KeybdInput ki;
        [FieldOffset(0)] public HardwareInput hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        public uint type;
        public InputUnion u;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AddClipboardFormatListener(IntPtr hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RemoveClipboardFormatListener(IntPtr hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterHotKey(IntPtr hwnd, int id);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetClipboardOwner();

    /// <summary>
    /// Bumped by Windows every time anything is put on the clipboard, and by
    /// nothing else — reading does not move it.
    ///
    /// <para>That makes it the right answer to "is the clipboard still holding the
    /// exact thing Islet watched arrive?", which is the question auto-clear has to
    /// be certain of before it destroys anything. The alternative is to keep a copy
    /// or a hash of the content and compare, which means holding on to the very
    /// thing the feature exists to get rid of. A counter holds nothing.</para>
    /// </summary>
    [LibraryImport("user32.dll")]
    internal static partial uint GetClipboardSequenceNumber();

    /// <summary>
    /// The window that currently has the clipboard open, or zero.
    ///
    /// <para>It names a <i>window</i>, which is a narrower question than "is the
    /// clipboard in use": a caller that opened it with a NULL window handle has no
    /// window to name, and the live harness confirms this answers zero for one.
    /// That is why <see cref="OpenClipboard"/> below is used alongside it as a
    /// probe rather than instead of it — the two are cheap and neither is a
    /// complete answer on its own.</para>
    /// </summary>
    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetOpenClipboardWindow();

    /// <summary>
    /// Used only as a probe, never to read or write: if this fails, somebody else
    /// has the clipboard open, whatever window handle they opened it with. It is
    /// the one test that catches every holder.
    ///
    /// <para>Always paired with <see cref="CloseClipboard"/> in a finally. Holding
    /// the clipboard open is how one process makes every other process' copy and
    /// paste hang.</para>
    /// </summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenClipboard(IntPtr hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial int GetClassName(IntPtr hwnd, [Out] char[] className, int maxCount);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    internal static partial int GetWindowLong(IntPtr hwnd, int index);

    // The 32-bit form, deliberately: an extended window style is 32 bits wide on
    // every architecture, and SetWindowLongPtrW is not exported at all on 32-bit
    // Windows. SetWindowLongW is, everywhere.
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static partial int SetWindowLong(IntPtr hwnd, int index, int value);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    internal static partial IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr wParam,
        IntPtr lParam, uint flags, uint timeoutMs, out IntPtr result);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int vk);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out Point point);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr MonitorFromPoint(Point point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>
    /// The class name of a window, or an empty string. Used only to tell an edit
    /// control from everything else before asking whether it is a password box.
    /// </summary>
    internal static string ClassNameOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return string.Empty;

        var buffer = new char[256];
        var length = GetClassName(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }
}
