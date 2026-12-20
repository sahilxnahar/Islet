// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Islet.Modules.Snap.Harness;

/// <summary>
/// Starts the module for real and snaps live windows with it.
///
/// This exists because every interesting failure in this module is a failure
/// against a real window: the invisible resize border only has a size when DWM is
/// composing one, the work area only shrinks when there is a task bar in it, and a
/// window only refuses to move when it is maximised. None of it reproduces
/// headlessly.
///
/// Usage:  Islet.Modules.Snap.Harness.exe &lt;results-file&gt; [shots-directory]
/// It writes the outcome of every case to that file and exits with 1 on a failure.
/// </summary>
internal static class Program
{
    private static readonly StringBuilder Report = new();

    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        var resultsPath = args.Length > 0
            ? args[0]
            : Path.Combine(Path.GetTempPath(), "islet-snap-live.txt");

        var shotDirectory = args.Length > 1
            ? args[1]
            : Path.GetDirectoryName(resultsPath) ?? Path.GetTempPath();

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        application.Startup += (_, _) =>
        {
            var module = new SnapModule();

            // The hot keys go on a thread with a message loop. This is it.
            module.Start();

            var driver = new Thread(() =>
            {
                try
                {
                    Run(module, application.Dispatcher);
                }
                catch (Exception ex)
                {
                    Fail("harness", $"threw {ex.GetType().Name}: {ex.Message}");
                }
                finally
                {
                    // Whatever happened above, nothing this run opened is left on
                    // the desktop. A probe window outliving the harness that
                    // started it is this harness's mess, not the user's.
                    Probes.CloseAll();
                }

                // The settings page is XAML, which is parsed at run time: a mistyped
                // resource compiles perfectly and throws the first time it is opened.
                application.Dispatcher.Invoke(() => UiShot.Capture(module, shotDirectory, Note, Fail));

                application.Dispatcher.Invoke(() =>
                {
                    module.Stop();
                    application.Shutdown();
                });
            })
            { IsBackground = true };

            driver.SetApartmentState(ApartmentState.STA);
            driver.Start();
        };

        application.Run();

        Report.AppendLine(CultureInfo.InvariantCulture, $"\n{_passed} passed, {_failed} failed");
        File.WriteAllText(resultsPath, Report.ToString());

        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------

    private static void Run(SnapModule module, System.Windows.Threading.Dispatcher dispatcher)
    {
        var notepad = StartNotepad();
        if (notepad is null)
        {
            Fail("notepad", "did not open a window");
        }
        else
        {
            // One window for both halves of the run. Closing a Notepad window
            // while another is opening upsets the app itself — it is one process
            // behind several windows — and the resulting mess looks exactly like
            // this module failing.
            Note("notepad window  " + Win.Describe(notepad.Value));
            HotKeyPath(module, notepad.Value);
            Geometry(module, "notepad", notepad.Value);
            States(module, "notepad", notepad.Value);
            RestoresToWhereItWas(module, "notepad", notepad.Value);
            Win.PostMessage(notepad.Value, Win.WmClose, IntPtr.Zero, IntPtr.Zero);
        }

        var explorer = StartExplorer();
        if (explorer is null)
        {
            Fail("explorer", "did not open a window");
        }
        else
        {
            Note("explorer window  " + Win.Describe(explorer.Value));
            Geometry(module, "explorer", explorer.Value);
            States(module, "explorer", explorer.Value);
            Win.PostMessage(explorer.Value, Win.WmClose, IntPtr.Zero, IntPtr.Zero);
        }

        RefusesWhatItShould();

        // The four window features, against windows this harness opens itself.
        Features.Run(dispatcher, Pass, Fail, Note);

        // And the experiment that decided how the tab strip is built. It runs
        // last because it deliberately destroys a window to see what happens.
        Reparent.Investigate(dispatcher, Note, Pass, Fail);
    }

    /// <summary>
    /// A real Ctrl+Alt+Left, sent as keystrokes, with a window in front. Everything
    /// else here calls the module directly, which proves the arithmetic but not
    /// that a single key ever reaches it.
    /// </summary>
    private static void HotKeyPath(SnapModule module, IntPtr hwnd)
    {
        // Only this instance's own registration proves anything. A snap seen after
        // the keystroke says *something* snapped the window, not that we did — and
        // when Islet is running with snap switched on, that something is Islet. It
        // owns the hot keys, services the synthetic Ctrl+Alt+Left, and the check
        // goes green while the harness's own registration could be entirely broken.
        // A check that passes for another process is worse than no check: it is a
        // check that cannot fail.
        //
        // So require that we hold the key ourselves before pressing it, and treat
        // holding none as a skip with a reason rather than something to press on
        // through. Reported by the session that owns this module, which noticed
        // the log saying "0 shortcut(s) registered" beside a passing hotkey check.
        if (!module.IsRunning || module.RegisteredShortcutCount == 0)
        {
            Note("hotkey  this instance holds no snap shortcuts — another program, " +
                 "most likely a running Islet with snap switched on, owns them. The " +
                 "keystroke path was not exercised; any snap seen here would be its work.");
            return;
        }

        // Both keys, not just the left one: this function presses Ctrl+Alt+Left
        // and Ctrl+Alt+Right, so guarding on LeftHalf alone leaves the Right check
        // able to go green for whichever process owns that key. Today one process
        // takes all sixteen shortcuts or none, so the two share a fate and it
        // cannot bite — but that is a property of this environment, not of the
        // check, and it is the same reasoning that made the original look fine.
        if (module.RejectedShortcuts.Any(r =>
                r.Position is SnapPosition.LeftHalf or SnapPosition.RightHalf))
        {
            Note("hotkey  Ctrl+Alt+Left or Ctrl+Alt+Right is taken by another program " +
                 "on this machine; the keystroke path was not exercised.");
            return;
        }


        // A freshly started window usually owns the foreground, but Windows hands
        // it over on its own schedule and will refuse outright if something else
        // is still claiming it, so ask a few times before giving up.
        for (var attempt = 0; attempt < 6 && NativeMethods.GetForegroundWindow() != hwnd; attempt++)
        {
            Win.ShowWindow(hwnd, Win.SwRestore);
            Win.SetForegroundWindow(hwnd);
            Thread.Sleep(500);
        }

        if (NativeMethods.GetForegroundWindow() != hwnd)
        {
            Note("hotkey  notepad did not take the foreground; the keystroke path was not exercised.");
            return;
        }

        Win.Press(Win.VkLeft, Win.VkControl, Win.VkMenu);
        Thread.Sleep(700);

        Check("hotkey  Ctrl+Alt+Left", hwnd, SnapPosition.LeftHalf);

        Win.Press(Win.VkRight, Win.VkControl, Win.VkMenu);
        Thread.Sleep(700);
        Check("hotkey  Ctrl+Alt+Right", hwnd, SnapPosition.RightHalf);

        // The keystroke path left a remembered rectangle behind. Clear it, so the
        // restore case below starts from nothing and really is testing what it
        // says it is.
        module.SnapWindow(hwnd, SnapPosition.Restore);
        Thread.Sleep(400);
    }

    /// <summary>Every position that has a rectangle of its own, measured against it.</summary>
    private static void Geometry(SnapModule module, string app, IntPtr hwnd)
    {
        SnapPosition[] positions =
        [
            SnapPosition.LeftHalf, SnapPosition.RightHalf,
            SnapPosition.TopHalf, SnapPosition.BottomHalf,
            SnapPosition.TopLeftQuarter, SnapPosition.TopRightQuarter,
            SnapPosition.BottomLeftQuarter, SnapPosition.BottomRightQuarter,
            SnapPosition.LeftThird, SnapPosition.CentreThird, SnapPosition.RightThird,
            SnapPosition.LeftTwoThirds, SnapPosition.RightTwoThirds,
        ];

        foreach (var position in positions)
        {
            var outcome = module.SnapWindow(hwnd, position);
            Thread.Sleep(260);

            if (outcome != SnapOutcome.Moved)
            {
                Fail($"{app}  {position}", WindowSnapper.Describe(outcome));
                continue;
            }

            Check($"{app}  {position}", hwnd, position);
        }

        // Centre keeps the size it has, so it is checked against itself rather
        // than against the work area.
        var before = Frame(hwnd);
        if (module.SnapWindow(hwnd, SnapPosition.Centre) == SnapOutcome.Moved)
        {
            Thread.Sleep(260);
            var after = Frame(hwnd);
            var work = WorkArea(hwnd);
            var expected = SnapLayout.Centred(work, before.Width, before.Height);

            if (Same(after, expected)) Pass($"{app}  Centre");
            else Fail($"{app}  Centre", $"wanted {Show(expected)}, got {Show(after)}");
        }
        else
        {
            Fail($"{app}  Centre", "did not move");
        }

        // With a gap set, the window has to end up inside its half rather than on
        // the line: this is the arithmetic and the frame correction together.
        const int Gap = 12;

        if (module.SnapWindow(hwnd, SnapPosition.LeftHalf, Gap) == SnapOutcome.Moved)
        {
            Thread.Sleep(260);

            var work = WorkArea(hwnd);
            var expected = SnapLayout.For(SnapPosition.LeftHalf, work, Gap);
            var actual = Frame(hwnd);

            if (Same(actual, expected)) Pass($"{app}  LeftHalf with a {Gap}px gap");
            else Fail($"{app}  LeftHalf with a {Gap}px gap", $"wanted {Show(expected)}, got {Show(actual)}");
        }
        else
        {
            Fail($"{app}  LeftHalf with a gap", "did not move");
        }
    }

    /// <summary>A minimised window and a maximised one both have to be brought back first.</summary>
    private static void States(SnapModule module, string app, IntPtr hwnd)
    {
        Win.ShowWindow(hwnd, Win.SwMinimize);
        Thread.Sleep(500);

        var fromMinimised = module.SnapWindow(hwnd, SnapPosition.RightHalf);
        Thread.Sleep(500);

        if (fromMinimised != SnapOutcome.Moved) Fail($"{app}  from minimised", WindowSnapper.Describe(fromMinimised));
        else if (NativeMethods.IsIconic(hwnd)) Fail($"{app}  from minimised", "still minimised");
        else Check($"{app}  from minimised", hwnd, SnapPosition.RightHalf);

        Win.ShowWindow(hwnd, Win.SwMaximize);
        Thread.Sleep(500);

        var fromMaximised = module.SnapWindow(hwnd, SnapPosition.LeftHalf);
        Thread.Sleep(500);

        if (fromMaximised != SnapOutcome.Moved) Fail($"{app}  from maximised", WindowSnapper.Describe(fromMaximised));
        else if (NativeMethods.IsZoomed(hwnd)) Fail($"{app}  from maximised", "still maximised");
        else Check($"{app}  from maximised", hwnd, SnapPosition.LeftHalf);

        // And a real maximise, which should leave the window genuinely maximised
        // rather than merely work-area sized.
        if (module.SnapWindow(hwnd, SnapPosition.Maximise) == SnapOutcome.Moved)
        {
            Thread.Sleep(400);
            if (NativeMethods.IsZoomed(hwnd)) Pass($"{app}  Maximise");
            else Fail($"{app}  Maximise", "the window is not maximised");
        }
        else
        {
            Fail($"{app}  Maximise", "did not move");
        }
    }

    /// <summary>
    /// Snap twice, then ask for the original size: it has to be the size from
    /// before the FIRST snap, not the left half.
    /// </summary>
    private static void RestoresToWhereItWas(SnapModule module, string app, IntPtr hwnd)
    {
        NativeMethods.ShowWindow(hwnd, NativeMethods.SwRestore);
        Thread.Sleep(300);

        // Somewhere unremarkable to start from, so the check is not accidentally
        // comparing against a snapped rectangle.
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 220, 160, 900, 620,
            NativeMethods.SwpNoZOrder | NativeMethods.SwpNoOwnerZOrder | NativeMethods.SwpNoActivate);
        Thread.Sleep(400);

        NativeMethods.GetWindowRect(hwnd, out var original);

        module.SnapWindow(hwnd, SnapPosition.LeftHalf);
        Thread.Sleep(300);
        module.SnapWindow(hwnd, SnapPosition.TopRightQuarter);
        Thread.Sleep(300);

        var outcome = module.SnapWindow(hwnd, SnapPosition.Restore);
        Thread.Sleep(400);

        if (outcome != SnapOutcome.Moved)
        {
            Fail($"{app}  Restore", WindowSnapper.Describe(outcome));
            return;
        }

        NativeMethods.GetWindowRect(hwnd, out var now);

        if (Same(now, original)) Pass($"{app}  Restore after two snaps");
        else Fail($"{app}  Restore after two snaps", $"wanted {Show(original)}, got {Show(now)}");

        // Nothing is remembered any more, so a second restore has to do nothing
        // rather than put it back where the first one found it.
        var second = module.SnapWindow(hwnd, SnapPosition.Restore);
        if (second == SnapOutcome.NothingRemembered) Pass($"{app}  Restore twice is a no-op");
        else Fail($"{app}  Restore twice is a no-op", $"got {WindowSnapper.Describe(second)}");
    }

    /// <summary>The desktop and the task bar are windows too, and must be left alone.</summary>
    private static void RefusesWhatItShould()
    {
        if (!WindowSnapper.IsSnappable(NativeMethods.GetShellWindow())) Pass("refuses  the shell window");
        else Fail("refuses  the shell window", "it was accepted");

        if (!WindowSnapper.IsSnappable(NativeMethods.GetDesktopWindow())) Pass("refuses  the desktop");
        else Fail("refuses  the desktop", "it was accepted");

        var tray = Win.WaitForClass("Shell_TrayWnd", 1000, null, resizableOnly: false);
        if (tray == IntPtr.Zero)
        {
            Note("refuses  no task bar window found to test against.");
        }
        else if (!WindowSnapper.IsSnappable(tray))
        {
            Pass("refuses  the task bar");
        }
        else
        {
            Fail("refuses  the task bar", "it was accepted");
        }

        if (!WindowSnapper.IsSnappable(IntPtr.Zero)) Pass("refuses  a null handle");
        else Fail("refuses  a null handle", "it was accepted");
    }

    // ------------------------------------------------------------------

    private static void Check(string name, IntPtr hwnd, SnapPosition position)
    {
        var work = WorkArea(hwnd);
        var expected = SnapLayout.For(position, work, 0);
        var actual = Frame(hwnd);

        if (Same(actual, expected))
        {
            Pass(name);
            return;
        }

        // A window with a minimum size of its own cannot be made a third of a
        // narrow screen wide. That is the application's floor, not a bug here, so
        // say which edges are off rather than only that they are.
        Fail(name, $"wanted {Show(expected)}, got {Show(actual)}" +
                   $" (work area {Show(work)})");
    }

    private static NativeMethods.Rect WorkArea(IntPtr hwnd)
    {
        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MonitorDefaultToNearest);
        var info = new NativeMethods.MonitorInfo { cbSize = Marshal.SizeOf<NativeMethods.MonitorInfo>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        return info.rcWork;
    }

    /// <summary>What the user actually sees, which is what a snap is aiming at.</summary>
    private static NativeMethods.Rect Frame(IntPtr hwnd)
    {
        var size = Marshal.SizeOf<NativeMethods.Rect>();
        var hr = NativeMethods.DwmGetWindowAttribute(
            hwnd, NativeMethods.DwmwaExtendedFrameBounds, out NativeMethods.Rect frame, size);

        if (hr == 0 && frame.Width > 0) return frame;

        NativeMethods.GetWindowRect(hwnd, out var outer);
        return outer;
    }

    private static bool Same(NativeMethods.Rect a, NativeMethods.Rect b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    private static string Show(NativeMethods.Rect r) =>
        string.Format(CultureInfo.InvariantCulture, "{0},{1} {2}x{3}", r.Left, r.Top, r.Width, r.Height);

    // ------------------------------------------------------------------

    /// <summary>
    /// Notepad on Windows 11 is a packaged app behind an execution alias: the
    /// process that "notepad.exe" starts hands the request to the running copy and
    /// exits, so MainWindowHandle is zero for ever and the window has to be found
    /// by class, the same way Explorer's is.
    /// </summary>
    private static IntPtr? StartNotepad()
    {
        var before = Win.WindowsOfClass("Notepad");

        Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = true });

        var hwnd = Win.WaitForClass("Notepad", 15000, before);
        if (hwnd == IntPtr.Zero) return null;

        Thread.Sleep(1200);

        return hwnd;
    }

    private static IntPtr? StartExplorer()
    {
        // explorer.exe hands the request to the running shell and exits, so the
        // window has to be found by class rather than by process.
        var before = Win.WindowsOfClass("CabinetWClass");

        Process.Start(new ProcessStartInfo("explorer.exe", Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile))
        { UseShellExecute = true });

        var hwnd = Win.WaitForClass("CabinetWClass", 15000, before);
        if (hwnd == IntPtr.Zero) return null;

        // Explorer replaces its own window while it restores the last view, so the
        // first handle to appear is not always the one that survives. Settle, then
        // look again.
        Thread.Sleep(1800);

        if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
        {
            hwnd = Win.WaitForClass("CabinetWClass", 8000, before);
            if (hwnd == IntPtr.Zero) return null;
        }

        return hwnd;
    }

    // ------------------------------------------------------------------

    private static void Pass(string name)
    {
        _passed++;
        Report.AppendLine(CultureInfo.InvariantCulture, $"PASS  {name}");
    }

    private static void Fail(string name, string detail)
    {
        _failed++;
        Report.AppendLine(CultureInfo.InvariantCulture, $"FAIL  {name}: {detail}");
    }

    private static void Note(string text) => Report.AppendLine(CultureInfo.InvariantCulture, $"note  {text}");
}
