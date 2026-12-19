// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.TextReplace.Harness;

/// <summary>
/// Synthetic typing, for driving another application.
///
/// Everything this sends carries the LLKHF_INJECTED flag — Windows sets it on all
/// SendInput output and there is no public way to produce input that does not
/// have it. That is exactly what makes the synthetic-input guard testable: with
/// the guard on, nothing here should expand.
/// </summary>
internal static partial class Input
{
    private const uint InputKeyboard = 1;
    private const uint KeyeventfKeyup = 0x0002;
    private const uint KeyeventfUnicode = 0x0004;

    internal const ushort VkBack = 0x08;
    internal const ushort VkReturn = 0x0D;
    internal const ushort VkShift = 0x10;
    internal const ushort VkControl = 0x11;
    internal const ushort VkDelete = 0x2E;
    internal const ushort VkA = 0x41;
    internal const ushort VkC = 0x43;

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
    private struct NativeInput
    {
        public uint type;
        public InputUnion u;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] NativeInput[] inputs, int size);

    // ushort, not char: a bare char parameter needs the project to disable runtime
    // marshalling, and a UTF-16 code unit is exactly what the API wants anyway.
    [LibraryImport("user32.dll", EntryPoint = "VkKeyScanW")]
    private static partial short VkKeyScan(ushort character);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hwnd);

    private static NativeInput Key(ushort virtualKey, ushort scan, uint flags) =>
        new()
        {
            type = InputKeyboard,
            u = new InputUnion
            {
                ki = new KeybdInput
                {
                    wVk = virtualKey,
                    wScan = scan,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero,
                },
            },
        };

    private static void Send(params NativeInput[] inputs) =>
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeInput>());

    /// <summary>
    /// Types text as virtual key codes, the way a keyboard does, so the module's
    /// ToUnicodeEx translation path is the one being exercised. One character at a
    /// time with a human-ish gap, because a burst does not resemble typing and the
    /// module is built around the rhythm of real keys.
    /// </summary>
    internal static void TypeAsKeys(string text, int gapMs = 25)
    {
        foreach (var c in text)
        {
            // There is no key that produces a newline: a line break is Return.
            if (c == '\n') { Tap(VkReturn); Thread.Sleep(gapMs); continue; }

            var scan = VkKeyScan(c);
            if (scan == -1) continue;

            var virtualKey = (ushort)(scan & 0xFF);
            var needsShift = (scan & 0x0100) != 0;

            if (needsShift) Send(Key(VkShift, 0, 0));
            Send(Key(virtualKey, 0, 0), Key(virtualKey, 0, KeyeventfKeyup));
            if (needsShift) Send(Key(VkShift, 0, KeyeventfKeyup));

            Thread.Sleep(gapMs);
        }
    }

    /// <summary>
    /// Types text as Unicode packets — VK_PACKET, with the character riding in the
    /// scan code. This is how dictation tools, emoji pickers and Remote Desktop
    /// put text in.
    /// </summary>
    internal static void TypeAsUnicode(string text, int gapMs = 25)
    {
        foreach (var c in text)
        {
            Send(Key(0, c, KeyeventfUnicode), Key(0, c, KeyeventfUnicode | KeyeventfKeyup));
            Thread.Sleep(gapMs);
        }
    }

    internal static void Tap(ushort virtualKey)
    {
        Send(Key(virtualKey, 0, 0), Key(virtualKey, 0, KeyeventfKeyup));
        Thread.Sleep(40);
    }

    internal static void Chord(ushort modifier, ushort virtualKey)
    {
        Send(Key(modifier, 0, 0));
        Thread.Sleep(20);
        Send(Key(virtualKey, 0, 0), Key(virtualKey, 0, KeyeventfKeyup));
        Thread.Sleep(20);
        Send(Key(modifier, 0, KeyeventfKeyup));
        Thread.Sleep(60);
    }
}
