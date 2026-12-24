// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>
/// Hears the keyboard and the mouse while the bar is on the screen, and at no other time.
/// The bar never has the keyboard itself: the program with the selection has to keep it.
///
/// On a thread of its own that does nothing else, because Windows holds every key and every
/// move of the mouse until it has answered, and the UI thread may be drawing.
/// </summary>
internal sealed partial class BarInput : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly Rules _rules;
    private readonly Func<ScreenRect> _bar;
    private readonly Action<BarKey> _heard;
    private uint _id;
    private volatile bool _over;

    internal BarInput(bool hasKeys, Func<ScreenRect> bar, Action<BarKey> heard)
    {
        (_bar, _heard) = (bar, heard);
        _rules = new Rules(hasKeys, Enumerable.Range(8, 247).Where(static key => (GetAsyncKeyState(key) & 0x8000) != 0));
        // Not translated: the name is for a debugger.
        _thread = new Thread(Listen) { IsBackground = true, Name = "Islet: text bar", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        _ready.Wait();
    }

    internal void TakeKeys() => _rules.HasKeys = true;

    /// <summary>
    /// Which keys the bar takes, apart from Windows so that it can be checked. Every other key
    /// closes the bar and goes on to the program, as if the bar had not been there.
    /// </summary>
    internal sealed class Rules(bool hasKeys, IEnumerable<int> alreadyDown)
    {
        /// <summary>Those of the shortcut that called the bar, until they come up.</summary>
        private readonly HashSet<int> _old = [.. alreadyDown];

        /// <summary>Taken on the way down, so the way up is taken too.</summary>
        private readonly HashSet<int> _taken = [];

        internal volatile bool HasKeys = hasKeys;

        internal bool OwesKeys => _taken.Count > 0;

        /// <returns>Whether the key is kept from the program, and what it does to the bar.</returns>
        internal (bool Take, BarKey? Means) Key(int key, bool down, bool shift, bool others)
        {
            if (!down)
            {
                _old.Remove(key);
                return (_taken.Remove(key), null);
            }

            if (_old.Contains(key) || IsModifier(key)) return (false, null);
            if (key == 0x1B && !others && !shift) return Take(BarKey.Close);
            if (!HasKeys || others || (shift && key != 0x09)) return (false, BarKey.Close);

            return key switch
            {
                0x09 => Take(shift ? BarKey.Before : BarKey.Next),
                0x0D => Take(BarKey.Do),
                0x25 => Take(BarKey.Before),
                0x26 => Take(BarKey.Up),
                0x27 => Take(BarKey.Next),
                0x28 => Take(BarKey.Down),
                0x24 => Take(BarKey.First),
                0x23 => Take(BarKey.Last),
                _ => (false, BarKey.Close),
            };

            (bool, BarKey?) Take(BarKey means)
            {
                // Held down, Enter does it once.
                var again = !_taken.Add(key);
                return (true, again && means is (BarKey.Do or BarKey.Close) ? null : means);
            }
        }

        private static bool IsModifier(int key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0x14 or (>= 0xA0 and <= 0xA5);
    }

    private void Listen()
    {
        // Kept in fields of this method's frame for as long as Windows may call them.
        HookProcedure keys = OnKey, mouse = OnMouse;
        WindowEvent front = OnFront;
        _id = GetCurrentThreadId();
        _ = PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

        var module = GetModuleHandle(null);
        var keyHook = SetWindowsHookEx(LowLevelKeyboard, Marshal.GetFunctionPointerForDelegate(keys), module, 0);
        var mouseHook = SetWindowsHookEx(LowLevelMouse, Marshal.GetFunctionPointerForDelegate(mouse), module, 0);
        var frontHook = SetWinEventHook(ForegroundChanged, ForegroundChanged, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(front), 0, 0, 0);
        if (keyHook == IntPtr.Zero || mouseHook == IntPtr.Zero) Log.Write($"text-tools: the bar cannot hear the keyboard or the mouse ({Marshal.GetLastPInvokeError()})");
        _ready.Set();

        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Kind == Leave)
            {
                // Enter chose something and is still down. Its way up is not for the program,
                // which never saw it go down. Nobody holds a key for longer than this by accident.
                if (!_rules.OwesKeys) break;
                _ = SetTimer(IntPtr.Zero, 0, 700, IntPtr.Zero);
            }

            if (message.Kind == Timer || (_over && !_rules.OwesKeys)) break;
        }

        _ = UnhookWindowsHookEx(keyHook);
        _ = UnhookWindowsHookEx(mouseHook);
        _ = UnhookWinEvent(frontHook);
        GC.KeepAlive(keys);
        GC.KeepAlive(mouse);
        GC.KeepAlive(front);
    }

    private IntPtr OnKey(int code, IntPtr kind, IntPtr about)
    {
        if (code == 0)
        {
            var key = Marshal.ReadInt32(about);
            var down = kind is 0x0100 or 0x0104;
            if (!_over || !down)
            {
                var (take, means) = _rules.Key(key, down, Down(0x10), Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C));
                if (means is { } what) _heard(what);
                if (_over && !_rules.OwesKeys) _ = PostThreadMessage(_id, 0, IntPtr.Zero, IntPtr.Zero);
                if (take) return 1;
            }
        }

        return CallNextHookEx(IntPtr.Zero, code, kind, about);

        static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    }

    private IntPtr OnMouse(int code, IntPtr kind, IntPtr about)
    {
        // The buttons and the wheel. A move is let through as fast as can be.
        if (code == 0 && !_over && kind is 0x0201 or 0x0204 or 0x0207 or 0x020A or 0x020B or 0x020E)
        {
            if (!_bar().Contains(Marshal.ReadInt32(about), Marshal.ReadInt32(about, 4))) _heard(BarKey.Close);
        }

        return CallNextHookEx(IntPtr.Zero, code, kind, about);
    }

    private void OnFront(IntPtr hook, uint kind, IntPtr window, int thing, int child, uint thread, uint time)
    {
        if (!_over) _heard(BarKey.Close);
    }

    /// <summary>Does not wait: a key may still be down.</summary>
    public void Dispose()
    {
        if (_over) return;
        _over = true;
        _ = PostThreadMessage(_id, Leave, IntPtr.Zero, IntPtr.Zero);
        _ready.Dispose();
    }

    // ---- Windows' part ----

    private const int LowLevelKeyboard = 13;
    private const int LowLevelMouse = 14;
    private const uint ForegroundChanged = 0x0003;
    private const uint Leave = 0x8001;
    private const uint Timer = 0x0113;

    private delegate IntPtr HookProcedure(int code, IntPtr kind, IntPtr about);

    private delegate void WindowEvent(IntPtr hook, uint kind, IntPtr window, int thing, int child, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Window;
        public uint Kind;
        public IntPtr W, L;
        public uint Time;
        public int X, Y, Private;
    }

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr GetModuleHandle(string? name);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static partial IntPtr SetWindowsHookEx(int kind, IntPtr procedure, IntPtr module, uint thread);

    [LibraryImport("user32.dll")]
    private static partial int UnhookWindowsHookEx(IntPtr hook);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr kind, IntPtr about);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetWinEventHook(uint first, uint last, IntPtr module, IntPtr procedure, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int UnhookWinEvent(IntPtr hook);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, IntPtr window, uint first, uint last);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static partial int PeekMessage(out Message message, IntPtr window, uint first, uint last, uint remove);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    private static partial int PostThreadMessage(uint thread, uint message, IntPtr w, IntPtr l);

    [LibraryImport("user32.dll")]
    private static partial nuint SetTimer(IntPtr window, nuint id, uint milliseconds, IntPtr procedure);
}
