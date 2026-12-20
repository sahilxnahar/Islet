// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace Islet.Modules.Snap.Harness;

/// <summary>
/// The experiment that decided how window tabs are built.
///
/// The obvious way to make several applications share one frame with a strip of
/// tabs above them is <c>SetParent</c>: take the other process's top-level window
/// and make it a child of a window of ours. Every "tab manager for Windows" that
/// has ever shipped has tried it, and the ones that are still going have all
/// stopped. Rather than repeat that on somebody's machine, this measures what
/// actually happens — against a probe window this harness owns, so that nothing
/// that breaks belongs to anybody.
///
/// Two experiments, run in order, and both report what they saw rather than
/// passing or failing: the point is the measurement, not a verdict.
///
/// <b>One.</b> Reparent a probe, read back what changed about it, then put it
/// back. This is where the DPI, the window styles and the task bar entry are
/// looked at.
///
/// <b>Two.</b> Reparent a second probe and then close the host window without
/// restoring the parent first — which is what happens if Islet is closed, or
/// crashes, while a tab group is open. This is the one that settles it.
/// </summary>
internal static class Reparent
{
    /// <summary>
    /// Runs both experiments. Everything it learns goes through
    /// <paramref name="note"/>; <paramref name="pass"/> and <paramref name="fail"/>
    /// are used only for the two claims the README actually makes.
    /// </summary>
    internal static void Investigate(
        System.Windows.Threading.Dispatcher dispatcher,
        Action<string> note,
        Action<string> pass,
        Action<string, string> fail)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(note);

        var probe = Probes.Start("Islet reparent probe", 160, 160, 640, 420);
        if (probe is null)
        {
            note("reparent  no probe window opened; the experiment did not run.");
            return;
        }

        Window? host = null;
        var hostHandle = IntPtr.Zero;

        try
        {
            dispatcher.Invoke(() =>
            {
                host = OpenHost("Islet reparent host", 900, 100);
                hostHandle = new System.Windows.Interop.WindowInteropHelper(host).Handle;
            });

            if (hostHandle == IntPtr.Zero)
            {
                note("reparent  no host window; the experiment did not run.");
                return;
            }

            Measure(probe.Hwnd, hostHandle, note);

            // Put it back, and check the probe is still a usable top-level window
            // afterwards. A reparent that cannot be undone would be worse again.
            Win.SetParent(probe.Hwnd, IntPtr.Zero);
            Thread.Sleep(600);

            if (RealParent(probe.Hwnd) == NativeMethods.GetDesktopWindow() && NativeMethods.IsWindow(probe.Hwnd))
            {
                pass("reparent  the probe survived being put back");
            }
            else
            {
                fail("reparent  the probe survived being put back", "it did not come back as a top-level window");
            }
        }
        finally
        {
            dispatcher.Invoke(() => host?.Close());
            Probes.CloseAndWait(probe, 4000);
        }

        WhatHappensWhenTheParentGoes(dispatcher, note, pass, fail);
    }

    // ------------------------------------------------------------------

    /// <summary>Reads back everything that changed about a window when it was reparented.</summary>
    private static void Measure(IntPtr child, IntPtr host, Action<string> note)
    {
        var styleBefore = NativeMethods.GetWindowLong(child, NativeMethods.GwlStyle);
        var exStyleBefore = NativeMethods.GetWindowLong(child, NativeMethods.GwlExStyle);
        var dpiBefore = Win.GetDpiForWindow(child);
        NativeMethods.GetWindowRect(child, out var rectBefore);

        var result = Win.SetParent(child, host);
        var error = Marshal.GetLastWin32Error();

        Thread.Sleep(800);

        // GetAncestor(GA_PARENT), not GetParent. SetParent returns the previous
        // parent, which for a top-level window is NULL whether it worked or not,
        // and GetParent answers with the OWNER for any window that is not
        // WS_CHILD — which, after a SetParent that deliberately does not add
        // WS_CHILD, is this one. Both of the obvious ways to ask therefore say
        // the reparent did not happen while the window sits inside the host.
        if (RealParent(child) != host)
        {
            note(string.Create(CultureInfo.InvariantCulture,
                $"reparent  SetParent across processes was refused outright (error {error}) — the kindest outcome, and not the one seen on this machine."));
            return;
        }

        var styleAfter = NativeMethods.GetWindowLong(child, NativeMethods.GwlStyle);
        var exStyleAfter = NativeMethods.GetWindowLong(child, NativeMethods.GwlExStyle);
        var dpiAfter = Win.GetDpiForWindow(child);
        NativeMethods.GetWindowRect(child, out var rectAfter);

        const int WsChild = 0x40000000;
        const int WsPopup = unchecked((int)0x80000000);
        const int WsCaption = 0x00C00000;

        note(string.Create(CultureInfo.InvariantCulture,
            $"reparent  host is 0x{host:X}; GetAncestor(GA_PARENT)=0x{RealParent(child):X} but GetParent=0x{NativeMethods.GetParent(child):X} and IsChild={Win.IsChild(host, child)}"));

        note(string.Create(CultureInfo.InvariantCulture,
            $"reparent  styles 0x{styleBefore:X8} -> 0x{styleAfter:X8}: " +
            $"WS_CHILD {(styleBefore & WsChild) != 0} -> {(styleAfter & WsChild) != 0}, " +
            $"WS_POPUP {(styleBefore & WsPopup) != 0} -> {(styleAfter & WsPopup) != 0}, " +
            $"WS_CAPTION {(styleBefore & WsCaption) != 0} -> {(styleAfter & WsCaption) != 0}"));

        note(string.Create(CultureInfo.InvariantCulture,
            $"reparent  extended styles 0x{exStyleBefore:X8} -> 0x{exStyleAfter:X8}"));

        note(string.Create(CultureInfo.InvariantCulture,
            $"reparent  DPI reported for the window {dpiBefore} -> {dpiAfter}"));

        // A child's position is read against its parent's client area, so the same
        // numbers now mean a different place on screen.
        note(string.Create(CultureInfo.InvariantCulture,
            $"reparent  rectangle {Show(rectBefore)} -> {Show(rectAfter)}, now read against the parent's client area"));

        MeasureInputQueues(child, host, note);
    }

    /// <summary>
    /// Whether the two processes' input queues have been welded together.
    ///
    /// Windows attaches the input queues of a parent and child that belong to
    /// different threads, which is the documented behaviour and the one that
    /// matters most in practice: attached queues mean either program hanging
    /// freezes the other's input as well. Two threads sharing one queue report the
    /// same active and focused window through <c>GetGUIThreadInfo</c>; two threads
    /// with queues of their own do not.
    /// </summary>
    private static void MeasureInputQueues(IntPtr child, IntPtr host, Action<string> note)
    {
        var childThread = Win.GetWindowThreadProcessId(child, out _);
        var hostThread = Win.GetWindowThreadProcessId(host, out _);

        var childInfo = new Win.GuiThreadInfo { cbSize = Marshal.SizeOf<Win.GuiThreadInfo>() };
        var hostInfo = new Win.GuiThreadInfo { cbSize = Marshal.SizeOf<Win.GuiThreadInfo>() };

        if (!Win.GetGuiThreadInfo(childThread, ref childInfo) || !Win.GetGuiThreadInfo(hostThread, ref hostInfo))
        {
            note("reparent  the two threads' input state could not be read.");
            return;
        }

        var shared = childInfo.hwndActive == hostInfo.hwndActive && childInfo.hwndActive != IntPtr.Zero;

        note(string.Create(CultureInfo.InvariantCulture,
            $"reparent  input queues: the probe's thread reports active=0x{childInfo.hwndActive:X} " +
            $"focus=0x{childInfo.hwndFocus:X}, ours reports active=0x{hostInfo.hwndActive:X} " +
            $"focus=0x{hostInfo.hwndFocus:X} — {(shared ? "the same, so the queues are attached" : "different")}"));
    }

    /// <summary>
    /// The decisive one: what is left of the other application's window when the
    /// parent window goes away.
    /// </summary>
    private static void WhatHappensWhenTheParentGoes(
        System.Windows.Threading.Dispatcher dispatcher,
        Action<string> note,
        Action<string> pass,
        Action<string, string> fail)
    {
        var probe = Probes.Start("Islet orphan probe", 200, 200, 600, 400);
        if (probe is null)
        {
            note("reparent  no probe for the parent-death experiment; it did not run.");
            return;
        }

        Window? host = null;
        var hostHandle = IntPtr.Zero;

        try
        {
            dispatcher.Invoke(() =>
            {
                host = OpenHost("Islet orphan host", 940, 140);
                hostHandle = new System.Windows.Interop.WindowInteropHelper(host).Handle;
            });

            if (hostHandle == IntPtr.Zero)
            {
                note("reparent  no host window for the parent-death experiment.");
                return;
            }

            Win.SetParent(probe.Hwnd, hostHandle);
            Thread.Sleep(700);

            if (RealParent(probe.Hwnd) != hostHandle)
            {
                note("reparent  the probe would not become a child; the parent-death experiment did not run.");
                return;
            }

            // The host goes, without putting the child back first. This is Islet
            // being closed, or crashing, with a tab group open.
            dispatcher.Invoke(() => host?.Close());
            host = null;
            Thread.Sleep(1500);

            var windowAlive = NativeMethods.IsWindow(probe.Hwnd);
            var processAlive = !Probes.WaitForExit(probe, 2500);

            note(string.Create(CultureInfo.InvariantCulture,
                $"reparent  after the parent window was destroyed: the probe's window is " +
                $"{(windowAlive ? "still there" : "gone")} and its process is " +
                $"{(processAlive ? "still running" : "gone")}"));

            if (!windowAlive)
            {
                pass("reparent  closing the parent destroys the other application's window");
                note("reparent  the other application was never asked, and anything unsaved in it went with the window. " +
                     "This is why the tab strip raises and minimises windows instead.");
            }
            else
            {
                fail("reparent  closing the parent destroys the other application's window",
                     "the window survived on this build, which is not what the documentation says to expect");
            }
        }
        finally
        {
            dispatcher.Invoke(() => host?.Close());
            Probes.CloseAndWait(probe, 4000);
        }
    }

    /// <summary>A plain window of ours to be the parent in the experiment.</summary>
    private static Window OpenHost(string title, int left, int top)
    {
        var window = new Window
        {
            Title = title,
            Width = 820,
            Height = 560,
            Left = left,
            Top = top,
            Background = new SolidColorBrush(Color.FromRgb(0x24, 0x22, 0x2E)),
            ShowInTaskbar = false,
        };

        window.Show();
        return window;
    }

    private static string Show(NativeMethods.Rect r) =>
        string.Format(CultureInfo.InvariantCulture, "{0},{1} {2}x{3}", r.Left, r.Top, r.Width, r.Height);

    /// <summary>
    /// A window's actual parent. For an ordinary top-level window this is the
    /// desktop; for a reparented one it is the host, even while GetParent and
    /// IsChild both deny it.
    /// </summary>
    private static IntPtr RealParent(IntPtr hwnd) =>
        NativeMethods.GetAncestor(hwnd, NativeMethods.GaParent);
}
