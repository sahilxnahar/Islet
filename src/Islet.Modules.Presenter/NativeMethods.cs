// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Presenter;

internal static partial class NativeMethods
{
    internal const int GwlStyle = -16;
    internal const int GwlExStyle = -20;

    internal const int WsPopup = unchecked((int)0x80000000);
    internal const int WsVisible = 0x10000000;

    internal const int WsExTopmost = 0x00000008;
    internal const int WsExTransparent = 0x00000020;
    internal const int WsExToolWindow = 0x00000080;
    internal const int WsExLayered = 0x00080000;
    internal const int WsExNoActivate = 0x08000000;

    internal static readonly IntPtr Topmost = new(-1);
    internal static readonly IntPtr MessageOnly = new(-3);

    internal const uint SwpNoSize = 0x0001;
    internal const uint SwpNoMove = 0x0002;
    internal const uint SwpNoZOrder = 0x0004;
    internal const uint SwpNoActivate = 0x0010;
    internal const uint SwpShow = 0x0040;
    internal const uint SwpHide = 0x0080;
    internal const uint SwpNoOwner = 0x0200;

    internal const int WmClose = 0x0010;
    internal const int WmPaint = 0x000F;
    internal const int WmEraseBackground = 0x0014;
    internal const int WmMouseActivate = 0x0021;
    internal const int WmDisplayChange = 0x007E;
    internal const int WmInput = 0x00FF;
    internal const int WmTimer = 0x0113;
    internal const int WmMouseMove = 0x0200;
    internal const int WmLeftDown = 0x0201;
    internal const int WmLeftUp = 0x0202;
    internal const int WmRightDown = 0x0204;
    internal const int WmRightUp = 0x0205;
    internal const int WmMiddleDown = 0x0207;
    internal const int WmMiddleUp = 0x0208;
    internal const int WmMouseWheel = 0x020A;
    internal const int WmApp = 0x8000;
    internal const int WmQuit = 0x0012;

    internal static readonly IntPtr DoNotActivate = new(3);

    /// <summary>The window is on the screen and in no copy of it. Windows 10 version 2004 and later.</summary>
    internal const uint AffinityLeftOut = 0x11;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Size
    {
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    // ---- windows ----

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowClass
    {
        public int Size;
        public uint Style;
        public IntPtr Procedure;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background, Menu, Name, SmallIcon;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    internal static partial ushort RegisterClass(in WindowClass definition);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial IntPtr CreateWindow(
        int exStyle, string name, string title, int style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr extra);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    internal static partial IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(IntPtr window);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    internal static partial IntPtr GetModuleHandle(IntPtr name);

    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    internal static partial IntPtr LoadCursor(IntPtr instance, IntPtr name);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    internal static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    internal static partial int SetWindowLong(IntPtr window, int index, int value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetWindow(IntPtr window, uint which);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetClassName(IntPtr window, [Out] char[] text, int count);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(IntPtr window, out Rect rect);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out Point point);

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int which);

    [LibraryImport("user32.dll", EntryPoint = "SetPropW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProp(IntPtr window, string name, IntPtr value);

    /// <summary>The taskbar steps back for a window as large as the screen, unless that window says this.</summary>
    internal static void NotAFullScreenProgram(IntPtr window) => SetProp(window, "NonRudeHWND", 1);

    // ---- the screen, and pictures of it ----

    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant, Colours;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PaintStruct
    {
        public IntPtr Dc;
        public int Erase;
        public Rect Area;
        public int Restore, Update;
        public long Reserved1, Reserved2, Reserved3, Reserved4;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Blend
    {
        public byte Operation, Flags, Alpha, Format;
    }

    internal const uint SrcCopy = 0x00CC0020;

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetDC(IntPtr window);

    [LibraryImport("user32.dll")]
    internal static partial int ReleaseDC(IntPtr window, IntPtr dc);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr BeginPaint(IntPtr window, out PaintStruct paint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EndPaint(IntPtr window, in PaintStruct paint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UpdateWindow(IntPtr window);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UpdateLayeredWindow(
        IntPtr window, IntPtr screen, in Point to, in Size size, IntPtr from, in Point start, uint key, in Blend blend, uint flags);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr CreateCompatibleDC(IntPtr dc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteDC(IntPtr dc);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial IntPtr CreateDIBSection(IntPtr dc, in BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr SelectObject(IntPtr dc, IntPtr thing);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteObject(IntPtr thing);

    [LibraryImport("gdi32.dll")]
    internal static partial IntPtr GetStockObject(int which);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool BitBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, uint operation);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GdiFlush();

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmFlush();

    // Packed: the header says so, and the two flags would otherwise land in the wrong place.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct ThumbnailProperties
    {
        public uint Flags;
        public Rect Destination, Source;
        public byte Opacity;
        public int Visible, ClientOnly;
    }

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmUnregisterThumbnail(IntPtr thumbnail);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmUpdateThumbnailProperties(IntPtr thumbnail, in ThumbnailProperties properties);

    // ---- the mouse ----

    [StructLayout(LayoutKind.Sequential)]
    internal struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam, LParam;
        public uint Time;
        public Point At;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CursorInfo
    {
        public int Size, Flags;
        public IntPtr Cursor;
        public Point At;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    internal static partial IntPtr SetWindowsHook(int kind, IntPtr callback, IntPtr module, uint thread);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWindowsHookEx(IntPtr hook);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    internal static partial int GetMessage(out Message message, IntPtr window, uint from, uint to);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    internal static partial IntPtr DispatchMessage(in Message message);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    internal static partial void PostQuitMessage(int code);

    [LibraryImport("user32.dll")]
    internal static partial UIntPtr SetTimer(IntPtr window, UIntPtr id, uint wait, IntPtr callback);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool KillTimer(IntPtr window, UIntPtr id);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorInfo(ref CursorInfo info);

    // ---- which window is in front ----

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate void WinEventProc(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr SetWinEventHook(uint from, uint to, IntPtr module, IntPtr callback, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWinEvent(IntPtr hook);

    // ---- the keyboard ----

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawDevice
    {
        public ushort Page, Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawKeyboard
    {
        public uint Type, Size;
        public IntPtr Device, WParam;
        public ushort MakeCode, Flags, Reserved, VKey;
        public uint Message, Extra;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterRawInputDevices(in RawDevice device, uint count, uint size);

    [LibraryImport("user32.dll")]
    internal static unsafe partial uint GetRawInputData(IntPtr input, uint command, void* data, ref uint size, uint header);

    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetKeyboardLayout(uint thread);

    [LibraryImport("user32.dll")]
    internal static unsafe partial int ToUnicodeEx(uint key, uint scan, byte* state, char* text, int room, uint flags, IntPtr layout);
}
