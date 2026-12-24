// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Desk.Probe;

/// <summary>Everything the probe asks Windows for.</summary>
internal static partial class Win
{
    internal delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    internal delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    internal delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr W; public IntPtr L; public uint Time; public Point Pt; public uint Private; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WndClass
    {
        public uint Size; public uint Style; public IntPtr Proc; public int ClsExtra; public int WndExtra;
        public IntPtr Instance; public IntPtr Icon; public IntPtr Cursor; public IntPtr Background;
        public IntPtr Menu; public IntPtr Name; public IntPtr IconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput { public int Dx; public int Dy; public uint Data; public uint Flags; public uint Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyInput { public ushort Vk; public ushort Scan; public uint Flags; public uint Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input { public uint Type; public InputUnion U; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawDevice { public ushort Page; public ushort Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LastInput { public uint Size; public uint Time; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MovePoint { public int X; public int Y; public uint Time; public IntPtr Extra; }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    internal static partial ushort RegisterClassEx(ref WndClass c);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    internal static partial IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    internal static partial int GetMessage(out Msg m, IntPtr hwnd, uint min, uint max);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PeekMessage(out Msg m, IntPtr hwnd, uint min, uint max, uint remove);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    internal static partial IntPtr DispatchMessage(ref Msg m);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TranslateMessage(ref Msg m);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    internal static partial IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWindowsHookEx(IntPtr hook);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterRawInputDevices([In] RawDevice[] devices, uint count, uint size);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out Point p);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr WindowFromPoint(Point p);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassNameCore(IntPtr hwnd, [Out] char[] text, int max);

    internal static string ClassOf(IntPtr hwnd)
    {
        var buffer = new char[128];
        var n = GetClassNameCore(hwnd, buffer, buffer.Length);
        return n <= 0 ? "(none)" : new string(buffer, 0, n);
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(IntPtr hwnd, int cmd);

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int i);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int L; public int T; public int R; public int B; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(IntPtr hwnd, out Rect r);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetWindow(IntPtr hwnd, uint cmd);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetLastInputInfo(ref LastInput i);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetMouseMovePointsEx(uint size, ref MovePoint at, [Out] MovePoint[] buffer, int count, uint resolution);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr SetCapture(IntPtr hwnd);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ReleaseCapture();

    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int vk);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWinEvent(IntPtr hook);

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentThreadId();

    [LibraryImport("kernel32.dll")]
    internal static partial IntPtr GetCurrentThread();

    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    internal static partial IntPtr GetModuleHandle(IntPtr name);

    private static readonly List<WndProc> Kept = [];

    /// <summary>A bare window of our own, with the delegate kept alive for as long as the process.</summary>
    internal static IntPtr Create(string cls, uint ex, uint style, int x, int y, int w, int h, IntPtr parent, WndProc proc)
    {
        Kept.Add(proc);

        // A class keeps the procedure it was registered with, so a second window that
        // reused a name would quietly talk to the first one's code.
        cls += Kept.Count;
        var c = new WndClass
        {
            Size = (uint)Marshal.SizeOf<WndClass>(),
            Proc = Marshal.GetFunctionPointerForDelegate(proc),
            Instance = GetModuleHandle(IntPtr.Zero),
            Name = Marshal.StringToHGlobalUni(cls),
            Background = 6,
        };
        RegisterClassEx(ref c);
        return CreateWindowEx(ex, cls, cls, style, x, y, w, h, parent, IntPtr.Zero, c.Instance, IntPtr.Zero);
    }

    internal static Input Move(int dx, int dy) => new() { Type = 0, U = new InputUnion { Mouse = new MouseInput { Dx = dx, Dy = dy, Flags = 0x0001 } } };

    internal static Input Button(uint flags) => new() { Type = 0, U = new InputUnion { Mouse = new MouseInput { Flags = flags } } };

    internal static Input Key(ushort vk, bool up) => new() { Type = 1, U = new InputUnion { Key = new KeyInput { Vk = vk, Flags = up ? 2u : 0u } } };

    internal static void Send(params Input[] inputs) => _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    internal static double IdleSeconds()
    {
        var i = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        GetLastInputInfo(ref i);
        return unchecked((uint)Environment.TickCount - i.Time) / 1000.0;
    }

    /// <summary>Somebody is using this machine. Wait for them to pause before moving their pointer.</summary>
    internal static bool WaitForPause(double seconds, double giveUpAfter)
    {
        var began = Environment.TickCount64;
        while (IdleSeconds() < seconds)
        {
            if (Environment.TickCount64 - began > giveUpAfter * 1000) return false;
            Thread.Sleep(100);
        }
        return true;
    }
}
