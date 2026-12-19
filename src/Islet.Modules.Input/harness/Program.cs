// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Islet.Modules.Input.Harness;

/// <summary>
/// Drives the module against the real desktop.
///
/// Three things here cannot be checked headlessly and are the whole reason it
/// exists: that a swallowed wheel event really is replaced by its opposite in a
/// real window, that our own injected replacement does not come back round for
/// ever, and that a locked keyboard really does unlock again.
///
/// <para><b>It injects input, so read DESKTOP-SAFETY-WARNING.md first.</b> A test
/// harness in this repository once deleted twenty-three items out of the user's
/// profile folder because it checked the foreground window at startup and never
/// again. Every injection below re-checks, immediately before it happens, that the
/// window it is about to reach is this harness's own — and aborts the entire run
/// the first time it is not, rather than carrying on and hoping. See
/// <see cref="TargetUnderCursor"/> and <see cref="TargetIsForeground"/>.</para>
///
/// <para>The wheel tests never move the mouse pointer. The window is placed where
/// the pointer already is, which is both safer and less rude than moving somebody
/// else's cursor.</para>
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static bool _aborted;
    private static volatile string _stage = "starting";

    /// <summary>
    /// Says where the run is, for the watchdog.
    ///
    /// This is not belt and braces, it is a lesson: a harness that drives input
    /// hooks can wedge in a way that leaves no output at all, because a hook
    /// callback and the thread waiting on it are the same thread. Without a
    /// watchdog the only symptom is a process that never exits, which says
    /// nothing about where it stopped.
    /// </summary>
    private static void Stage(string what) => _stage = what;

    private static void StartWatchdog(int seconds)
    {
        var thread = new Thread(() =>
        {
            Thread.Sleep(seconds * 1000);
            Console.WriteLine();
            Console.WriteLine($"  WEDGED  no progress for {seconds} s; last stage was: {_stage}");
            Console.Out.Flush();
            Environment.Exit(4);
        })
        {
            IsBackground = true,
            Name = "Islet harness watchdog",
        };

        thread.Start();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "wheel";
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Merge(app);
        StartWatchdog(45);

        try
        {
            switch (mode)
            {
                case "wheel":
                    WheelRun();
                    break;

                case "lock":
                    LockRun(3000);
                    break;

                case "shots":
                    Shots();
                    break;

                case "all":
                    WheelRun();
                    if (!_aborted) Shots();
                    break;

                default:
                    Console.WriteLine("usage: Islet.Modules.Input.Harness [wheel|lock|shots|all]");
                    Console.WriteLine();
                    Console.WriteLine("  wheel  invert a real wheel event in a real window (no cursor movement)");
                    Console.WriteLine("  lock   lock the real keyboard for three seconds, then prove it came back");
                    Console.WriteLine("  shots  render the settings page and the cleaning panel to PNG");
                    Console.WriteLine("  all    wheel, then shots");
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  ABORT  {ex.GetType().Name}: {ex.Message}");
            _failed++;
        }

        Console.WriteLine();
        var code = 1;

        if (_aborted)
        {
            Console.WriteLine("Run ABORTED: the target window was not where it had to be.");
            code = 3;
        }
        else if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} live checks passed.");
            code = 0;
        }
        else
        {
            Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        }

        Console.Out.Flush();

        // Explicit. This process has WPF windows and a raw-input pump in it, and a
        // harness that will not exit is a harness nobody runs twice.
        Environment.Exit(code);
        return code;
    }

    // =====================================================================
    //  Scroll inversion
    // =====================================================================

    /// <summary>
    /// Proves the swallow-and-replace path end to end, by watching a real
    /// ScrollViewer move the wrong way on purpose.
    ///
    /// Injected input is how this is driven, and injected input is exactly what
    /// the module refuses to touch by default — there is no way to synthesise
    /// something that looks physical, so the alternative was not testing the path
    /// at all. <c>ProcessInjected</c> lifts the refusal for this run only; the
    /// signature guard, which is the one that stops a runaway loop, is left
    /// exactly as it ships and is what the third case measures.
    /// </summary>
    private static void WheelRun()
    {
        Section("Inverting a real wheel event in a real window");

        var target = TargetWindow.AtCursor();
        try
        {
            if (!target.CoversCursor())
            {
                Abort("the harness window is not the one under the pointer");
                return;
            }

            Note($"target window at {target.Bounds}, pointer inside it, nothing was moved");

            var classifier = new WheelClassifier();
            using var watcher = new RawInputWatcher(classifier);
            watcher.Start();

            Note(watcher.IsRunning
                ? $"raw input running, {watcher.Devices.Count} pointing device(s)"
                : $"raw input NOT running: {watcher.Failure}");

            using var inverter = new ScrollInverter(classifier, watcher);
            inverter.Start();

            // --- 1. Injected input is left alone, which is the shipped default.
            inverter.ProcessInjected = false;
            inverter.InvertWheel = true;
            inverter.InvertTouchpad = true;
            inverter.InvertUnknown = true;

            Stage("case 1: reading offset");
            var before = target.Offset;
            if (!InjectWheel(target, -120)) return;
            Pump(300);
            var after = target.Offset;

            Check($"the window received the wheel event at all ({target.WheelsReceived})",
                target.WheelsReceived != 0);
            Check($"an injected scroll is passed straight through ({before} to {after})",
                after > before);
            Eq("and nothing was inverted", 0L, inverter.InvertedCount);
            Check("but it was seen and counted as passed", inverter.PassedCount > 0);

            // --- 2. With the refusal lifted, the same event goes the other way.
            inverter.ProcessInjected = true;
            var invertedBefore = inverter.InvertedCount;
            var ownBefore = inverter.OwnInjectionCount;

            target.ScrollTo(600);
            Pump(120);
            before = target.Offset;

            if (!InjectWheel(target, -120)) return;
            Pump(300);
            after = target.Offset;

            Check($"the same scroll now goes the other way ({before} to {after})", after < before);
            Check("and the module says it inverted it", inverter.InvertedCount > invertedBefore);
            Note($"classified as {inverter.LastKind} ({inverter.LastReason})");

            // --- 3. The loop guard. Exactly one re-entry per inversion, no more:
            //        our replacement comes back through our own hook and is
            //        recognised by its signature rather than by its injected flag.
            var inverted = inverter.InvertedCount - invertedBefore;
            var own = inverter.OwnInjectionCount - ownBefore;

            Eq($"one of our own events came back per inversion ({own} for {inverted})", inverted, own);
            Check("so nothing ran away", own < 5);
            Eq("and SendInput never failed", 0L, inverter.InjectFailureCount);

            // --- 4. Several in a row, to be sure a stream does not compound.
            target.ScrollTo(600);
            Pump(120);
            before = target.Offset;

            var invertedAt = inverter.InvertedCount;
            var ownAt = inverter.OwnInjectionCount;

            for (var i = 0; i < 5; i++)
            {
                if (!InjectWheel(target, -120)) return;
                Pump(60);
            }

            Pump(300);
            after = target.Offset;

            Check($"five scrolls all went the other way ({before} to {after})", after < before);
            Eq("five inversions", 5L, inverter.InvertedCount - invertedAt);
            Eq("five re-entries, not twenty-five", 5L, inverter.OwnInjectionCount - ownAt);

            // --- 5. Sideways scrolling is left alone unless it is asked for.
            inverter.InvertHorizontal = false;
            var passedAt = inverter.PassedCount;
            if (!InjectWheel(target, -120, horizontal: true)) return;
            Pump(200);

            Check("a sideways scroll is passed through when it is not asked for",
                inverter.PassedCount > passedAt);

            Note(inverter.Summary());

            inverter.Stop();
            Check("the hook comes out again", !inverter.IsRunning);
        }
        finally
        {
            target.Dispose();
        }
    }

    // =====================================================================
    //  Cleaning mode
    // =====================================================================

    /// <summary>
    /// Locks the real keyboard, types into a real text box while it is locked,
    /// and proves that nothing arrived — then proves that it does arrive once the
    /// lock is over, which is the half of the claim that actually matters.
    /// </summary>
    private static void LockRun(int milliseconds)
    {
        Section($"Locking the real keyboard for {milliseconds} ms");
        Console.WriteLine("  The keyboard and mouse really will stop for a moment. That is the test.");
        Console.WriteLine();

        var target = TargetWindow.WithTextBox();
        try
        {
            target.Activate();
            Pump(400);

            if (!TargetIsForeground(target))
            {
                Abort("the harness window did not take the foreground");
                return;
            }

            using var input = new InputLock();
            using var overlay = new CleaningOverlay();
            overlay.Show(milliseconds / 1000);

            var rendered = false;
            var progress = 0;
            input.EscapeProgress += (_, value) => progress = value;
            input.Tick += (_, countdown) =>
            {
                overlay.Update(countdown, Environment.TickCount64, progress);

                // Captured mid-lock, from the real panel the real code put on the
                // real screen, rather than a rebuilt copy of it.
                if (rendered) return;
                rendered = true;
                Shot.SaveOverlay(overlay, Note);
            };

            // Types while the UI thread is inside the lock's nested frame. Every
            // keystroke re-checks the foreground window first and gives up rather
            // than letting anything land anywhere else.
            var typed = 0;
            var aborted = false;
            var typist = new Thread(() =>
            {
                Thread.Sleep(600);
                for (var i = 0; i < 3; i++)
                {
                    if (!TargetIsForeground(target)) { aborted = true; return; }
                    SendKey(0x41 + i);   // A, B, C
                    typed++;
                    Thread.Sleep(80);
                }
            })
            {
                IsBackground = true,
                Name = "Islet harness typist",
            };

            typist.Start();

            var outcome = input.RunMilliseconds(milliseconds);
            Pump(300);

            if (aborted)
            {
                Abort("the foreground moved away while the lock was held");
                return;
            }

            Eq("the lock expired on its own", LockOutcome.Expired, outcome);
            Check("input is unlocked again", !input.IsLocked);
            Eq($"nothing reached the text box while it was locked (typed {typed})",
                string.Empty, target.Text);
            Check($"and the lock swallowed events ({input.SwallowedCount})", input.SwallowedCount >= typed);

            overlay.Dispose();
            Pump(200);

            // The half that matters: input really did come back.
            target.Activate();
            Pump(300);

            if (!TargetIsForeground(target))
            {
                Abort("the harness window lost the foreground before the unlock check");
                return;
            }

            SendKey(0x5A);   // Z
            Pump(400);

            Eq("typing works again afterwards", "Z", target.Text);
        }
        finally
        {
            target.Dispose();
        }
    }

    // =====================================================================
    //  Pictures
    // =====================================================================

    private static void Shots()
    {
        Section("Rendering the pages");

        var module = new InputModule();
        try
        {
            Shot.SaveSettings(module, Note, Fail);

            using var overlay = new CleaningOverlay();
            overlay.Show(30);
            overlay.Update(Countdown.FromSeconds(Environment.TickCount64 - 7000, 30),
                Environment.TickCount64, 1);

            Pump(300);
            Shot.SaveOverlay(overlay, Note);
        }
        finally
        {
            module.Dispose();
        }
    }

    // =====================================================================
    //  Injection, each call guarded
    // =====================================================================

    /// <summary>
    /// Sends one wheel event — <b>from another thread, and that is not optional.</b>
    ///
    /// Calling SendInput from the thread that owns the WH_MOUSE_LL hook, while
    /// that thread is not pumping, deadlocks: Windows asks the hooking thread to
    /// run the callback and the hooking thread is inside SendInput waiting for
    /// Windows. Doing it that way wedged this harness so thoroughly that the
    /// process survived TerminateProcess as a husk and went on holding its own
    /// DLLs open. Measured, twice, on this machine.
    ///
    /// Injecting from a worker while the UI thread pumps is both the fix and the
    /// honest arrangement: real input comes from outside the hooking thread too.
    /// </summary>
    private static bool InjectWheel(TargetWindow target, int delta, bool horizontal = false)
    {
        Stage($"injecting wheel delta {delta} (horizontal {horizontal})");

        // The guard, immediately before the event and not a moment earlier. A
        // wheel event can be routed either by the pointer or by focus depending on
        // a Windows setting, so BOTH have to be ours before anything is sent.
        if (!target.CoversCursor())
        {
            Abort("something else is under the pointer");
            return false;
        }

        if (TargetWindow.ForegroundWindow() != target.Handle)
        {
            Abort("something else took the foreground");
            return false;
        }

        uint sent = 0;
        var done = new ManualResetEventSlim();

        var sender = new Thread(() =>
        {
            var inputs = new NativeMethods.Input[1];
            inputs[0].type = NativeMethods.InputMouse;
            inputs[0].u.mi = new NativeMethods.MouseInput
            {
                mouseData = unchecked((uint)delta),
                dwFlags = horizontal ? NativeMethods.MouseeventfHwheel : NativeMethods.MouseeventfWheel,
            };

            sent = NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.Input>());
            done.Set();
        })
        {
            IsBackground = true,
            Name = "Islet harness injector",
        };

        sender.Start();

        // Pump while it goes out: the hook callback lands on this thread, and a
        // thread that stops pumping is a thread Windows takes the hook away from.
        var waited = 0;
        while (!done.IsSet && waited < 2000)
        {
            PumpCore(20);
            waited += 20;
        }

        if (sent == 1) return true;

        Fail("injection", $"SendInput sent {sent} of 1 (Win32 error {Marshal.GetLastWin32Error()})");
        return false;
    }

    private static void SendKey(int virtualKey)
    {
        var inputs = new NativeMethods.Input[2];

        inputs[0].type = NativeMethods.InputKeyboard;
        inputs[0].u.ki = new NativeMethods.KeybdInput { wVk = (ushort)virtualKey };

        inputs[1].type = NativeMethods.InputKeyboard;
        inputs[1].u.ki = new NativeMethods.KeybdInput
        {
            wVk = (ushort)virtualKey,
            dwFlags = 0x0002,   // KEYEVENTF_KEYUP
        };

        NativeMethods.SendInput(2, inputs, Marshal.SizeOf<NativeMethods.Input>());
    }

    private static bool TargetIsForeground(TargetWindow target) =>
        TargetWindow.ForegroundWindow() == target.Handle;

    // =====================================================================
    //  Helpers
    // =====================================================================

    /// <summary>
    /// Pumps the dispatcher for a while. The hook is installed on this thread, and
    /// Windows takes a low-level hook away from a thread that stops pumping — so
    /// sleeping here would not merely be slow, it would uninstall the thing under
    /// test.
    /// </summary>
    private static void Pump(int milliseconds)
    {
        Stage($"pumping {milliseconds} ms");
        PumpCore(milliseconds);
    }

    private static void PumpCore(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(milliseconds),
        };

        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Note(string what) => Console.WriteLine($"  --    {what}");

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }

    private static void Fail(string what, string why)
    {
        _failed++;
        Console.WriteLine($"  FAIL  {what}: {why}");
    }

    /// <summary>
    /// Stops the whole run rather than the current case. The lesson from
    /// DESKTOP-SAFETY-WARNING.md is that a harness which carries on after losing
    /// its target starts acting on somebody else's window.
    /// </summary>
    private static void Abort(string why)
    {
        _aborted = true;
        Console.WriteLine($"  ABORT  {why}");
    }
}

/// <summary>
/// The window this harness injects into: borderless, topmost, and placed where the
/// pointer already is so that nothing has to be moved.
/// </summary>
internal sealed partial class TargetWindow : IDisposable
{
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out CursorPoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(CursorPoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static partial IntPtr GetForegroundWindowCore();

    /// <summary>
    /// Declared here rather than borrowed from the module: the harness is the only
    /// thing that needs it, and the module's Win32 surface is kept to what the
    /// module itself uses.
    /// </summary>
    internal static IntPtr ForegroundWindow() => GetForegroundWindowCore();

    /// <summary>
    /// A POINT of this assembly's own. The source generator will not marshal a
    /// struct from another assembly without runtime marshalling being switched off
    /// for the whole project, which is a large change to make for two fields.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const uint GaRoot = 2;

    private readonly Window _window;
    private readonly ScrollViewer? _scroller;
    private readonly TextBox? _box;

    internal IntPtr Handle { get; private set; }

    internal string Bounds { get; private set; } = "";

    /// <summary>Net wheel events the window itself saw: +1 up, -1 down.</summary>
    internal int WheelsReceived { get; private set; }

    private TargetWindow(Window window, ScrollViewer? scroller, TextBox? box)
    {
        _window = window;
        _scroller = scroller;
        _box = box;
    }

    /// <summary>A scrollable window, placed under the pointer without moving it.</summary>
    internal static TargetWindow AtCursor()
    {
        var content = new StackPanel();
        for (var i = 0; i < 120; i++)
        {
            content.Children.Add(new TextBlock
            {
                Text = $"line {i.ToString(CultureInfo.InvariantCulture)}",
                Foreground = Brushes.Gainsboro,
                FontSize = 16,
                Margin = new Thickness(12, 2, 0, 2),
            });
        }

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            Content = content,
        };

        var window = Shell("Islet input harness — scroll target", scroller);
        var target = new TargetWindow(window, scroller, null);
        target.Place();

        // Counts what the window actually receives, so a run that proves nothing
        // says so instead of looking like a failed inversion.
        scroller.PreviewMouseWheel += (_, e) => target.WheelsReceived += Math.Sign(e.Delta);

        // Activated on purpose. Windows routes WM_MOUSEWHEEL to the focused
        // window unless "scroll inactive windows on hover" is on, and whether it
        // is, is a setting belonging to whoever owns the machine — not something a
        // test should depend on. Taking the foreground makes the delivery certain,
        // and every injection re-checks that this window still has it.
        window.Activate();
        scroller.Focus();

        scroller.ScrollToVerticalOffset(600);
        window.UpdateLayout();
        return target;
    }

    /// <summary>A window with a focused text box, for the lock run.</summary>
    internal static TargetWindow WithTextBox()
    {
        var box = new TextBox
        {
            FontSize = 22,
            Margin = new Thickness(20),
            MinHeight = 60,
        };

        var window = Shell("Islet input harness — lock target", box);
        var target = new TargetWindow(window, null, box);
        target.Place();

        box.Focus();
        return target;
    }

    private static Window Shell(string title, UIElement content) => new()
    {
        Title = title,
        WindowStyle = WindowStyle.None,
        ResizeMode = ResizeMode.NoResize,
        ShowInTaskbar = false,
        Topmost = true,

        // Activated, unlike the module's own panels: Windows routes a wheel event
        // to the focused window unless the machine's owner has switched on
        // hover-scrolling, and a harness must not depend on their settings.
        ShowActivated = true,
        Background = new SolidColorBrush(Color.FromRgb(0x1D, 0x1C, 0x24)),
        Width = 520,
        Height = 380,
        Content = content,
    };

    /// <summary>
    /// Puts the window around the pointer, in physical pixels, without moving the
    /// pointer. The process is per-monitor v2 aware, so these are the same
    /// coordinates <c>GetCursorPos</c> reported.
    /// </summary>
    private void Place()
    {
        _window.Show();
        Handle = new WindowInteropHelper(_window).Handle;

        if (!GetCursorPos(out var cursor)) return;

        const uint SwpShowwindow = 0x0040;
        const int Width = 520;
        const int Height = 380;

        // Kept on the screen the pointer is on. A window hanging off the top of
        // the desktop still receives input, but a screenshot of it is useless and
        // a half-visible test target invites the wrong diagnosis.
        var screen = Islet.Core.Screens.All().FirstOrDefault(s => s.Bounds.Contains(cursor.X, cursor.Y))
                     ?? Islet.Core.Screens.Primary();

        var left = cursor.X - (Width / 2);
        var top = cursor.Y - (Height / 2);

        if (screen is not null)
        {
            left = Math.Clamp(left, screen.Bounds.Left, Math.Max(screen.Bounds.Left, screen.Bounds.Right - Width));
            top = Math.Clamp(top, screen.Bounds.Top, Math.Max(screen.Bounds.Top, screen.Bounds.Bottom - Height));

            // Clamping may have moved the window off the pointer. Nothing is
            // injected unless CoversCursor agrees, so this merely improves the
            // odds; it never lets an injection through on its own.
        }

        SetWindowPos(Handle, new IntPtr(-1), left, top, Width, Height, SwpShowwindow);

        Bounds = $"{left},{top} {Width}x{Height}";
        _window.UpdateLayout();
    }

    /// <summary>
    /// True when this window really is the one the pointer is over. Asked again
    /// before every single injection, never once at startup.
    /// </summary>
    internal bool CoversCursor()
    {
        if (Handle == IntPtr.Zero) return false;
        if (!GetCursorPos(out var cursor)) return false;

        var under = WindowFromPoint(cursor);
        if (under == IntPtr.Zero) return false;

        // WindowFromPoint returns the child, so compare roots.
        var root = GetAncestor(under, GaRoot);
        return root == Handle || under == Handle;
    }

    internal void Activate()
    {
        _window.Show();
        _window.Activate();
        _box?.Focus();
    }

    internal double Offset => _scroller?.VerticalOffset ?? 0;

    internal void ScrollTo(double offset) => _scroller?.ScrollToVerticalOffset(offset);

    internal string Text => _box?.Text ?? "";

    internal Window Window => _window;

    public void Dispose()
    {
        try { _window.Close(); }
        catch (InvalidOperationException) { }
    }
}

/// <summary>
/// Islet's real theme, loaded as loose XAML from the repository.
///
/// Since the colours became DynamicResource, a page rendered without them comes
/// out unstyled — and a DynamicResource whose key is missing falls back silently
/// rather than throwing, so a screenshot taken without this quietly stops
/// resembling what anybody sees.
/// </summary>
internal static class Theme
{
    internal static void Merge(Application app)
    {
        var root = RepositoryRoot();
        if (root is null) return;

        foreach (var name in new[] { "Theme.xaml", "Theme.Dark.xaml" })
        {
            var path = Path.Combine(root, "src", "Islet.App", name);
            if (!File.Exists(path)) continue;

            try
            {
                app.Resources.MergedDictionaries.Add(
                    new ResourceDictionary { Source = new Uri(path, UriKind.Absolute) });
            }
            catch (Exception ex) when (ex is IOException or UriFormatException or XamlLoadFailure)
            {
                Console.WriteLine($"  --    theme {name} not loaded: {ex.Message}");
            }
        }
    }

    private static string? RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Islet.slnx"))) return directory.FullName;
            directory = directory.Parent;
        }

        return null;
    }
}

/// <summary>A loader failure worth naming rather than catching everything.</summary>
internal sealed class XamlLoadFailure : Exception
{
    public XamlLoadFailure() { }

    public XamlLoadFailure(string message) : base(message) { }

    public XamlLoadFailure(string message, Exception inner) : base(message, inner) { }
}
