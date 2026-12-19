// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Snap.Harness;

/// <summary>
/// Finding, focusing and typing at other people's windows. Harness-only: none of
/// this belongs in the module, which never goes looking for a window.
/// </summary>
internal static partial class Win
{
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr hwnd, [Out] char[] buffer, int maxCount);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "SetForegroundWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "ShowWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(IntPtr hwnd, int command);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    internal const int WmClose = 0x0010;
    internal const int SwMinimize = 6;
    internal const int SwMaximize = 3;
    internal const int SwRestore = 9;

    // ---- SendInput, for pressing a real shortcut -----------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput mi;
        [FieldOffset(0)] public KeybdInput ki;
        [FieldOffset(0)] public HardwareInput hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint type;
        public InputUnion u;
    }

    [LibraryImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    private const uint InputKeyboard = 1;
    private const uint KeyeventfKeyup = 0x0002;

    internal const ushort VkControl = 0x11;
    internal const ushort VkMenu = 0x12;
    internal const ushort VkLeft = 0x25;
    internal const ushort VkRight = 0x27;
    internal const ushort VkBack = 0x08;

    /// <summary>Presses modifiers, taps a key, lets go — the way a person would.</summary>
    internal static void Press(ushort key, params ushort[] modifiers)
    {
        var list = new List<Input>();

        foreach (var modifier in modifiers) list.Add(Key(modifier, false));
        list.Add(Key(key, false));
        list.Add(Key(key, true));

        for (var i = modifiers.Length - 1; i >= 0; i--) list.Add(Key(modifiers[i], true));

        var inputs = list.ToArray();
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static Input Key(ushort vk, bool up) => new()
    {
        type = InputKeyboard,
        u = new InputUnion { ki = new KeybdInput { wVk = vk, dwFlags = up ? KeyeventfKeyup : 0 } },
    };

    // ---- finding -------------------------------------------------------

    /// <summary>A visible, resizable top-level window of the given class, waiting for one.</summary>
    internal static IntPtr WaitForClass(
        string className, int timeoutMs, HashSet<IntPtr>? ignore = null, bool resizableOnly = true)
    {
        var deadline = Environment.TickCount64 + timeoutMs;

        while (Environment.TickCount64 < deadline)
        {
            var found = IntPtr.Zero;

            EnumWindows((hwnd, _) =>
            {
                if (ignore is not null && ignore.Contains(hwnd)) return true;
                if (!string.Equals(ClassOf(hwnd), className, StringComparison.Ordinal)) return true;
                if (resizableOnly ? !IsReady(hwnd) : !IsWindowVisible(hwnd)) return true;

                found = hwnd;
                return false;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero) return found;

            Thread.Sleep(100);
        }

        return IntPtr.Zero;
    }

    internal static HashSet<IntPtr> WindowsOfClass(string className)
    {
        var set = new HashSet<IntPtr>();

        EnumWindows((hwnd, _) =>
        {
            if (IsReady(hwnd) && string.Equals(ClassOf(hwnd), className, StringComparison.Ordinal))
            {
                set.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);

        return set;
    }

    /// <summary>
    /// A window that is actually on screen and can actually be resized.
    ///
    /// An application's window list is full of things that are none of those: a
    /// cloaked window left over from a closed session, a frameless helper, a shell
    /// view that has not finished being built. Picking one of those is how a run
    /// ends up reporting that the module refused to move a window, when what it
    /// refused was correct.
    /// </summary>
    private static bool IsReady(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd)) return false;

        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle);
        if ((style & NativeMethods.WsCaption) == 0) return false;
        if ((style & NativeMethods.WsThickFrame) == 0) return false;

        var hr = NativeMethods.DwmGetWindowAttribute(
            hwnd, NativeMethods.DwmwaCloaked, out int cloaked, sizeof(int));

        return hr != 0 || cloaked == 0;
    }

    internal static string ClassOf(IntPtr hwnd)
    {
        var buffer = new char[256];
        var length = GetClassName(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    /// <summary>Everything the module looks at when it decides to leave a window alone.</summary>
    internal static string Describe(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "null handle";

        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle);
        var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle);
        var hr = NativeMethods.DwmGetWindowAttribute(
            hwnd, NativeMethods.DwmwaCloaked, out int cloaked, sizeof(int));

        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"class={ClassOf(hwnd)} visible={NativeMethods.IsWindowVisible(hwnd)} " +
            $"alive={NativeMethods.IsWindow(hwnd)} style=0x{style:X8} exstyle=0x{exStyle:X8} " +
            $"cloaked={(hr == 0 ? cloaked : -1)} iconic={NativeMethods.IsIconic(hwnd)} " +
            $"zoomed={NativeMethods.IsZoomed(hwnd)}");
    }
}
