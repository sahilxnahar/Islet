// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Islet.Modules.Desk.Harness;

/// <summary>The pointer, the keyboard and the clock, as the harness uses them.</summary>
internal static partial class Live
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int Dx; public int Dy; public uint Data; public uint Flags; public uint Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput { public ushort Vk; public ushort Scan; public uint Flags; public uint Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Explicit)]
    private struct Union { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public Union U; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size; public uint Time; }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(At point);

    [StructLayout(LayoutKind.Sequential)]
    private struct At { public int X; public int Y; }

    internal static IntPtr WindowAt(int x, int y) => WindowFromPoint(new At { X = x, Y = y });

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnableWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool enable);

    internal static void SetForegroundWindow(IntPtr hwnd) => NativeMethods.SetForegroundWindow(hwnd);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr SetCapture(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ReleaseCapture();

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(IntPtr hwnd, [Out] char[] text, int max);

    internal static string TitleOf(IntPtr hwnd)
    {
        var buffer = new char[256];
        return new string(buffer, 0, Math.Max(0, GetWindowText(hwnd, buffer, buffer.Length)));
    }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowText(IntPtr hwnd, string text);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    internal static void SetOwner(IntPtr hwnd, IntPtr owner) => SetWindowLongPtr(hwnd, -8, owner);

    internal static IntPtr OwnedBy(IntPtr main)
    {
        var found = IntPtr.Zero;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (NativeMethods.IsWindowVisible(hwnd) && NativeMethods.GetWindow(hwnd, 4) == main) found = hwnd;
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    internal static bool IsCloaked(IntPtr hwnd) => DwmGetWindowAttribute(hwnd, 14, out var cloaked, 4) == 0 && cloaked != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct IconId { public int Size; public IntPtr Window; public uint Id; public Guid Item; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box { public int L; public int T; public int R; public int B; }

    [LibraryImport("shell32.dll")]
    private static partial int Shell_NotifyIconGetRect(ref IconId icon, out Box where);

    /// <summary>Asks Explorer where an icon is. It only knows for icons it has.</summary>
    internal static bool HasIcon(IntPtr owner, uint id)
    {
        var icon = new IconId { Size = Marshal.SizeOf<IconId>(), Window = owner, Id = id };
        return Shell_NotifyIconGetRect(ref icon, out _) == 0;
    }

    internal static void RemoveIcon(IntPtr owner, uint id)
    {
        var data = new NativeMethods.NotifyIconData
        {
            Size = Marshal.SizeOf<NativeMethods.NotifyIconData>(), Window = owner, Id = id, Tip = "", Info = "", InfoTitle = "",
        };
        NativeMethods.ShellNotifyIcon(NativeMethods.NimDelete, ref data);
    }

    /// <summary>
    /// Puts a window in front the way a person does. Asking for it is refused, because this
    /// process is not the one being used. Presses nothing unless the window is what is there.
    /// </summary>
    internal static void ClickInto(IntPtr window)
    {
        NativeMethods.GetCursorPos(out var home);
        NativeMethods.SetWindowPos(window, NativeMethods.HwndTopmost, 0, 0, 0, 0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        NativeMethods.GetWindowRect(window, out var at);
        var (x, y) = ((at.Left + at.Right) / 2, (at.Top + at.Bottom) / 2);
        SetCursorPos(x, y);
        Wait(50);

        if (WindowAt(x, y) == window)
        {
            Button(true);
            Button(false);
        }

        Wait(150);
        SetCursorPos(home.X, home.Y);
    }

    internal static void Chord(ushort[] modifiers, ushort key)
    {
        foreach (var modifier in modifiers) Key(modifier, true);
        Key(key, true);
        Key(key, false);
        for (var i = modifiers.Length - 1; i >= 0; i--) Key(modifiers[i], false);
    }

    private static readonly List<string> Failures = [];
    private static int _passed;

    internal static void Check(string what, bool ok)
    {
        if (ok) _passed++;
        else Failures.Add(what);

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}");
    }

    internal static int Finish()
    {
        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {Failures.Count} failed.");
        return Failures.Count == 0 ? 0 : 1;
    }

    /// <summary>Runs the message loop for a while, which is all "waiting" can mean on this thread.</summary>
    internal static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static bool WaitUntil(Func<bool> ready, int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (!ready())
        {
            if (clock.ElapsedMilliseconds > milliseconds) return false;
            Wait(20);
        }

        return true;
    }

    /// <summary>Somebody else is using this machine. Not until they stop for a moment.</summary>
    internal static bool WaitForPause()
    {
        for (var i = 0; i < 300; i++)
        {
            var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            GetLastInputInfo(ref info);
            if (unchecked((uint)Environment.TickCount - info.Time) > 1500) return true;
            Thread.Sleep(100);
        }

        Console.WriteLine("  somebody is using the machine; nothing was tried");
        return false;
    }

    internal static void Move(int dx, int dy) => Send(Mouse(0x0001, dx, dy));

    internal static void Button(bool down) => Send(Mouse(down ? 0x0002u : 0x0004u, 0, 0));

    internal static void Key(ushort vk, bool down) =>
        Send(new Input { Type = 1, U = new Union { Key = new KeyInput { Vk = vk, Flags = down ? 0u : 2u } } });

    private static Input Mouse(uint flags, int dx, int dy) =>
        new() { Type = 0, U = new Union { Mouse = new MouseInput { Dx = dx, Dy = dy, Flags = flags } } };

    private static void Send(params Input[] inputs) =>
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
}
