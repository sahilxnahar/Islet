// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Preview;

/// <summary>
/// Hears the keyboard while the module is on.
///
/// Windows asks this before any program gets a key, and everybody's typing waits for the
/// answer. So it has a thread of its own that does nothing else, it makes nothing for the
/// garbage collector to pick up, and for every key but Space and Escape it compares a few
/// numbers. What there is to do is done elsewhere, afterwards.
/// </summary>
internal sealed partial class KeyHook : IDisposable
{
    private const int KeyboardLowLevel = 13, KeyDown = 0x100, KeyUp = 0x101, SysKeyDown = 0x104, SysKeyUp = 0x105, Quit = 0x12;

    private readonly KeyRules _rules = new();
    private readonly Action<KeyAct, FileList> _act;
    private readonly HookProc _callback;
    private readonly Func<bool> _inFileList;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private IntPtr _hook;
    private FileList _where;
    private volatile bool _open;
    private int _error;

    /// <param name="act">Called on the hook's own thread. It must hand the work to another and come back.</param>
    internal KeyHook(Action<KeyAct, FileList> act)
    {
        _act = act;
        _callback = Callback;
        _inFileList = () => (_where = Where.Now()).IsKnown;
        _thread = new Thread(Listen) { IsBackground = true, Name = "Preview: keys" }; // Not translated
        _thread.Start();
        _ready.Wait();

        if (_hook == IntPtr.Zero) throw new InvalidOperationException($"Windows would not let the preview hear the Space key (error {_error}).");
    }

    /// <summary>Whether a preview is on screen, which is when Space and Escape close one.</summary>
    internal bool PreviewIsOpen { get => _open; set => _open = value; }

    /// <summary>The longest any key has waited here, for the measuring.</summary>
    internal TimeSpan Slowest { get; private set; }

    internal long Keys { get; private set; }

    private void Listen()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(KeyboardLowLevel, _callback, GetModuleHandle(IntPtr.Zero), 0);
        _error = Marshal.GetLastPInvokeError();
        _ready.Set();
        if (_hook == IntPtr.Zero) return;

        // The calls arrive while this waits. Nothing is ever posted here but the end.
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
        {
        }

        UnhookWindowsHookEx(_hook);
    }

    private IntPtr Callback(int code, IntPtr message, IntPtr data)
    {
        if (code != 0) return CallNextHookEx(_hook, code, message, data);

        var began = Stopwatch.GetTimestamp();
        var take = Heard(message.ToInt32(), Marshal.ReadInt32(data));
        var took = Stopwatch.GetElapsedTime(began);
        if (took > Slowest) Slowest = took;
        Keys++;

        return take ? 1 : CallNextHookEx(_hook, code, message, data);
    }

    private bool Heard(int message, int key)
    {
        try
        {
            if (message is KeyUp or SysKeyUp) return _rules.Up(key);
            if (message is not (KeyDown or SysKeyDown)) return false;

            var answer = _rules.Down(key, message == SysKeyDown || WithModifier(key), Environment.TickCount64, _inFileList, _open);
            if (answer.Act != KeyAct.Nothing) _act(answer.Act, _where);
            return answer.Take;
        }
        catch (Exception ex)
        {
            // Out of here it would end the whole app, and the key is the person's either way.
            Log.Write($"preview: a key could not be looked at ({ex.GetType().Name})");
            return false;
        }
    }

    /// <summary>Asked only for the two keys it matters for.</summary>
    private static bool WithModifier(int key) =>
        key is KeyRules.Space or KeyRules.Escape &&
        (Held(0x10) || Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C));

    private static bool Held(int key) => GetAsyncKeyState(key) < 0;

    public void Dispose()
    {
        PostThreadMessage(_threadId, Quit, 0, 0);
        _thread.Join(2000);
        _ready.Dispose();
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Window;
        public uint Message;
        public IntPtr W, L;
        public uint Time;
        public int X, Y;
    }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static partial IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint thread);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(IntPtr hook);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Msg message, IntPtr window, uint from, uint to);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint thread, uint message, nint w, nint l);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial IntPtr GetModuleHandle(IntPtr name);
}
