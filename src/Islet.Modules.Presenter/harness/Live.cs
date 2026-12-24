// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Presenter.Harness;

internal static partial class Program
{
    private static (PresenterModule Module, SmallScenery Scenery) Small(ScreenInfo screen)
    {
        SmallScenery? scenery = null;
        var ready = new ManualResetEventSlim();
        var module = new PresenterModule
        {
            OpenScenery = () =>
            {
                scenery = new SmallScenery(screen);
                ready.Set();
                return scenery;
            },
        };
        module.Start();
        module.Tools.Do(_ => { });
        ready.Wait();
        return (module, scenery!);
    }

    /// <summary>Runs on the thread of the tools and waits for it.</summary>
    private static void On(PresenterModule module, Action<Stage> what)
    {
        var done = new ManualResetEventSlim();
        module.Tools.Do(stage =>
        {
            try
            {
                what(stage);
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait(5000);
    }

    /// <summary>Lets the thread of the tools draw what it has.</summary>
    private static void Drawn() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);

    // ---- drawing ----

    private static void Draw()
    {
        App();
        var screen = Small();
        var b = screen.Bounds;
        var under = Plain(b, Brushes.White, "harness: paper");
        Order.Raise(under);
        var before = NativeMethods.GetForegroundWindow();
        var (module, scenery) = Small(screen);
        On(module, s => s.Use(Tool.Pen));
        Wait(250);

        // A line of 600 points, as fast as they can be taken. The first ones of a long line and
        // the last ones have to cost the same.
        var (first, last) = (new List<double>(), new List<double>());
        On(module, _ =>
        {
            var window = scenery.Layer!.Windows[0];
            window.Begin(new Point(20, 60));
            for (var i = 1; i <= 600; i++)
            {
                var began = Stopwatch.GetTimestamp();
                window.Continue([new Point(20 + (i * 0.55), 60 + (30 * Math.Sin(i / 20.0)))]);
                Drawn();
                (i <= 300 ? first : last).Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }
        });
        Console.WriteLine($"  a point of a line, small window, first half:  {Spread(first)}");
        Console.WriteLine($"  a point of a line, small window, second half: {Spread(last)}");
        On(module, _ => scenery.Layer!.Windows[0].Finish(keep: true));
        Wait(150);
        var red = Pixel(b.Left + (int)(20 * screen.Scale) + 1, b.Top + (int)(60 * screen.Scale));
        See("the line is on the screen", red is { R: > 180, G: < 120 }, $"{red}");

        var layer = scenery.Layer!;
        var handle = On1(module, () => Order.HandleOf(layer.Windows[0]));
        See("with a pen a click lands on it", (NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle) & NativeMethods.WsExTransparent) == 0 && WindowAt(b.Left + 200, b.Top + 200) == handle);
        On(module, s => s.Use(Tool.Mouse));
        Wait(100);
        See("with the mouse it lands on what is underneath", WindowAt(b.Left + 200, b.Top + 200) == new WindowInteropHelper(under).Handle, About(WindowAt(b.Left + 200, b.Top + 200)));
        var still = Pixel(b.Left + (int)(20 * screen.Scale) + 1, b.Top + (int)(60 * screen.Scale));
        See("and the line stays", still == red, $"{still}");
        See("none of it took the keyboard", !IsOurs(NativeMethods.GetForegroundWindow()), $"{About(before)} before, {About(NativeMethods.GetForegroundWindow())} now");

        // From the point to the light: until it can be read back from the screen.
        On(module, s =>
        {
            s.Clear();
            s.Use(Tool.Pen);
        });
        Wait(100);
        var seen = new List<double>();
        On(module, stage =>
        {
            var window = scenery.Layer!.Windows[0];
            window.Begin(new Point(20, 150));
            for (var i = 1; i <= 40; i++)
            {
                var began = Stopwatch.GetTimestamp();
                window.Continue([new Point(20 + (i * 8), 150)]);
                Drawn();
                var (x, y) = (b.Left + (int)((20 + (i * 8)) * screen.Scale) + 1, b.Top + (int)(150 * screen.Scale));
                while (Pixel(x, y).G > 200 && Stopwatch.GetElapsedTime(began).TotalMilliseconds < 200)
                {
                }

                seen.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }

            window.Finish(keep: false);
        });
        Console.WriteLine($"  from a point until it is on the screen: {Spread(seen)}");
        module.Stop();
        Wait(60);
        See("ended, and nothing is left", Pixel(b.Left + (int)(20 * screen.Scale) + 1, b.Top + (int)(60 * screen.Scale)) == (255, 255, 255));
        under.Close();

        // The same over the whole screen, which is what it costs in earnest. It is clear, and
        // the clicks of somebody who comes back go through.
        var real = Screens.Primary()!;
        var (whole, its) = Small(real);
        On(whole, s =>
        {
            s.Use(Tool.Pen);
            s.ShowToolbar(false);
        });
        Wait(200);
        On(whole, _ => Order.LetClicksThrough(its.Layer!.Windows[0], true));
        foreach (var tool in new[] { Tool.Pen, Tool.Highlighter, Tool.Box })
        {
            var times = new List<double>();
            On(whole, s =>
            {
                s.Use(tool);
                var window = its.Layer!.Windows[0];
                Order.LetClicksThrough(window, true);
                window.Begin(new Point(100, 100));
                for (var i = 1; i <= 120; i++)
                {
                    var began = Stopwatch.GetTimestamp();
                    window.Continue([new Point(100 + (i * 4), 100 + (i * 2))]);
                    Drawn();
                    times.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                }

                window.Finish(keep: false);
            });
            Console.WriteLine($"  a point with the {tool}, whole screen: {Spread(times)}");
        }

        var there = new List<double>();
        On(whole, s =>
        {
            s.Use(Tool.Pen);
            var window = its.Layer!.Windows[0];
            Order.LetClicksThrough(window, true);
            var ink = s.Options.Ink;
            window.Begin(new Point(200, 300));
            for (var i = 1; i <= 40; i++)
            {
                var began = Stopwatch.GetTimestamp();
                window.Continue([new Point(200 + (i * 8), 300)]);
                Drawn();
                var (x, y) = (real.Bounds.Left + (int)((200 + (i * 8)) * real.Scale) + 1, real.Bounds.Top + (int)(300 * real.Scale));
                while (Pixel(x, y) != (ink.R, ink.G, ink.B) && Stopwatch.GetElapsedTime(began).TotalMilliseconds < 100)
                {
                }

                there.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }

            window.Finish(keep: false);
        });
        Console.WriteLine($"  from a point until it is on the screen, whole screen: {Spread(there)}");
        whole.Stop();
    }

    private static T On1<T>(PresenterModule module, Func<T> what)
    {
        T value = default!;
        On(module, _ => value = what());
        return value;
    }

    private static bool IsOurs(IntPtr window)
    {
        _ = NativeMethods.GetWindowThreadProcessId(window, out var process);
        return process == (uint)Environment.ProcessId;
    }

    /// <summary>The kind of window. Never its title, which is somebody's own business.</summary>
    private static string About(IntPtr window) => window == IntPtr.Zero ? "none" : $"{DimSheet.About(window).Class}{(IsOurs(window) ? ", ours" : "")}";

    private static IntPtr WindowAt(int x, int y) => WindowFromPoint(((long)(uint)y << 32) | (uint)x);

    // ---- zoom ----

    private static void Zoom()
    {
        App();
        var screen = Small();
        var b = screen.Bounds;

        // Stripes ten pixels wide: at twice their size they are twenty.
        var stripes = new Canvas();
        for (var i = 0; i < b.Width / 20; i++)
        {
            var stripe = new System.Windows.Shapes.Rectangle { Fill = Brushes.Black, Width = 10 / screen.Scale, Height = b.Height / screen.Scale };
            Canvas.SetLeft(stripe, i * 20 / screen.Scale);
            stripes.Children.Add(stripe);
        }

        var under = Plain(b, Brushes.White, "harness: stripes", stripes);
        Order.Raise(under);
        Wait(200);
        var before = NativeMethods.GetForegroundWindow();
        See("ten pixels a stripe", Stripes(b) is 24 or 23, $"{Stripes(b)}");

        var (module, scenery) = Small(screen);
        On(module, s =>
        {
            s.ShowToolbar(false);
            s.ZoomTo(2);
        });
        Wait(450);
        var twice = Stripes(b);
        See("twice as wide when zoomed in", twice is >= 11 and <= 13, $"{twice}");
        See("and shows no more of ours than of the screen", scenery.View is not null);
        See("the keyboard stayed where it was", NativeMethods.GetForegroundWindow() == before);
        On(module, _ => scenery.View!.PointTo(b.Left, b.Top));
        Wait(80);
        var corner = Pixel(b.Left + 10, b.Top + 100);
        See("the pointer in the corner looks at the corner", corner.R < 60, $"{corner}");

        On(module, s =>
        {
            s.ZoomTo(1);
        });
        See("and back", Until(() => !module.Tools.State.Zoomed && !module.Tools.IsRunning) && Stripes(b) is 24 or 23, $"{Stripes(b)}");
        module.Stop();
        under.Close();

        // The whole screen, for a second: how evenly it moves.
        var real = Screens.Primary()!;
        var (whole, its) = Small(real);
        var began = Stopwatch.GetTimestamp();
        On(whole, s => s.ZoomTo(2));
        Console.WriteLine($"  from asking to the first picture: {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        Wait(230);
        var (gaps, work) = (new List<double>(), new List<double>());
        var cpu = Cpu();
        On(whole, stage =>
        {
            var last = Stopwatch.GetTimestamp();
            var until = Stopwatch.GetTimestamp();
            for (var i = 0; Stopwatch.GetElapsedTime(until).TotalMilliseconds < 700; i++)
            {
                var start = Stopwatch.GetTimestamp();
                its.View!.PointTo(real.Bounds.Left + 300 + (i * 5), real.Bounds.Top + 300 + (i * 2));
                work.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                _ = NativeMethods.DwmFlush();
                gaps.Add(Stopwatch.GetElapsedTime(last).TotalMilliseconds);
                last = Stopwatch.GetTimestamp();
            }
        });
        cpu = Cpu() - cpu;
        var still = Cpu();
        Thread.Sleep(500);
        still = Cpu() - still;
        whole.Stop();
        Console.WriteLine($"  zoomed in and the pointer still: {still:0} ms of processor in half a second");
        Console.WriteLine($"  one picture to the next, whole screen: {Spread(gaps)}");
        Console.WriteLine($"  our part of each: {Spread(work)}, {cpu:0} ms of processor in all");
        See("nothing covers the screen afterwards", !WindowsOf(Environment.ProcessId).Any(w => w.Bounds == real.Bounds));
    }

    /// <summary>How many stripes there are along the middle.</summary>
    private static int Stripes(ScreenRect b)
    {
        using var row = Picture.OfScreen(new ScreenRect(b.Left, b.Top + 150, b.Right, b.Top + 151))!;
        var (count, dark) = (0, false);
        for (var x = 0; x < b.Width; x++)
        {
            var now = (Marshal.ReadInt32(row.Bits, x * 4) & 255) < 128;
            if (now && !dark) count++;
            dark = now;
        }

        return count;
    }

    // ---- dimming ----

    private static void Dim()
    {
        App();
        var screen = Small(200, 160, 700, 360);
        var b = screen.Bounds;
        var one = Plain(new ScreenRect(b.Left, b.Top, b.Left + 300, b.Top + 300), Brushes.White, "harness: one");
        var two = Plain(new ScreenRect(b.Left + 200, b.Top + 60, b.Left + 640, b.Top + 340), Brushes.White, "harness: two");
        IntPtr Second() => new WindowInteropHelper(two).Handle;
        if (!Quietly()) return;

        var before = NativeMethods.GetForegroundWindow();
        if (!Front(two) || !Front(one))
        {
            See("Windows did not let the harness come to the front, so this was not tried", false);
            return;
        }

        var (module, _) = Small(screen);
        On(module, s =>
        {
            s.Dim(true);
        });
        Wait(250);
        var taskbar = FindWindow("Shell_TrayWnd", null);
        See("the window in use is as it was and the other is darker", Bright(b.Left + 50, b.Top + 50) && Half(b.Left + 500, b.Top + 200), $"{Pixel(b.Left + 50, b.Top + 50)} {Pixel(b.Left + 500, b.Top + 200)}");
        See("a click on what is dimmed lands on it", WindowAt(b.Left + 500, b.Top + 200) == Second());
        See("the taskbar is still on top", (NativeMethods.GetWindowLong(taskbar, NativeMethods.GwlExStyle) & NativeMethods.WsExTopmost) != 0);

        Front(two);
        See("another window comes to the front, and they change places", Until(() => Half(b.Left + 50, b.Top + 50) && Bright(b.Left + 250, b.Top + 200), 0.6));

        // Moved while it is dimmed: there is nothing that has to follow it.
        NativeMethods.SetWindowPos(Second(), IntPtr.Zero, b.Left + 230, b.Top + 20, 0, 0, NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        Wait(30);
        See("moved, it is bright where it went and dim where it was", Bright(b.Left + 640, b.Top + 40) && Half(b.Left + 215, b.Top + 250), $"{Pixel(b.Left + 640, b.Top + 40)} {Pixel(b.Left + 215, b.Top + 250)}");

        var ask = Plain(new ScreenRect(b.Left + 500, b.Top + 100, b.Left + 690, b.Top + 200), Brushes.White, "harness: a question");
        ask.Owner = two;
        Front(ask);
        Wait(250);
        See("a question and the window that asks it are both bright", Bright(b.Left + 520, b.Top + 120) && Bright(b.Left + 300, b.Top + 100) && Half(b.Left + 50, b.Top + 50));
        ask.Close();

        module.Stop();
        Wait(60);
        See("ended, and all is as bright as it was", Bright(b.Left + 50, b.Top + 50));
        NativeMethods.SetForegroundWindow(before);
        one.Close();
        two.Close();

        static bool Bright(int x, int y) => Pixel(x, y).R > 250;
        static bool Half(int x, int y) => Pixel(x, y).R is > 110 and < 145;
    }

    // ---- the keyboard ----

    private static void Focus()
    {
        App();
        var text = new TextBox { Text = "", Margin = new Thickness(8) };
        var secret = new PasswordBox { Margin = new Thickness(8) };
        var panel = new StackPanel();
        panel.Children.Add(text);
        panel.Children.Add(secret);
        var screen = Small();
        var b = screen.Bounds;
        var window = Plain(new ScreenRect(b.Left, b.Bottom + 10, b.Right, b.Bottom + 180), Brushes.White, "harness: boxes", panel);
        if (!Quietly()) return;

        var before = NativeMethods.GetForegroundWindow();
        var front = Front(window);
        text.Focus();
        Wait(50);
        if (!front)
        {
            See("Windows did not give the harness the keyboard, so this was not tried", false);
            return;
        }

        // Ours has to answer while it is asked, so somebody else asks.
        bool Safe()
        {
            var asked = Task.Run(PasswordCheck.Ask);
            Until(() => asked.IsCompleted);
            return asked.Result;
        }

        See("a text box is safe", Safe());
        secret.Focus();
        Wait(50);
        See("a password box is not", !Safe());

        const int child = 0x50000000, password = 0x20;
        var old = NativeMethods.CreateWindow(0, "EDIT", "", child | password, 10, 80, 200, 24, new WindowInteropHelper(window).Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        SetFocus(old);
        Wait(30);
        See("nor is one of the old kind", !Safe());
        _ = NativeMethods.SetWindowLong(old, NativeMethods.GwlStyle, child);
        _ = SendMessage(old, 0x00CC, '*', IntPtr.Zero);
        See("nor one that only hides what is typed", !Safe());
        NativeMethods.DestroyWindow(old);
        text.Focus();
        Wait(30);

        // The whole way: Windows' own keys, F24, which does nothing anywhere.
        KeyWatch? keys = null;
        keys = new KeyWatch(Screens.FromCursor);
        // From another thread, as real keys come: this one is the one that listens.
        Task.Run(() => Press(0x87));
        Wait(120);
        See("a key by itself is not shown", keys.Label.Shown is null);
        Task.Run(() => Press(0x11, 0x87));
        See("Ctrl and F24 is", Until(() => keys.Label.Shown == "Ctrl + F24", 0.6), keys.Label.Shown ?? "nothing");
        Wait(50);
        keys.Veil(true);
        secret.Focus();
        Wait(40);
        Task.Run(() => Press(0x11, 0x87));
        Wait(450);
        See("but not in a password box", keys.Label.Shown is null, keys.Label.Shown ?? "nothing");
        keys.Dispose();
        text.Focus();

        // Escape, with a busy app: this thread sleeps while it is pressed.
        var (module, _) = Small(screen);
        On(module, s =>
        {
            s.Use(Tool.Pen);
            s.ZoomTo(2);
            s.Dim(true);
            s.ShowRings(true);
        });
        Wait(100);
        var got = 0;
        window.PreviewKeyDown += (_, e) => got += e.Key == System.Windows.Input.Key.Escape ? 1 : 0;
        var began = Stopwatch.GetTimestamp();
        Press(0x1B);
        while (module.Tools.IsRunning && Stopwatch.GetElapsedTime(began).TotalSeconds < 2) Thread.Sleep(1);
        var took = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        See("Escape ends everything while the app itself is busy", !module.Tools.IsRunning, $"{took:0} ms");
        Wait(50);
        See("and the program underneath did not get it", got == 0);
        Press(0x1B);
        Wait(50);
        See("the next one it does", got == 1, $"{got}");

        // Writing takes the keyboard and gives it back.
        var (writing, scenery) = Small(screen);
        On(writing, s => s.Use(Tool.Text));
        Wait(100);
        On(writing, _ => scenery.Layer!.Windows[0].Begin(new Point(20, 20)));
        Wait(80);
        var entry = On1(writing, () => scenery.Layer!.Windows[0].IsWriting && scenery.Layer.Windows[0].IsActive);
        See("a click with the text tool has the keyboard", entry);
        On(writing, s => s.Use(Tool.Mouse));
        Wait(80);
        See("and afterwards it is back", NativeMethods.GetForegroundWindow() == new WindowInteropHelper(window).Handle);

        // The toolbar by its shortcut's three presses.
        On(writing, s => s.ShowToolbar(true));
        On(writing, s => s.Summon());
        Wait(60);
        See("the toolbar takes the keyboard when asked", NativeMethods.GetForegroundWindow() != new WindowInteropHelper(window).Handle);
        On(writing, s => s.Summon());
        Wait(60);
        See("and gives it back", NativeMethods.GetForegroundWindow() == new WindowInteropHelper(window).Handle);
        writing.Stop();

        window.Close();
        NativeMethods.SetForegroundWindow(before);
    }

    /// <summary>
    /// Windows gives the front only to a program somebody has just used. Pressing a shortcut of
    /// its own counts, and nobody has a key F24.
    /// </summary>
    private static bool Front(Window window)
    {
        var pressed = false;
        const string id = "harness.front";
        HotKeys.Shared.Register(id, new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Shift, 0x87), () => pressed = true);
        Press(0x11, 0x10, 0x87);
        Until(() => pressed, 0.5);
        HotKeys.Shared.Unregister(id);
        window.Activate();
        return Until(() => NativeMethods.GetForegroundWindow() == new WindowInteropHelper(window).Handle, 0.4);
    }

    private static void Press(params int[] keys)
    {
        var input = new List<Input>();
        foreach (var key in keys) input.Add(new Input { Type = 1, Key = (ushort)key });
        foreach (var key in keys.Reverse()) input.Add(new Input { Type = 1, Key = (ushort)key, Flags = 2 });
        foreach (var one in input)
        {
            SendInput(1, [one], Marshal.SizeOf<Input>());
            Thread.Sleep(8);
        }
    }

    // ---- a finger, and the mouse ----

    private static void Touch()
    {
        App();
        var screen = Small();
        var b = screen.Bounds;
        var under = Plain(b, Brushes.White, "harness: paper");
        Order.Raise(under);
        if (!Quietly()) return;
        var before = NativeMethods.GetForegroundWindow();
        NativeMethods.GetCursorPos(out var mouse);
        var (module, scenery) = Small(screen);
        On(module, s => s.Use(Tool.Pen));
        Wait(300);

        if (InitializeTouchInjection(1, 3))
        {
            const uint down = 0x00010006, move = 0x00020006, up = 0x00040000;
            var ok = Finger(b.Left + 60, b.Top + 80, down);
            for (var i = 1; i <= 25; i++)
            {
                Wait(8);
                ok &= Finger(b.Left + 60 + (i * 10), b.Top + 80 + (i * 4), move);
            }

            ok &= Finger(b.Left + 310, b.Top + 180, up);
            Wait(200);
            var marks = On1(module, () => scenery.Layer!.Windows[0].Drawn);
            See("a finger draws one line, and not a second one as a mouse", ok && marks == 1, $"{marks} lines, error {Marshal.GetLastPInvokeError()}");
            On(module, s =>
            {
                if (s.Sketch.Marks.Count == 0) return;
                var line = s.Sketch.Marks[0].Points;
                See("where the finger went", (line[0] - new Point(b.Left + 60, b.Top + 80)).Length < 4 && (line[^1] - new Point(b.Left + 310, b.Top + 180)).Length < 8, $"{line.Count} points, {line[0]} to {line[^1]}");
                s.Clear();
            });
        }
        else
        {
            See("this Windows lets no program pretend a finger", false);
        }

        // The mouse is moved for a third of a second and put back.
        SetCursorPos(b.Left + 60, b.Top + 200);
        Wait(30);
        Mouse(0x0002);
        for (var i = 1; i <= 20; i++)
        {
            SetCursorPos(b.Left + 60 + (i * 12), b.Top + 200 + (i * 3));
            Wait(8);
        }

        Mouse(0x0004);
        Wait(80);
        On(module, s =>
        {
            var marks = s.Sketch.Marks;
            See("the mouse draws one line", marks.Count == 1 && marks[0].Points.Count > 10, $"{marks.Count} lines, {(marks.Count > 0 ? marks[0].Points.Count : 0)} points");
            s.Use(Tool.Mouse);
            s.ShowRings(true);
        });

        // The ring: how long after the mouse it is there.

        // More than once: Windows brings the pointer back a moment after the first, having hidden
        // it for the finger.
        for (var i = 0; i < 4; i++)
        {
            Move(b.Left + 70 + i, b.Top + 50);
            Wait(40);
        }

        var ring = WindowsOf(Environment.ProcessId).FirstOrDefault(w => w.Title.Contains("ring round", StringComparison.Ordinal)).Handle;
        var cursor = new NativeMethods.CursorInfo { Size = Marshal.SizeOf<NativeMethods.CursorInfo>() };
        NativeMethods.GetCursorInfo(ref cursor);
        NativeMethods.GetCursorPos(out var isAt);
        See("there is a ring", ring != IntPtr.Zero, $"pointer {cursor.Flags}, rings {module.Tools.State.Rings}");
        var late = new List<double>();
        for (var i = 0; i < 40; i++)
        {
            var (x, y) = (b.Left + 80 + (i * 6), b.Top + 60 + (i * 2));
            var began = Stopwatch.GetTimestamp();
            Move(x, y);
            while (Stopwatch.GetElapsedTime(began).TotalMilliseconds < 60)
            {
                if (NativeMethods.GetWindowRect(ring, out var r) && Math.Abs(((r.Left + r.Right) / 2) - x) <= 1 && Math.Abs(((r.Top + r.Bottom) / 2) - y) <= 1) break;
                Thread.SpinWait(200);
            }

            late.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            Thread.Sleep(3);
        }

        See("the ring goes with the pointer", late.Max() < 50, Spread(late));
        SetCursorPos(mouse.X, mouse.Y);
        See("none of it took the keyboard", !IsOurs(NativeMethods.GetForegroundWindow()), $"{About(before)} before, {About(NativeMethods.GetForegroundWindow())} now");
        module.Stop();
        under.Close();
    }

    private static bool Finger(int x, int y, uint flags)
    {
        var touch = new Touched
        {
            Kind = 2, Id = 0, Flags = flags, X = x, Y = y, Mask = 0, Left = x - 2, Top = y - 2, Right = x + 2, Bottom = y + 2,
        };
        return InjectTouchInput(1, in touch);
    }

    /// <summary>As a real one moves, which a program that watches the mouse is told of.</summary>
    private static void Move(int x, int y)
    {
        var (width, height) = (NativeMethods.GetSystemMetrics(0), NativeMethods.GetSystemMetrics(1));
        SendInput(1, [new Input { Type = 0, X = (int)Math.Ceiling(x * 65536.0 / width), Y = (int)Math.Ceiling(y * 65536.0 / height), MouseFlags = 0x8001 }], Marshal.SizeOf<Input>());
    }

    private static void Mouse(uint flags) => SendInput(1, [new Input { Type = 0, MouseFlags = flags }], Marshal.SizeOf<Input>());

    // ---- killed ----

    /// <summary>Everything on, over the whole screen, until it is killed. By itself after four seconds.</summary>
    private static void Cover()
    {
        using var end = new Timer(_ => Environment.Exit(9), null, 4000, Timeout.Infinite);
        App();
        using var module = new PresenterModule();
        module.Start();
        module.Tools.Do(s =>
        {
            s.ShowToolbar(true);
            s.Dim(true);
            s.ShowRings(true);
            s.ShowKeys(true);
            s.Use(Tool.Pen);
            s.ZoomTo(2);
        });
        Until(() => module.Tools.State is { Zoomed: true, Tool: Tool.Pen });
        Wait(250);
        Console.WriteLine($"covered {module.Tools.State}");
        Console.Out.Flush();
        Thread.Sleep(5000);
    }

    private static void Kill()
    {
        var real = Screens.Primary()!;
        if (!Quietly()) return;
        var before = NativeMethods.GetForegroundWindow();
        See("Escape is free before", EscapeIsFree());
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "cover") { RedirectStandardOutput = true, UseShellExecute = false })!;
        var line = child.StandardOutput.ReadLine();
        See("a program of our own covers the screen", line?.StartsWith("covered", StringComparison.Ordinal) == true, line ?? "it said nothing");
        var windows = WindowsOf(child.Id);
        See("with a zoom, a drawing layer, a sheet, a ring and a toolbar",
            windows.Count(w => w.Bounds == real.Bounds) >= 4, string.Join("; ", windows.Select(w => $"{w.Title} {w.Bounds.Width}×{w.Bounds.Height}")));
        See("and it has Escape", !EscapeIsFree());

        // Not asked to leave: ended, as Task Manager does it, or a crash.
        var began = Stopwatch.GetTimestamp();
        child.Kill();
        while (WindowsOf(child.Id).Count > 0 && Stopwatch.GetElapsedTime(began).TotalSeconds < 5) Thread.Sleep(1);
        var gone = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        child.WaitForExit(2000);
        See("killed, and every window of it is gone", WindowsOf(child.Id).Count == 0, $"{gone:0} ms");
        See("Escape is everybody's again", EscapeIsFree());
        See("Windows is not magnifying", !MagGetIt(out var level) || level == 1);
        Thread.Sleep(50);
        See("the keyboard is where it was", NativeMethods.GetForegroundWindow() == before);
    }

    private static bool EscapeIsFree()
    {
        if (!RegisterHotKey(IntPtr.Zero, 77, 0x4000, 0x1B)) return false;
        UnregisterHotKey(IntPtr.Zero, 77);
        return true;
    }

    private static bool MagGetIt(out float level)
    {
        level = 1;
        return MagInitialize() && MagGetFullscreenTransform(out level, out _, out _);
    }

    // ---- what it costs ----

    private static void Idle()
    {
        App();
        using var module = new PresenterModule();
        Measure("without it", 3);
        module.Start();
        Measure("switched on, nothing used", 4);
        module.Tools.Do(s => s.Dim(true));
        Wait(300);
        module.Tools.Do(s => s.Dim(false));
        Wait(300);
        module.Tools.Do(s => s.ShowKeys(true));
        Wait(300);
        Measure("keys on, nobody typing", 4);
        module.Tools.Do(s =>
        {
            s.ShowKeys(false);
            s.ShowRings(true);
        });
        Wait(300);
        Measure("rings on, as the mouse moves or not", 4);
        module.Tools.Do(s =>
        {
            s.ShowRings(false);
            s.ShowToolbar(true);
        });
        Wait(300);
        Measure("the toolbar on the screen", 4);
        module.Tools.Do(s => s.End());
        Wait(500);
        Measure("ended again", 4);
        See("no window and no thread is left", !module.Tools.IsRunning && WindowsOf(Environment.ProcessId).Count == 0);
    }

    private static void Measure(string what, int seconds)
    {
        // Being opened is not being idle.
        Thread.Sleep(2500);
        var before = Cpu();
        Thread.Sleep(seconds * 1000);
        var used = Cpu() - before;
        using var me = Process.GetCurrentProcess();
        Console.WriteLine($"  {what}: {used / (seconds * 10):0.00} % of one processor, {me.Threads.Count} threads, {me.PrivateMemorySize64 / 1048576.0:0.0} MB");
    }

    /// <summary>Opened and closed again and again: all of it, or one part, to see which keeps something.</summary>
    private static void Memory(string part)
    {
        App();
        var module = new PresenterModule();
        module.Start();
        Report("before");
        for (var i = 1; i <= 40; i++)
        {
            module.Tools.Do(s =>
            {
                if (part is "all" or "dim") s.Dim(true);
                if (part is "all" or "rings") s.ShowRings(true);
                if (part is "all" or "keys") s.ShowKeys(true);
                if (part is "all" or "toolbar") s.ShowToolbar(true);
                if (part is not ("all" or "marks")) return;
                s.ShowToolbar(part == "all");
                s.Add(new Mark(Tool.Pen, [new Point(100, 100), new Point(300, 200)], Colors.Red, 6));
            });
            Wait(120);
            module.Tools.End(TimeSpan.FromSeconds(3));
            if (i is 1 or 10 or 20 or 30 or 40)
            {
                Wait(300);
                Report($"{part}, after {i}");
            }
        }

        See("no thread is left", !module.Tools.IsRunning);
    }

    private static void Report(string when)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var me = Process.GetCurrentProcess();
        Console.WriteLine($"  {when}: {me.PrivateMemorySize64 / 1048576.0:0.0} MB private, {GC.GetTotalMemory(false) / 1048576.0:0.00} MB of it objects, {me.HandleCount} handles, {GetGuiResources(me.Handle, 0)} GDI, {GetGuiResources(me.Handle, 1)} windows and the like, {me.Threads.Count} threads");
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public int X;
        [FieldOffset(12)] public int Y;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(20)] public uint MouseFlags;
    }

    /// <summary>POINTER_TOUCH_INFO, as far as it is used.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct Touched
    {
        [FieldOffset(0)] public int Kind;
        [FieldOffset(4)] public uint Id;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(32)] public int X;
        [FieldOffset(36)] public int Y;
        [FieldOffset(100)] public uint Mask;
        [FieldOffset(104)] public int Left;
        [FieldOffset(108)] public int Top;
        [FieldOffset(112)] public int Right;
        [FieldOffset(116)] public int Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(long point);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindow(string name, string? title);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetFocus(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] Input[] input, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeTouchInjection(uint count, uint mode);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InjectTouchInput(uint count, in Touched contact);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr window, int id);

    [LibraryImport("user32.dll")]
    private static partial uint GetGuiResources(IntPtr process, uint kind);

    [LibraryImport("Magnification.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MagInitialize();

    [LibraryImport("Magnification.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MagGetFullscreenTransform(out float level, out int x, out int y);
}
