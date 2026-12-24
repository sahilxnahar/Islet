// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Islet.Core;

namespace Islet.Modules.Dictation;

/// <summary>Finding the window, bringing it back, and typing into it and into nothing else.</summary>
internal sealed partial class Desk : IDesk
{
    /// <summary>
    /// The mark that Islet's text replacement puts on what it types, and looks for so as not
    /// to answer itself. With it, a dictated word is never taken for a trigger.
    /// </summary>
    private static readonly IntPtr IsletsOwn = new(0x54585250);

    /// <summary>Few enough that hardly anything goes astray when another window comes to the front.</summary>
    internal const int AtOnce = 32;

    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C];

    public Target? InFront() => From(GetForegroundWindow());

    public Target? From(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindow(window)) return null;
        var thread = GetWindowThreadProcessId(window, out var process);

        // On the desktop a letter picks an icon, and on the taskbar a button.
        return ClassOf(window) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ? null : new Target(window, thread, process);
    }

    public bool IsDown(uint key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

    public Task<bool> IsPasswordAsync(Target target) => Task.Run(() => PasswordCheck.HasKeyboard(target));

    // On a thread of its own. It sleeps, and Islet's keyboard hook must never wait for it.
    public Task<Delivery> TypeAsync(Target target, string text, CancellationToken stop) => Task.Run(() => Type(target, text, stop), CancellationToken.None);

    private static Delivery Type(Target target, string text, CancellationToken stop)
    {
        // Windows uses a window's number again. The same number for another program is another window.
        if (!IsWindow(target.Window) || GetWindowThreadProcessId(target.Window, out var process) != target.Thread || process != target.Process)
            return Delivery.Gone;
        if (IsBeyondReach(target.Process)) return Delivery.Administrator;
        if (!BringBack(target.Window)) return Delivery.NotInFront;
        LetKeysGo();
        if (PasswordCheck.HasKeyboard(target)) return Delivery.Password;

        for (var at = 0; at < text.Length;)
        {
            var length = Math.Min(AtOnce, text.Length - at);
            if (length > 1 && char.IsHighSurrogate(text[at + length - 1])) length--;

            // Before every piece. What somebody said must not land in a window that they
            // had no idea they were speaking to.
            if (stop.IsCancellationRequested) return Delivery.Cancelled;
            if (GetForegroundWindow() != target.Window) return at == 0 ? Delivery.NotInFront : Delivery.Interrupted;
            if (!Send(text.AsSpan(at, length))) return at == 0 ? Delivery.Administrator : Delivery.Interrupted;
            at += length;
            Thread.Sleep(1);
        }

        return Delivery.Typed;
    }

    /// <summary>Asks, and then looks. Windows may say yes and not do it.</summary>
    private static bool BringBack(IntPtr window)
    {
        if (GetForegroundWindow() == window) return true;
        if (IsIconic(window) || !IsWindowVisible(window) || IsHungAppWindow(window)) return false;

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

    /// <summary>With Control still down, every letter would be a shortcut.</summary>
    private static void LetKeysGo()
    {
        for (var tries = 0; tries < 50 && Array.Exists(Modifiers, Down); tries++) Thread.Sleep(20);

        var up = Modifiers.Where(Down).Select(key => Key((ushort)key, 0, KeyUp)).ToArray();
        if (up.Length > 0) _ = SendInput((uint)up.Length, up, Marshal.SizeOf<Input>());

        static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    }

    private static bool Send(ReadOnlySpan<char> text)
    {
        var keys = new Input[text.Length * 2];
        for (var i = 0; i < text.Length; i++)
        {
            keys[2 * i] = Key(0, text[i], Unicode);
            keys[(2 * i) + 1] = Key(0, text[i], Unicode | KeyUp);
        }

        return SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) == keys.Length;
    }

    /// <summary>
    /// Speech becomes letters and spaces only. A new line would send a half-finished message
    /// in most chat programs, and a tab would leave the field.
    /// </summary>
    internal static string Tidy(string text)
    {
        var tidy = string.Create(text.Length, text, static (to, from) =>
        {
            for (var i = 0; i < to.Length; i++) to[i] = char.IsControl(from[i]) || from[i] is '\u2028' or '\u2029' ? ' ' : from[i];
        });
        return tidy.Trim();
    }

    /// <summary>True when it runs as administrator and Islet does not. Windows would drop every key without a word.</summary>
    internal static bool IsBeyondReach(uint process)
    {
        if (Environment.IsPrivilegedProcess) return false;

        var handle = OpenProcess(LimitedInformation, false, process);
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

    public bool Copy(string text)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, text);

        // Windows' own marks, and the older one that other clipboard managers look for.
        foreach (var mark in (string[])["ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard", "Clipboard Viewer Ignore"])
            data.SetData(mark, new MemoryStream(BitConverter.GetBytes(0)));

        for (var tries = 0; ; tries++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch (ExternalException ex)
            {
                // Another program has it open, for a moment as a rule.
                if (tries < 8)
                {
                    Thread.Sleep(12);
                    continue;
                }

                Log.Write($"dictation: not copied ({ex.GetType().Name})");
                return false;
            }
        }
    }

    internal static unsafe string ClassOf(IntPtr window)
    {
        var name = stackalloc char[256];
        return new string(name, 0, GetClassName(window, name, 256));
    }

    // ---- Windows' part ----

    private const uint Unicode = 0x0004;
    private const uint KeyUp = 0x0002;
    private const uint LimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevation = 20;

    private static Input Key(ushort key, ushort scan, uint flags) => new() { Type = 1, Key = key, Scan = scan, Flags = flags, Extra = IsletsOwn };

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

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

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
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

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
