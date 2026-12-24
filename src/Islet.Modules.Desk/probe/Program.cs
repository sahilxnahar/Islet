// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Islet.Modules.Desk.Probe;

/// <summary>
/// corner-cost     what four ways of noticing a corner cost, still and moving
/// raw-conflict    whether one process can register for raw mouse input twice
/// corner-who      which window owns each corner, over a stretch of real use
/// corner-capture  what a corner window sees when a drag ends on top of it
/// focus           what an unelevated program can do about others taking the keyboard
/// focus-return    how well giving the keyboard back afterwards works
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        switch (args.Length > 0 ? args[0] : "")
        {
            case "corner-cost": CornerCost(); return 0;
            case "raw-conflict": RawConflict(); return 0;
            case "corner-who": CornerWho(args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 60); return 0;
            case "corner-capture": CornerCapture(); return 0;
            case "focus": return Focus.Run();
            case "focus-return": return Focus.Returning();
            case "focus-window": return Focus.Window(args[1]);
            case "focus-guard": return Focus.Guard(args[1], IntPtr.Parse(args[2], CultureInfo.InvariantCulture));
            default: Console.WriteLine("corner-cost | raw-conflict | corner-who [seconds] | corner-capture | focus | focus-return"); return 1;
        }
    }

    private static (int Left, int Top, int Right, int Bottom) Screen() =>
        (0, 0, Win.GetSystemMetrics(0), Win.GetSystemMetrics(1));

    private static IntPtr CornerWindow(int x, int y, Win.WndProc proc, uint extra = 0)
    {
        // TOPMOST | TOOLWINDOW | LAYERED | NOACTIVATE, POPUP
        var hwnd = Win.Create($"DeskProbeCorner{x}x{y}", 0x08080088 | extra, 0x80000000, x, y, 1, 1, IntPtr.Zero, proc);
        Win.SetLayeredWindowAttributes(hwnd, 0, 1, 2);
        Win.ShowWindow(hwnd, 4);
        return hwnd;
    }

    // ---- cost ----

    private static double _cyclesPerMicrosecond;

    private static void Calibrate()
    {
        Win.QueryThreadCycleTime(Win.GetCurrentThread(), out var a);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 300) Thread.SpinWait(50);
        Win.QueryThreadCycleTime(Win.GetCurrentThread(), out var b);
        _cyclesPerMicrosecond = (b - a) / clock.Elapsed.TotalMicroseconds;
    }

    /// <summary>One way of listening, on a thread of its own so that its cost is that thread's cost.</summary>
    private static void Measure(string name, Func<Action, Action> install, bool move)
    {
        var wakes = 0;
        ulong before = 0, after = 0;
        uint id = 0;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            id = Win.GetCurrentThreadId();
            var remove = install(() => wakes++);
            Pump(150);
            wakes = 0;
            Win.QueryThreadCycleTime(Win.GetCurrentThread(), out before);
            ready.Set();
            while (Win.GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) Win.DispatchMessage(ref m);
            Win.QueryThreadCycleTime(Win.GetCurrentThread(), out after);
            remove();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();

        var clock = Stopwatch.StartNew();
        var sent = 0;
        if (move)
        {
            // 1 px out and back, so the pointer never goes anywhere.
            while (clock.ElapsedMilliseconds < 1000)
            {
                Win.Send(Win.Move((sent & 1) == 0 ? 1 : -1, 0));
                sent++;
                var next = sent * 1000L;
                while (clock.Elapsed.TotalMicroseconds < next) Thread.SpinWait(20);
            }
            if ((sent & 1) == 1) Win.Send(Win.Move(-1, 0));
        }
        else Thread.Sleep(2000);

        var seconds = clock.Elapsed.TotalSeconds;
        Win.PostThreadMessage(id, 0x0012, IntPtr.Zero, IntPtr.Zero);
        thread.Join();
        var us = (after - before) / _cyclesPerMicrosecond;
        Console.WriteLine($"  {name,-26} {(move ? "moving" : "still "),-7} {wakes / seconds,8:n1} wakes/s  {us / seconds / 1000,8:n3} ms CPU/s" +
                          (sent > 0 ? $"  {us / Math.Max(1, wakes),6:n1} us each, {sent} moves sent" : ""));
    }

    private static void CornerCost()
    {
        Calibrate();
        Console.WriteLine($"{_cyclesPerMicrosecond:n0} cycles per microsecond");

        Win.HookProc? kept = null;
        Action Hook(Action wake)
        {
            var hook = IntPtr.Zero;
            kept = (code, w, l) =>
            {
                wake();
                var x = Marshal.ReadInt32(l);
                var y = Marshal.ReadInt32(l, 4);
                if (x == 0 && y == 0) GC.KeepAlive(kept);
                return Win.CallNextHookEx(hook, code, w, l);
            };
            hook = Win.SetWindowsHookEx(14, kept, Win.GetModuleHandle(IntPtr.Zero), 0);
            return () => Win.UnhookWindowsHookEx(hook);
        }

        Action Raw(Action wake)
        {
            var hwnd = Win.Create("DeskProbeRaw", 0, 0, 0, 0, 0, 0, -3, (h, m, w, l) =>
            {
                if (m == 0x00FF) { wake(); Win.GetCursorPos(out _); }
                return Win.DefWindowProc(h, m, w, l);
            });
            Register(hwnd);
            return () => Win.DestroyWindow(hwnd);
        }

        Action Corners(Action wake)
        {
            var (l, t, r, b) = Screen();
            Win.WndProc proc = (h, m, w, p) => { wake(); return Win.DefWindowProc(h, m, w, p); };
            IntPtr[] all = [CornerWindow(l, t, proc), CornerWindow(r - 1, t, proc), CornerWindow(l, b - 1, proc), CornerWindow(r - 1, b - 1, proc)];
            return () => { foreach (var h in all) Win.DestroyWindow(h); };
        }

        Action Poll(Action wake)
        {
            var timer = Win.Create("DeskProbePoll", 0, 0, 0, 0, 0, 0, -3, (h, m, w, l) =>
            {
                if (m == 0x0113) { wake(); Win.GetCursorPos(out _); }
                return Win.DefWindowProc(h, m, w, l);
            });
            SetTimer(timer, 1, 100, IntPtr.Zero);
            return () => Win.DestroyWindow(timer);
        }

        Console.WriteLine("Still (nobody should touch the mouse):");
        Win.WaitForPause(2, 60);
        Measure("low-level hook", Hook, false);
        Measure("raw input", Raw, false);
        Measure("four 1 px windows", Corners, false);
        Measure("100 ms poll", Poll, false);
        Console.WriteLine("Moving, 1 px out and back:");
        Win.WaitForPause(2, 60);
        Measure("low-level hook", Hook, true);
        Measure("raw input", Raw, true);
        Measure("four 1 px windows", Corners, true);
        Measure("100 ms poll", Poll, true);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetTimer(IntPtr hwnd, IntPtr id, uint ms, IntPtr proc);

    private static void Register(IntPtr target)
    {
        var ok = Win.RegisterRawInputDevices([new Win.RawDevice { Page = 1, Usage = 2, Flags = 0x100, Target = target }], 1,
            (uint)Marshal.SizeOf<Win.RawDevice>());
        if (!ok) Console.WriteLine($"  registration failed {Marshal.GetLastWin32Error()}");
    }

    private static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms)
        {
            while (Win.PeekMessage(out var m, IntPtr.Zero, 0, 0, 1)) { Win.TranslateMessage(ref m); Win.DispatchMessage(ref m); }
            Thread.Sleep(1);
        }
    }

    // ---- raw input twice ----

    private static void RawConflict()
    {
        int first = 0, second = 0;
        var a = Win.Create("DeskProbeRawA", 0, 0, 0, 0, 0, 0, -3, (h, m, w, l) => { if (m == 0xFF) first++; return Win.DefWindowProc(h, m, w, l); });
        var b = Win.Create("DeskProbeRawB", 0, 0, 0, 0, 0, 0, -3, (h, m, w, l) => { if (m == 0xFF) second++; return Win.DefWindowProc(h, m, w, l); });

        void Nudge() { for (var i = 0; i < 20; i++) Win.Send(Win.Move((i & 1) == 0 ? 1 : -1, 0)); Pump(150); }

        Register(a);
        Nudge();
        Console.WriteLine($"first window registered:             first saw {first}, second saw {second}");
        first = second = 0;
        Register(b);
        Nudge();
        Console.WriteLine($"second window registered as well:    first saw {first}, second saw {second}");
        Win.DestroyWindow(b);
        first = second = 0;
        Nudge();
        Console.WriteLine($"second window destroyed:             first saw {first}");
    }

    // ---- who owns the corners ----

    private static void CornerWho(int seconds)
    {
        var (l, t, r, b) = Screen();
        (string Name, int X, int Y)[] at = [("top left", l, t), ("top right", r - 1, t), ("bottom left", l, b - 1), ("bottom right", r - 1, b - 1)];

        // Click-through, so that watching does not get in anybody's way. What is above
        // them is read off the z-order instead of by hit-testing.
        Win.WndProc proc = (h, m, w, p) => Win.DefWindowProc(h, m, w, p);
        var mine = at.Select(c => CornerWindow(c.X, c.Y, proc, 0x20)).ToArray();
        var last = new string[4];
        var clock = Stopwatch.StartNew();
        var lost = new double[4];
        var foreground = IntPtr.Zero;
        var switches = 0;
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            Pump(100);
            var now = Win.GetForegroundWindow();
            if (now != foreground) { foreground = now; switches++; Console.WriteLine($"  {clock.Elapsed.TotalSeconds,6:n1}s foreground is now a {Win.ClassOf(now)}"); }
            for (var i = 0; i < 4; i++)
            {
                var above = Above(mine[i], at[i].X, at[i].Y);
                if (above.Length > 0) lost[i] += 0.1;
                if (above == last[i]) continue;
                last[i] = above;
                Console.WriteLine($"  {clock.Elapsed.TotalSeconds,6:n1}s {at[i].Name,-13} {(above.Length == 0 ? "ours is on top" : "covered by " + above)}");
            }
        }
        for (var i = 0; i < 4; i++) Console.WriteLine($"  {at[i].Name,-13} covered for {lost[i]:n1}s of {seconds}s");
        Console.WriteLine($"  {switches} foreground changes");
        foreach (var h in mine) Win.DestroyWindow(h);
    }

    private static string Above(IntPtr mine, int x, int y)
    {
        var names = new List<string>();
        for (var h = Win.GetWindow(mine, 3); h != IntPtr.Zero; h = Win.GetWindow(h, 3))
        {
            if (!Win.IsWindowVisible(h) || !Win.GetWindowRect(h, out var r)) continue;
            if (x < r.L || x >= r.R || y < r.T || y >= r.B) continue;
            if (Win.DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0) continue;
            names.Add(Win.ClassOf(h));
        }
        return string.Join(", ", names);
    }

    // ---- a drag that ends in the corner ----

    private static void CornerCapture()
    {
        if (!Win.WaitForPause(3, 120)) { Console.WriteLine("somebody is using the machine"); return; }
        var (l, t, _, _) = Screen();
        Win.GetCursorPos(out var home);
        var clock = Stopwatch.StartNew();
        var history = new Win.MovePoint[16];

        var corner = IntPtr.Zero;
        corner = CornerWindow(l, t, (h, m, w, p) =>
        {
            if (m is 0x0200 or 0x0084)
            {
                Win.GetCursorPos(out var c);
                var at = new Win.MovePoint { X = c.X, Y = c.Y };
                var n = Win.GetMouseMovePointsEx((uint)Marshal.SizeOf<Win.MovePoint>(), ref at, history, history.Length, 1);
                if (n < 0)
                {
                    for (var res = 1u; n < 0 && res <= 2; res++)
                        for (var off = 0; n < 0 && off <= 2; off++)
                        {
                            at = new Win.MovePoint { X = (c.X - off) & 0xFFFF, Y = (c.Y - off) & 0xFFFF };
                            n = Win.GetMouseMovePointsEx((uint)Marshal.SizeOf<Win.MovePoint>(), ref at, history, history.Length, res);
                            if (n > 0) Console.WriteLine($"        found with resolution {res}, offset -{off}");
                        }
                }
                var tail = n > 0 ? string.Join(" ", history.Take(Math.Min(n, 4)).Select(q => $"({q.X},{q.Y} -{unchecked((uint)Environment.TickCount - q.Time)}ms)")) : $"error {Marshal.GetLastWin32Error()}";
                Console.WriteLine($"  {clock.ElapsedMilliseconds,5} corner sees {(m == 0x200 ? "WM_MOUSEMOVE" : "WM_NCHITTEST")} buttons {w:x} left {(Win.GetAsyncKeyState(1) < 0 ? "down" : "up")} history {n}: {tail}");
            }
            return Win.DefWindowProc(h, m, w, p);
        });

        var pad = Win.Create("DeskProbePad", 0x08000088, 0x90000000, 300, 300, 120, 80, IntPtr.Zero, (h, m, w, p) =>
        {
            if (m == 0x0201) Win.SetCapture(h);
            if (m == 0x0202) Win.ReleaseCapture();
            return Win.DefWindowProc(h, m, w, p);
        });
        Pump(100);

        Console.WriteLine("plain push into the corner:");
        Win.SetCursorPos(200, 200); Pump(50);
        for (var i = 0; i < 12; i++) { Win.Send(Win.Move(-40, -40)); Pump(8); }
        Pump(300);

        Console.WriteLine("drag from our own window, released in the corner after 400 ms:");
        Win.SetCursorPos(350, 340); Pump(50);
        if (Win.WindowFromPoint(new Win.Point { X = 350, Y = 340 }) == pad)
        {
            Win.Send(Win.Button(0x0002)); Pump(30);
            for (var i = 0; i < 12; i++) { Win.Send(Win.Move(-60, -60)); Pump(8); }
            Pump(400);
            Console.WriteLine($"  {clock.ElapsedMilliseconds,5} releasing");
            Win.Send(Win.Button(0x0004));
            Pump(400);
        }
        else Console.WriteLine("  our window was covered; not pressing anything");

        Win.SetCursorPos(home.X, home.Y);
        Win.DestroyWindow(pad); Win.DestroyWindow(corner);
    }
}
