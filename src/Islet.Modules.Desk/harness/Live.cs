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
    internal static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr SetCapture(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ReleaseCapture();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(IntPtr hwnd, [Out] char[] text, int max);

    internal static string TitleOf(IntPtr hwnd)
    {
        var buffer = new char[256];
        return new string(buffer, 0, Math.Max(0, GetWindowText(hwnd, buffer, buffer.Length)));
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
