// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Islet.Modules.Desk.Harness;

/// <summary>A real pointer pushed into real corners. A few seconds of movement in all.</summary>
internal static class CornerTrial
{
    private static readonly List<CornerAction> Ran = [];
    private static int _width;
    private static int _height;

    internal static int Run()
    {
        if (!Live.WaitForPause()) return 2;

        _width = Live.GetSystemMetrics(0);
        _height = Live.GetSystemMetrics(1);
        NativeMethods.GetCursorPos(out var home);

        new DeskOptions
        {
            HotCorners = true,
            TopLeft = new() { Action = CornerAction.TaskView, DwellMs = 150 },
            TopRight = new() { Action = CornerAction.ShowDesktop, DwellMs = 0, Key = CornerKey.Shift },
            BottomLeft = new() { Action = CornerAction.NotificationCentre, DwellMs = 150 },
            BottomRight = new() { Action = CornerAction.Nothing },
        }.Save();

        var module = new DeskModule { RunAction = Ran.Add };
        module.Start();

        try
        {
            var corners = module.Corners!;
            Live.Check("three corners have something to do, and three are watched", corners.Watching == 3);
            Live.Check("nothing is ticking while the pointer is elsewhere", !corners.IsLooking);

            Push(-1, -1);
            Live.Check("a push into the top left runs its action", Expect(CornerAction.TaskView));
            Live.Check("a click there would reach whatever is underneath", !IsOurs(0, 0));
            Live.Wait(500);
            Live.Check("staying there does not run it again", Ran.Count == 1);
            Leave();
            Live.Check("leaving stops the looking", !corners.IsLooking);
            Live.Check("and the corner is listening again", IsOurs(0, 0));
            Push(-1, -1);
            Live.Check("a second push runs it a second time", Expect(CornerAction.TaskView, 2));
            Leave();

            Ran.Clear();
            Push(-1, -1);
            Live.Move(200, 200);
            Live.Wait(400);
            Live.Check("a pointer that only brushes the corner runs nothing", Ran.Count == 0);

            Push(1, -1);
            Live.Wait(200);
            Live.Check("the top right wants Shift, and does nothing without it", Ran.Count == 0);
            Live.Key(NativeMethods.VkShift, true);
            Live.Wait(150);
            Live.Key(NativeMethods.VkShift, false);
            Live.Check("and runs with it", Expect(CornerAction.ShowDesktop));
            Leave();

            Ran.Clear();
            Push(-1, 1);
            Live.Check("the bottom left works, on top of the taskbar", Expect(CornerAction.NotificationCentre));
            Leave();

            Ran.Clear();
            Push(1, 1);
            Live.Wait(300);
            Live.Check("the bottom right has nothing to do and does nothing", Ran.Count == 0 && !corners.IsLooking);

            Drag();
            Covered();
            FullScreenProgram(corners);
        }
        finally
        {
            Live.SetCursorPos(home.X, home.Y);
            module.Stop();
        }

        Live.Check("switched off, the corners belong to somebody else again", !IsOurs(0, 0));
        return Live.Finish();
    }

    private static void Drag()
    {
        Ran.Clear();
        using var pad = OwnWindow(300, 300, 160, 120, onMessage: (hwnd, message) =>
        {
            if (message == 0x0201) Live.SetCapture(hwnd);
            if (message == 0x0202) Live.ReleaseCapture();
        });

        Live.SetCursorPos(360, 350);
        Live.Wait(60);

        // Looked at immediately before pressing anything, and not at the start: a click
        // that lands in somebody's window is theirs.
        if (Live.WindowAt(360, 350) != pad.Handle)
        {
            Live.Check("a drag dropped in a corner (our own window was covered, so not tried)", false);
            return;
        }

        Live.Button(true);
        Live.Wait(30);
        Travel(-1, -1);
        Live.Wait(400);
        Live.Check("holding a button in the corner runs nothing", Ran.Count == 0);
        Live.Button(false);
        Live.Wait(500);
        Live.Check("nor does letting go of it there", Ran.Count == 0);
        Leave();
    }

    private static void Covered()
    {
        using var over = OwnWindow(0, 0, 200, 60);

        // Looked at before any message is handled, or the corner has already recovered.
        NativeMethods.SetWindowPos(over.Handle, NativeMethods.HwndTopmost, 0, 0, 0, 0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        Live.Check("(it is covered to begin with)", !IsOurs(0, 0));
        Live.SetForegroundWindow(over.Handle);
        Live.Wait(150);
        Live.Check("covered by another always-on-top window, the corner gets back on top", IsOurs(0, 0));
    }

    private static void FullScreenProgram(HotCorners corners)
    {
        Ran.Clear();
        using (var film = OwnWindow(0, 0, _width, _height))
        {
            Live.SetForegroundWindow(film.Handle);
            Live.Wait(150);

            if (NativeMethods.GetForegroundWindow() != film.Handle)
            {
                Live.Check("a full-screen program (ours could not get in front, so not tried)", false);
                return;
            }

            Live.Check("a full-screen program has no window of ours over it", !IsOurs(0, 0));
            Push(-1, -1);
            Live.Wait(400);
            Live.Check("a push over a full-screen program runs nothing", Ran.Count == 0);
        }

        Live.Wait(500);
        Live.Check("nor does the program closing with the pointer still there", Ran.Count == 0);
        Leave();
        Live.Check("the corner comes back afterwards", IsOurs(0, 0) && !corners.IsLooking);
    }

    private static bool Expect(CornerAction action, int times = 1) =>
        Live.WaitUntil(() => Ran.Count >= times, 600) && Ran.Count == times && Ran[^1] == action;

    /// <summary>By size as well as class: this harness's own stand-ins are the same class.</summary>
    private static bool IsOurs(int x, int y)
    {
        var window = Live.WindowAt(x, y);
        return NativeMethods.ClassOf(window) == "Islet.Desk" &&
               NativeMethods.GetWindowRect(window, out var r) && r.Right - r.Left == 1 && r.Bottom - r.Top == 1;
    }

    private static void Push(int x, int y)
    {
        Live.SetCursorPos(x < 0 ? 180 : _width - 180, y < 0 ? 180 : _height - 180);
        Travel(x, y);
    }

    private static void Travel(int x, int y)
    {
        for (var i = 0; i < 10; i++)
        {
            Live.Move(x * 60, y * 60);
            Live.Wait(5);
        }
    }

    private static void Leave()
    {
        Live.SetCursorPos(_width / 2, _height / 2);
        Live.Wait(350);
    }

    private static BareWindow OwnWindow(int x, int y, int width, int height, Action<IntPtr, uint>? onMessage = null)
    {
        BareWindow? window = null;
        window = new BareWindow(NativeMethods.WsExTopmost | NativeMethods.WsExToolWindow, NativeMethods.WsPopup, x, y, width, height,
            (message, _, _) =>
            {
                if (window is not null) onMessage?.Invoke(window.Handle, message);
                return null;
            });
        NativeMethods.ShowWindow(window.Handle, NativeMethods.SwShowNoActivate);
        Live.Wait(50);
        return window;
    }

    /// <summary>What the feature costs with nobody touching a corner: this whole process, on and off.</summary>
    internal static int Cost()
    {
        var process = Process.GetCurrentProcess();
        Live.Wait(500);

        foreach (var on in new[] { false, true })
        {
            new DeskOptions { HotCorners = on, TopLeft = All(), TopRight = All(), BottomLeft = All(), BottomRight = All() }.Save();
            var module = new DeskModule { RunAction = _ => { } };
            process.Refresh();
            var threads = process.Threads.Count;
            var bytes = process.PrivateMemorySize64;
            module.Start();
            Live.Wait(1000);

            process.Refresh();
            var cpu = process.TotalProcessorTime;
            Live.Wait(5000);
            process.Refresh();
            Console.WriteLine($"  corners {(on ? "on " : "off")}  {(process.TotalProcessorTime - cpu).TotalMilliseconds,6:n1} ms CPU in 5 s, " +
                              $"{process.Threads.Count - threads:+0;-0;0} threads, {(process.PrivateMemorySize64 - bytes) / 1024.0:n0} KB more than before it started");
            module.Stop();
        }

        return 0;

        static CornerSetting All() => new() { Action = CornerAction.ShowDesktop };
    }

    /// <summary>The three actions that can be tried without disturbing anybody for long, for real.</summary>
    internal static int Actions()
    {
        if (!Live.WaitForPause()) return 2;

        foreach (var (action, back) in new[]
                 {
                     (CornerAction.ShowDesktop, CornerAction.ShowDesktop),
                     (CornerAction.TaskView, CornerAction.TaskView),
                     (CornerAction.NotificationCentre, CornerAction.NotificationCentre),
                 })
        {
            var before = NativeMethods.GetForegroundWindow();
            DeskActions.Run(action);
            var clock = Stopwatch.StartNew();
            Live.WaitUntil(() => NativeMethods.GetForegroundWindow() != before, 2500);
            var took = clock.ElapsedMilliseconds;
            Live.Wait(400);
            Console.WriteLine($"  {action,-20} front went from {NativeMethods.ClassOf(before)} to {NativeMethods.ClassOf(NativeMethods.GetForegroundWindow())} in {took} ms{ShellTitle()}");

            // Asking for the notification centre again leaves it open. Escape closes it, and
            // is sent only while a window of the shell's own is what would receive it.
            if (action != CornerAction.NotificationCentre) DeskActions.Run(back);
            else if (ShellTitle().Length > 0) { Live.Key(0x1B, true); Live.Key(0x1B, false); }
            Live.Wait(900);
            Console.WriteLine($"  {"",-20} and after putting it back, {NativeMethods.ClassOf(NativeMethods.GetForegroundWindow())}");
        }

        return 0;
    }

    private static string ShellTitle()
    {
        var window = NativeMethods.GetForegroundWindow();
        return NativeMethods.ClassOf(window) == "Windows.UI.Core.CoreWindow" ? $" (\"{Live.TitleOf(window)}\")" : "";
    }
}
