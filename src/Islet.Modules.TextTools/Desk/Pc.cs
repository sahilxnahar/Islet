// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>Windows itself.</summary>
internal sealed partial class Pc : IPc
{
    /// <summary>
    /// The mark that Islet's text replacement puts on what it types, and looks for so as not
    /// to answer itself. With it, a copy or a paste from here is never taken for a trigger.
    /// </summary>
    private static readonly IntPtr IsletsOwn = new(0x54585250);

    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C];

    private const ushort Control = 0x11, Insert = 0x2D, LetterV = 0x56;

    /// <summary>Parts of the names of the windows of terminals.</summary>
    private static readonly string[] Terminals =
        ["ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow", "mintty", "PuTTY", "VirtualConsoleClass", "org.wezfurlong.wezterm", "KiTTY"];

    /// <summary>Those whose windows are called what a hundred others are.</summary>
    private static readonly string[] TerminalPrograms = ["alacritty", "kitty", "hyper", "tabby", "wezterm-gui", "wave", "warp", "rio", "conemu64", "conemu"];

    public Target? InFront() => From(GetForegroundWindow());

    public Target? From(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindow(window)) return null;
        var thread = GetWindowThreadProcessId(window, out var process);
        return ClassOf(window) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ? null : new Target(window, thread, process);
    }

    public bool BringBack(Target target)
    {
        var window = target.Window;
        if (From(window) != target || IsIconic(window) || !IsWindowVisible(window) || IsHungAppWindow(window)) return false;

        SetForegroundWindow(window);
        for (var tries = 0; tries < 25; tries++)
        {
            Thread.Sleep(20);
            if (GetForegroundWindow() != window) continue;

            // Its own window has to hear about it before it knows where its cursor is.
            Thread.Sleep(60);
            return GetForegroundWindow() == window;
        }

        return false;
    }

    public bool IsTerminal(Target target)
    {
        var name = ClassOf(target.Window);
        if (Array.Exists(Terminals, t => name.Equals(t, StringComparison.OrdinalIgnoreCase))) return true;
        try
        {
            using var process = Process.GetProcessById((int)target.Process);
            var program = process.ProcessName;
            return Array.Exists(TerminalPrograms, t => program.Equals(t, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    public Field? Ask(Target target) => Automation.Ask(target);

    public ScreenRect? Caret(Target target) => Automation.Caret(target.Thread);

    public void Wait(int milliseconds) => Thread.Sleep(milliseconds);

    // ---- keys ----

    public bool KeysAreUp()
    {
        for (var tries = 0; tries < 100; tries++)
        {
            if (!Array.Exists(Modifiers, static key => (GetAsyncKeyState(key) & 0x8000) != 0)) return true;
            Thread.Sleep(20);
        }

        return false;
    }

    public bool PressCopy() => Press(Insert, Extended);

    public bool PressPaste() => Press(LetterV, 0);

    /// <summary>With Control, in one piece, so that no key of the person's gets in between.</summary>
    private static bool Press(ushort key, uint kind)
    {
        Input[] keys = [Key(Control, 0), Key(key, kind), Key(key, kind | KeyUp), Key(Control, KeyUp)];
        return SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) == keys.Length;
    }

    private static Input Key(ushort key, uint flags) => new() { Type = 1, Key = key, Scan = (ushort)MapVirtualKey(key, 0), Flags = flags, Extra = IsletsOwn };

    // ---- whose window it is ----

    public bool IsBeyondReach(Target target)
    {
        if (Environment.IsPrivilegedProcess) return false;

        var handle = OpenProcess(LimitedInformation, false, target.Process);
        if (handle == IntPtr.Zero) return true;
        try
        {
            // Asking an administrator's program for its token is refused, which is the answer.
            if (!OpenProcessToken(handle, TokenQuery, out var token)) return true;
            var known = GetTokenInformation(token, TokenElevation, out var elevated, sizeof(int), out _);
            CloseHandle(token);
            return known && elevated != 0;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    internal static unsafe string ClassOf(IntPtr window)
    {
        var name = stackalloc char[256];
        return new string(name, 0, GetClassName(window, name, 256));
    }

    // ---- Windows' part ----

    private const uint Extended = 0x0001;
    private const uint KeyUp = 0x0002;
    private const uint LimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevation = 20;

    /// <summary>INPUT with the keyboard in it. The padding is where the mouse's longer one ends.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(16)] public uint Time;
        [FieldOffset(24)] public IntPtr Extra;
    }

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint code, uint kind);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsHungAppWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(IntPtr window, char* name, int length);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int needed);
}
