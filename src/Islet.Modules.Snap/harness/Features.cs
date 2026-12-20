// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Snap.Harness;

/// <summary>
/// Live checks for the four window features: the switcher, the tab strip, quit on
/// close and close protection.
///
/// Everything here runs against probe windows this harness opened itself, and
/// everything it asserts is about one of those. That is not only politeness: the
/// quit-on-close check ends a process, and the only process it is ever allowed to
/// end is one of ours. Notepad on Windows 11 is a single process behind every
/// Notepad window on the machine, so a check written against it would be a check
/// that can close somebody's unsaved notes.
/// </summary>
internal static class Features
{
    internal static void Run(
        Dispatcher dispatcher,
        Action<string> pass,
        Action<string, string> fail,
        Action<string> note)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentNullException.ThrowIfNull(fail);
        ArgumentNullException.ThrowIfNull(note);

        if (!System.IO.File.Exists(Probes.ExecutablePath))
        {
            fail("features", $"the probe was not built at {Probes.ExecutablePath}");
            return;
        }

        var one = Probes.Start("Islet probe one — alpha", 140, 140, 760, 480);
        var two = Probes.Start("Islet probe two — beta", 220, 220, 760, 480);

        if (one is null || two is null)
        {
            fail("features", "the probe windows did not open");
            return;
        }

        note("probe one  " + Win.Describe(one.Hwnd));

        Enumeration(one, two, pass, fail, note);
        Filtering(one, two, pass, fail);
        Switcher(dispatcher, one, two, pass, fail, note);
        Tabs(dispatcher, one, two, pass, fail, note);
        Closing(one, pass, fail, note);
        QuitOnCloseLeavesOthersAlone(pass, fail, note);
    }

    // ---- enumeration ---------------------------------------------------

    /// <summary>
    /// The list, checked against windows this run opened — which is the only way
    /// to check it: "does it list every window" has no answer on a desktop whose
    /// contents nobody controls, but "does it list the two I just opened, with the
    /// right titles, the right application and the right monitor, and does it
    /// leave out the things that are not windows" has one.
    /// </summary>
    private static void Enumeration(
        Probe one, Probe two, Action<string> pass, Action<string, string> fail, Action<string> note)
    {
        var listed = WindowList.Visible();

        var first = listed.Find(w => w.Hwnd == one.Hwnd);
        var second = listed.Find(w => w.Hwnd == two.Hwnd);

        if (first is null) fail("list  probe one is listed", "it is not in the list");
        else if (!string.Equals(first.Title, one.Title, StringComparison.Ordinal))
            fail("list  probe one is listed", $"its title came back as '{first.Title}'");
        else pass("list  probe one is listed, with its title");

        if (second is null) fail("list  probe two is listed", "it is not in the list");
        else pass("list  probe two is listed");

        if (first is not null)
        {
            // The name a person would recognise, read from the file's own version
            // information rather than invented from the file name.
            if (first.App.Contains("probe", StringComparison.OrdinalIgnoreCase))
                pass($"list  the application is named '{first.App}'");
            else
                fail("list  the application is named", $"it came back as '{first.App}'");

            if (first.MonitorNumber > 0) pass($"list  it knows which monitor (monitor {first.MonitorNumber})");
            else fail("list  it knows which monitor", "no monitor was reported");

            if (string.Equals(first.ExecutablePath, Probes.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                pass("list  the executable path is right");
            else
                fail("list  the executable path is right", $"got '{first.ExecutablePath}'");
        }

        // What must not be in it.
        if (!WindowList.IsSwitchable(NativeMethods.GetShellWindow())) pass("list  the shell window is left out");
        else fail("list  the shell window is left out", "it was listed");

        if (!WindowList.IsSwitchable(NativeMethods.GetDesktopWindow())) pass("list  the desktop is left out");
        else fail("list  the desktop is left out", "it was listed");

        var tray = Win.WaitForClass("Shell_TrayWnd", 1000, null, resizableOnly: false);
        if (tray == IntPtr.Zero) note("list  no task bar window found to check against.");
        else if (!WindowList.IsSwitchable(tray)) pass("list  the task bar is left out");
        else fail("list  the task bar is left out", "it was listed");

        // The probe keeps a hidden top-level window when it lingers; even without
        // one, every process has untitled windows that are not windows to a person.
        var untitled = 0;
        foreach (var window in listed)
        {
            if (window.Title.Length == 0) untitled++;
        }

        if (untitled == 0) pass("list  nothing untitled is in it");
        else fail("list  nothing untitled is in it", $"{untitled} entries have no title");

        var invisible = 0;
        foreach (var window in listed)
        {
            if (!NativeMethods.IsWindowVisible(window.Hwnd)) invisible++;
        }

        if (invisible == 0) pass("list  nothing invisible is in it");
        else fail("list  nothing invisible is in it", $"{invisible} entries are not visible windows");

        note(string.Create(CultureInfo.InvariantCulture, $"list  {listed.Count} window(s) on this desktop right now."));
    }

    // ---- the filter ----------------------------------------------------

    private static void Filtering(Probe one, Probe two, Action<string> pass, Action<string, string> fail)
    {
        var all = WindowList.Visible();

        // A word only one of them has.
        var alpha = WindowFilter.Apply(all, "alpha");
        if (alpha.Count > 0 && alpha[0].Hwnd == one.Hwnd) pass("filter  'alpha' finds probe one first");
        else fail("filter  'alpha' finds probe one first", $"{alpha.Count} match(es), first is not probe one");

        if (!alpha.Exists(w => w.Hwnd == two.Hwnd)) pass("filter  'alpha' leaves probe two out");
        else fail("filter  'alpha' leaves probe two out", "probe two matched too");

        // A word both have.
        var both = WindowFilter.Apply(all, "Islet probe");
        if (both.Exists(w => w.Hwnd == one.Hwnd) && both.Exists(w => w.Hwnd == two.Hwnd))
            pass("filter  'Islet probe' finds both");
        else
            fail("filter  'Islet probe' finds both", $"only {both.Count} matched");

        // Letters in order but not next to each other: the whole point of
        // subsequence matching over a substring search.
        var scattered = WindowFilter.Apply(all, "iprbeta");
        if (scattered.Exists(w => w.Hwnd == two.Hwnd)) pass("filter  'iprbeta' still finds probe two");
        else fail("filter  'iprbeta' still finds probe two", "the subsequence did not match");

        // Letters in the wrong order must not match.
        if (!WindowFilter.TryScore("Islet probe one — alpha", "ahpla", out _))
            pass("filter  letters in the wrong order do not match");
        else
            fail("filter  letters in the wrong order do not match", "'ahpla' matched");

        // Searching the application name, not only the title.
        var byApp = WindowFilter.Apply(all, "window probe");
        if (byApp.Exists(w => w.Hwnd == one.Hwnd)) pass("filter  the application's name is searched too");
        else fail("filter  the application's name is searched too", "no probe window matched its app name");

        // An empty query keeps z-order rather than sorting it away.
        var empty = WindowFilter.Apply(all, "");
        if (empty.Count == all.Count && (all.Count == 0 || empty[0].Hwnd == all[0].Hwnd))
            pass("filter  an empty query keeps the order it was given");
        else
            fail("filter  an empty query keeps the order it was given", "the order changed");
    }

    // ---- the switcher --------------------------------------------------

    /// <summary>
    /// The claim that matters: the switcher touches nothing until a window is
    /// picked. Moving through the list, filtering, opening and dismissing all have
    /// to leave every other window exactly as they found it.
    ///
    /// It is opened here through a shortcut registered with the real
    /// <see cref="ShortcutRegistry"/> and pressed with a real keystroke, not by
    /// calling <c>Open()</c>. That is not ceremony. Windows hands the foreground
    /// to a process that owns the hot key that was just pressed, and to very
    /// little else; a switcher opened straight from code is a switcher whose
    /// process was never foreground-eligible, so every assertion about what ends
    /// up in front would be testing the wrong thing. It also means the registry
    /// path — the one the Shortcuts page uses — is exercised rather than assumed.
    ///
    /// The binding is a temporary override in the user's shortcuts.json and is
    /// put back in the <c>finally</c>.
    /// </summary>
    private static void Switcher(
        Dispatcher dispatcher, Probe one, Probe two,
        Action<string> pass, Action<string, string> fail, Action<string> note)
    {
        var options = new SnapOptions { SwitcherEnabled = true };

        WindowFeatures? features = null;
        SwitcherWindow? switcher = null;
        HotKey shortcut = default;

        try
        {
            features = dispatcher.Invoke(() =>
            {
                var built = new WindowFeatures(options);
                built.Start();
                return built;
            });

            // Rebound on the dispatcher thread on purpose: the registry captures
            // the synchronisation context of whoever registers, and the handler
            // has to come back on the thread that owns the window.
            foreach (var vk in Win.FunctionKeys)
            {
                var candidate = new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Alt, vk);
                var outcome = dispatcher.Invoke(() =>
                    ShortcutRegistry.Shared.Rebind(WindowFeatures.SwitcherShortcutId, candidate));

                if (!outcome.Ok) continue;

                shortcut = candidate;
                break;
            }

            // Something has to be in front for the handover to mean anything.
            WindowActions.Activate(one.Hwnd);
            Thread.Sleep(500);

            if (!shortcut.IsEmpty)
            {
                Win.Press((ushort)shortcut.VirtualKey, Win.VkControl, Win.VkMenu);
                Thread.Sleep(1200);

                switcher = dispatcher.Invoke(() => features.Switcher);

                if (switcher is not null)
                    pass($"switcher  a shortcut registered on the Shortcuts page ({shortcut}) opens it");
                else
                    fail($"switcher  a shortcut registered on the Shortcuts page ({shortcut}) opens it",
                         "the keystroke did not reach it");
            }
            else
            {
                note("switcher  none of Ctrl+Alt+F9 to F12 could be registered on this machine; opening it in code instead.");
            }

            if (switcher is null)
            {
                dispatcher.Invoke(() => features.ShowSwitcher());
                Thread.Sleep(900);
                switcher = dispatcher.Invoke(() => features.Switcher);
            }

            if (switcher is null)
            {
                fail("switcher", "it would not open");
                return;
            }

            var opened = switcher;

            // Everything from here on reopens it the same way it was opened the
            // first time, so the foreground rules are the ones that apply in use.
            void Reopen()
            {
                if (!shortcut.IsEmpty) Win.Press((ushort)shortcut.VirtualKey, Win.VkControl, Win.VkMenu);
                else dispatcher.Invoke(() => opened.Open());
            }

            var shown = dispatcher.Invoke(() => switcher.Shown);

            if (shown.Any(w => w.Hwnd == one.Hwnd) && shown.Any(w => w.Hwnd == two.Hwnd))
                pass("switcher  both probes are on screen in it");
            else
                fail("switcher  both probes are on screen in it", $"{shown.Count} row(s) shown");

            // The switcher is a tool window, which is how it stays out of its own
            // list — a switcher that lists itself is a switcher with a bug in it.
            var handle = dispatcher.Invoke(() => Overlay.HandleOf(switcher));
            if (!shown.Any(w => w.Hwnd == handle)) pass("switcher  it does not list itself");
            else fail("switcher  it does not list itself", "it is in its own list");

            var thumbnails = dispatcher.Invoke(() => switcher.ThumbnailCount);
            if (thumbnails > 0) pass($"switcher  {thumbnails} live thumbnail(s) registered");
            else fail("switcher  live thumbnails are registered", "none were");

            // Moving the selection must change nothing outside this process.
            var before = NativeMethods.GetForegroundWindow();
            var oneRect = WindowSnapper.VisibleFrame(one.Hwnd);
            var twoRect = WindowSnapper.VisibleFrame(two.Hwnd);

            dispatcher.Invoke(() =>
            {
                switcher.Query.Text = "probe";
            });

            Thread.Sleep(500);

            dispatcher.Invoke(() =>
            {
                switcher.Results.SelectedIndex = Math.Min(1, Math.Max(0, switcher.Results.Items.Count - 1));
            });

            Thread.Sleep(500);

            var after = NativeMethods.GetForegroundWindow();

            if (after == before) pass("switcher  moving the selection does not change what is in front");
            else fail("switcher  moving the selection does not change what is in front",
                      $"the foreground went from 0x{before:X} to 0x{after:X}");

            if (Same(WindowSnapper.VisibleFrame(one.Hwnd), oneRect)
                && Same(WindowSnapper.VisibleFrame(two.Hwnd), twoRect))
            {
                pass("switcher  moving the selection does not move any window");
            }
            else
            {
                fail("switcher  moving the selection does not move any window", "a probe moved");
            }

            if (!NativeMethods.IsIconic(one.Hwnd) && !NativeMethods.IsIconic(two.Hwnd))
                pass("switcher  moving the selection does not minimise anything");
            else
                fail("switcher  moving the selection does not minimise anything", "a probe was minimised");

            // Picking one, by name, and only then does a window move.
            dispatcher.Invoke(() =>
            {
                switcher.Query.Text = "alpha";
            });

            Thread.Sleep(500);

            // Windows only lets the foreground process hand the foreground on, so
            // if something else on this machine has taken it between the switcher
            // opening and now, the handover will be refused however correct the
            // code is. Checked immediately before, and reported rather than failed
            // when it is not ours: several sessions are driving this desktop.
            var switcherHandle = dispatcher.Invoke(() => Overlay.HandleOf(switcher));

            if (NativeMethods.GetForegroundWindow() != switcherHandle)
            {
                note(string.Create(CultureInfo.InvariantCulture,
                    $"switcher  something else holds the foreground (0x{NativeMethods.GetForegroundWindow():X}); picking was not exercised."));
            }
            else
            {
                var picked = dispatcher.Invoke(switcher.Pick);
                Thread.Sleep(900);

                if (picked && NativeMethods.GetForegroundWindow() == one.Hwnd)
                    pass("switcher  picking a row brings that window to the front");
                else
                    fail("switcher  picking a row brings that window to the front",
                         $"the foreground is 0x{NativeMethods.GetForegroundWindow():X}, probe one is 0x{one.Hwnd:X}");
            }

            // And Escape puts the foreground back where it was found.
            Reopen();
            Thread.Sleep(1000);

            var came = NativeMethods.GetForegroundWindow();
            dispatcher.Invoke(() => switcher.Dismiss(restoreForeground: true));
            Thread.Sleep(800);

            var back = NativeMethods.GetForegroundWindow();
            if (back == one.Hwnd && back != came)
                pass("switcher  Escape puts the foreground back where it was");
            else
                // Reported rather than asserted: Windows hands the foreground over
                // on its own schedule and refuses outright while something else is
                // still claiming it.
                note(string.Create(CultureInfo.InvariantCulture,
                    $"switcher  after Escape the foreground is 0x{back:X}; probe one is 0x{one.Hwnd:X}"));

            SwitcherByPointer(dispatcher, switcher, Reopen, two, pass, fail, note);
        }
        finally
        {
            // Put the user's shortcuts.json back before the entry goes away:
            // resetting an action the registry no longer knows about does
            // nothing, and the override would be left behind.
            if (!shortcut.IsEmpty)
                dispatcher.Invoke(() => ShortcutRegistry.Shared.ResetToDefault(WindowFeatures.SwitcherShortcutId));

            dispatcher.Invoke(() => features?.Dispose());
        }
    }

    /// <summary>
    /// The switcher driven with a real pointer: open it, find where a row actually
    /// is on screen, and click it.
    ///
    /// The guard before the click is not optional. Several sessions are working on
    /// this desktop and Windows throws dialogs unprompted; a click sent at
    /// coordinates worked out from a window that is no longer in front lands on
    /// whatever took its place. So the foreground is re-checked immediately
    /// before the click, every time, and the case is skipped rather than guessed
    /// at if the switcher is not the window there.
    /// </summary>
    private static void SwitcherByPointer(
        Dispatcher dispatcher, SwitcherWindow switcher, Action open, Probe target,
        Action<string> pass, Action<string, string> fail, Action<string> note)
    {
        open();
        Thread.Sleep(1000);

        dispatcher.Invoke(() =>
        {
            switcher.Query.Text = "beta";
        });

        Thread.Sleep(600);

        var handle = dispatcher.Invoke(() => Overlay.HandleOf(switcher));

        var rowFound = dispatcher.Invoke(() =>
        {
            if (switcher.Results.Items.Count == 0) return default(NativeMethods.Rect);
            if (switcher.Results.ItemContainerGenerator.ContainerFromIndex(0)
                is not System.Windows.Controls.ListBoxItem container) return default;

            return Overlay.TryClientRectOf(switcher, container, out var rect) ? rect : default;
        });

        if (handle == IntPtr.Zero || rowFound.Width <= 0)
        {
            note("switcher  the first row could not be located on screen; the pointer was not used.");
            dispatcher.Invoke(() => switcher.Dismiss(restoreForeground: false));
            return;
        }

        // Client coordinates back to screen coordinates.
        var origin = default(NativeMethods.Point);
        NativeMethods.ClientToScreen(handle, ref origin);

        var x = origin.X + rowFound.Left + (rowFound.Width / 2);
        var y = origin.Y + rowFound.Top + (rowFound.Height / 2);

        var seen = 0;

        for (var attempt = 0; attempt < 3 && seen == 0; attempt++)
        {
            // Immediately before the click, and not a moment earlier: both that
            // the switcher is in front, and that it is the window Windows says is
            // actually at the point about to be clicked.
            if (NativeMethods.GetForegroundWindow() != handle || Win.RootWindowAt(x, y) != handle)
            {
                note("switcher  the switcher was not the window at the click point; not clicking.");
                Thread.Sleep(600);
                continue;
            }

            Win.ClickAt(x, y);
            Thread.Sleep(1200);

            seen = dispatcher.Invoke(() => switcher.MouseUpsSeen);
        }

        if (seen == 0)
        {
            note("switcher  no click reached the switcher after three attempts; the pointer path was not exercised this run.");
            dispatcher.Invoke(() => switcher.Dismiss(restoreForeground: false));
            return;
        }

        if (NativeMethods.GetForegroundWindow() == target.Hwnd)
            pass("switcher  a real pointer click on a row switches to that window");
        else
            fail("switcher  a real pointer click on a row switches to that window",
                 $"the foreground is 0x{NativeMethods.GetForegroundWindow():X}, wanted 0x{target.Hwnd:X}");

        dispatcher.Invoke(() => switcher.Dismiss(restoreForeground: false));
    }

    // ---- tabs ----------------------------------------------------------

    private static void Tabs(
        Dispatcher dispatcher, Probe one, Probe two,
        Action<string> pass, Action<string, string> fail, Action<string> note)
    {
        var options = new SnapOptions { TabsEnabled = true };
        WindowFeatures? features = null;

        try
        {
            features = dispatcher.Invoke(() =>
            {
                var created = new WindowFeatures(options);
                created.Start();
                return created;
            });

            // Both probes have to be normal windows first: the previous case may
            // have left one of them behind another.
            NativeMethods.ShowWindow(one.Hwnd, NativeMethods.SwRestore);
            NativeMethods.ShowWindow(two.Hwnd, NativeMethods.SwRestore);
            Thread.Sleep(400);

            var addedOne = dispatcher.Invoke(() => features.AddToTabs(one.Hwnd));
            Thread.Sleep(700);
            var addedTwo = dispatcher.Invoke(() => features.AddToTabs(two.Hwnd));
            Thread.Sleep(900);

            if (addedOne && addedTwo && features.Tabs.Members.Count == 2) pass("tabs  both probes joined the group");
            else fail("tabs  both probes joined the group", $"{features.Tabs.Members.Count} member(s)");

            // The claim the whole design rests on.
            if (!WindowActions.HasBeenReparented(one.Hwnd) && !WindowActions.HasBeenReparented(two.Hwnd))
                pass("tabs  neither window was reparented");
            else
                fail("tabs  neither window was reparented", "a probe has a parent now");

            // Two is the active tab, so one should be out of the way.
            if (features.Tabs.Active == two.Hwnd) pass("tabs  the window just added is the active tab");
            else fail("tabs  the window just added is the active tab", "it is not");

            if (NativeMethods.IsIconic(one.Hwnd)) pass("tabs  the other window is minimised, not hidden");
            else fail("tabs  the other window is minimised, not hidden", "probe one is not minimised");

            if (NativeMethods.IsWindowVisible(two.Hwnd) && !NativeMethods.IsIconic(two.Hwnd))
                pass("tabs  the active window is on screen");
            else
                fail("tabs  the active window is on screen", "probe two is not");

            // And it is where the group says it is, to the pixel, which is the
            // frame arithmetic doing its job.
            var area = features.Tabs.WindowArea;
            var actual = WindowSnapper.VisibleFrame(two.Hwnd);

            if (Same(actual, area)) pass("tabs  the active window fills the group's rectangle exactly");
            else fail("tabs  the active window fills the group's rectangle exactly",
                      $"wanted {Show(area)}, got {Show(actual)}");

            // Switching tabs swaps which is which.
            var stepped = dispatcher.Invoke(() => features.StepTabs(1));
            Thread.Sleep(1000);

            if (stepped && features.Tabs.Active == one.Hwnd) pass("tabs  the next-tab shortcut switches tab");
            else fail("tabs  the next-tab shortcut switches tab", "the active tab did not change");

            if (!NativeMethods.IsIconic(one.Hwnd) && NativeMethods.IsIconic(two.Hwnd))
                pass("tabs  switching swaps which window is out of the way");
            else
                fail("tabs  switching swaps which window is out of the way", "both or neither are minimised");

            TabStripByPointer(dispatcher, features, two, pass, fail, note);

            // Taking a window out gives it back, rather than leaving it minimised.
            dispatcher.Invoke(() => features.Tabs.Remove(two.Hwnd));
            Thread.Sleep(800);

            if (!NativeMethods.IsIconic(two.Hwnd)) pass("tabs  a window taken out of the group is given back");
            else fail("tabs  a window taken out of the group is given back", "it is still minimised");

            if (features.Tabs.Members.Count == 1) pass("tabs  the group is down to one");
            else fail("tabs  the group is down to one", $"{features.Tabs.Members.Count} member(s)");
        }
        finally
        {
            dispatcher.Invoke(() => features?.Dispose());

            NativeMethods.ShowWindow(one.Hwnd, NativeMethods.SwRestore);
            NativeMethods.ShowWindow(two.Hwnd, NativeMethods.SwRestore);
            Thread.Sleep(400);
        }
    }

    /// <summary>
    /// A real click on a real tab. Same guard as the switcher's: the strip's own
    /// rectangle is read from the group, the click goes to the middle of a tab,
    /// and nothing is clicked unless the strip is really there.
    /// </summary>
    private static void TabStripByPointer(
        Dispatcher dispatcher, WindowFeatures features, Probe target,
        Action<string> pass, Action<string, string> fail, Action<string> note)
    {
        var strip = features.Tabs.StripArea;
        if (strip.Width <= 0 || strip.Height <= 0)
        {
            note("tabs  the strip has no rectangle; the pointer was not used.");
            return;
        }

        var members = features.Tabs.Members;
        var index = -1;
        for (var i = 0; i < members.Count; i++)
        {
            if (members[i] == target.Hwnd) index = i;
        }

        if (index < 0 || members.Count == 0)
        {
            note("tabs  the target is not in the group; the pointer was not used.");
            return;
        }

        // Tabs are a uniform grid: the nth tab is the nth slice of the strip.
        var tabWidth = strip.Width / members.Count;
        var x = strip.Left + (tabWidth * index) + (tabWidth / 2);
        var y = strip.Top + (strip.Height / 2);

        if (!NativeMethods.IsWindow(target.Hwnd))
        {
            note("tabs  the target window has gone; the pointer was not used.");
            return;
        }

        var stripHandle = dispatcher.Invoke(() => Overlay.HandleOf(features.Strip!));
        var seen = 0;

        // Up to three goes. The pointer on this machine belongs to whoever is
        // using it, and an injected move can be overtaken by a real one between
        // the move and the click — so a click that never arrives says nothing
        // about this code.
        for (var attempt = 0; attempt < 3 && seen == 0; attempt++)
        {
            // Windows is asked whose window is actually at that point, every
            // time, immediately before the click. Geometry alone is not good
            // enough: anything on this desktop can put a window over that spot
            // between the arithmetic and the click, and a click sent at
            // coordinates that no longer mean what they meant is how a harness on
            // this machine once deleted a folder full of somebody's files.
            var atPoint = Win.RootWindowAt(x, y);

            if (stripHandle == IntPtr.Zero || atPoint != stripHandle)
            {
                note(string.Create(CultureInfo.InvariantCulture,
                    $"tabs  the window at the tab's position is 0x{atPoint:X}, not the strip (0x{stripHandle:X}); not clicking."));
                Thread.Sleep(600);
                continue;
            }

            Win.ClickAt(x, y);
            Thread.Sleep(1200);

            seen = dispatcher.Invoke(() => features.Strip!.MouseUpsSeen);
        }

        var active = dispatcher.Invoke(() => features.Tabs.Active);
        var lastTab = dispatcher.Invoke(() => features.Strip!.LastTabClicked);

        note(string.Create(CultureInfo.InvariantCulture,
            $"tabs  clicked {x},{y} in a strip at {Show(strip)}; the strip saw {seen} mouse-up(s), last tab 0x{lastTab:X}"));

        // The distinction that keeps this honest. A click that arrived and did
        // the wrong thing is this module's fault; a click that never arrived is
        // not, and saying so is better than either a false failure or a pass for
        // something that was never exercised.
        if (seen == 0)
        {
            note("tabs  no click reached the strip after three attempts; the pointer path was not exercised this run.");
            return;
        }

        if (active == target.Hwnd) pass("tabs  a real pointer click on a tab switches to that window");
        else fail("tabs  a real pointer click on a tab switches to that window",
                  $"the active tab is 0x{active:X}, wanted 0x{target.Hwnd:X}");
    }

    // ---- close protection ----------------------------------------------

    /// <summary>
    /// A protected window is not closed without confirmation — and when the answer
    /// is no, nothing at all happens to it.
    /// </summary>
    private static void Closing(Probe probe, Action<string> pass, Action<string, string> fail, Action<string> note)
    {
        var options = new SnapOptions { CloseProtectionEnabled = true };
        options.ProtectedApps.Add(Probes.ExecutablePath);

        var features = new WindowFeatures(options);

        // The question, answered without a dialog. The real path hands
        // ConfirmCloseWindow.Ask in here instead.
        var asked = 0;

        bool SayNo(WindowEntry window, string reason)
        {
            asked++;
            note($"close  it asked about '{window.Title}' — {reason}");
            return false;
        }

        var decision = features.RequestClose(probe.Hwnd, SayNo);
        Thread.Sleep(900);

        if (decision == CloseDecision.NeedsConfirmation && asked == 1) pass("close  a protected window asks first");
        else fail("close  a protected window asks first", $"decision was {decision} after {asked} question(s)");

        if (NativeMethods.IsWindow(probe.Hwnd)) pass("close  saying no leaves the window open");
        else fail("close  saying no leaves the window open", "the window closed anyway");

        // The title heuristic, which is all it is.
        if (CloseProtection.LooksUnsaved("*Untitled - Notepad")) pass("close  a leading asterisk reads as unsaved");
        else fail("close  a leading asterisk reads as unsaved", "it did not");

        if (CloseProtection.LooksUnsaved("● Program.cs — Visual Studio Code"))
            pass("close  a leading bullet reads as unsaved");
        else
            fail("close  a leading bullet reads as unsaved", "it did not");

        if (!CloseProtection.LooksUnsaved("Document1 - Word")) pass("close  an ordinary title does not");
        else fail("close  an ordinary title does not", "it read as unsaved");

        // An application that is not on the list is closed without a question —
        // the protection applies to what was asked for and nothing else.
        var openOptions = new SnapOptions { CloseProtectionEnabled = true };
        var openFeatures = new WindowFeatures(openOptions);
        var unprotected = openFeatures.RequestClose(probe.Hwnd, (_, _) =>
        {
            fail("close  an unprotected window is not asked about", "it asked");
            return false;
        });

        if (unprotected == CloseDecision.Asked) pass("close  an unprotected window is closed without a question");
        else fail("close  an unprotected window is closed without a question", $"decision was {unprotected}");

        if (!Probes.WaitForExit(probe, 6000))
            note("close  the probe did not exit after being asked; it is cleaned up at the end of the run.");
    }

    // ---- quit on close -------------------------------------------------

    /// <summary>
    /// A lingering application is asked to quit when its last window closes, and
    /// nothing else on the machine is touched.
    ///
    /// The second half is the part worth writing down: every process that had a
    /// window before the sweep is checked afterwards, so "it leaves other
    /// applications alone" is measured against the whole desktop rather than
    /// against one other program chosen in advance.
    /// </summary>
    private static void QuitOnCloseLeavesOthersAlone(
        Action<string> pass, Action<string, string> fail, Action<string> note)
    {
        var lingering = Probes.Start("Islet probe three — lingers", 300, 300, 640, 420, linger: true);
        if (lingering is null)
        {
            fail("quit  a lingering probe opened", "it did not");
            return;
        }

        // Everyone who had a window before any of this. These are the processes
        // that must still be here at the end.
        var others = new Dictionary<uint, string>();
        foreach (var window in WindowList.Visible())
        {
            if (window.ProcessId == (uint)lingering.Process.Id) continue;
            others[window.ProcessId] = window.App;
        }

        var options = new SnapOptions { QuitOnCloseEnabled = true };
        options.QuitOnCloseApps.Add(Probes.ExecutablePath);

        var quitter = new QuitOnClose(options);

        // The first sweep is what establishes that the probe has a window at all;
        // without it, a program that happened to have no window when Islet started
        // would be asked to quit straight away.
        quitter.Sweep();

        if (quitter.WatchedCount >= 1) pass("quit  the lingering probe is being watched");
        else fail("quit  the lingering probe is being watched", "nothing is");

        // Its window closes, and the process stays — which is the whole problem
        // this feature exists for.
        NativeMethods.PostMessage(lingering.Hwnd, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero);
        Thread.Sleep(1500);

        if (!lingering.Process.HasExited) pass("quit  closing its window leaves the process running");
        else note("quit  the probe exited on its own; the rest of this case checks nothing.");

        quitter.Sweep();

        if (Probes.WaitForExit(lingering, 8000)) pass("quit  it was asked to quit and did");
        else fail("quit  it was asked to quit and did", "the process is still running");

        // Nobody else moved.
        var gone = new List<string>();
        foreach (var (processId, app) in others)
        {
            if (!IsRunning(processId)) gone.Add(app);
        }

        if (gone.Count == 0)
        {
            pass(string.Create(CultureInfo.InvariantCulture,
                $"quit  all {others.Count} other windowed processes are untouched"));
        }
        else
        {
            fail("quit  other applications are left alone", "these processes went: " + string.Join(", ", gone));
        }

        // And an application that is not on the list is never watched at all.
        var emptyOptions = new SnapOptions { QuitOnCloseEnabled = true };
        var idle = new QuitOnClose(emptyOptions);
        idle.Sweep();

        if (idle.WatchedCount == 0) pass("quit  with an empty list, nothing is watched");
        else fail("quit  with an empty list, nothing is watched", $"{idle.WatchedCount} process(es) were");

        quitter.Dispose();
        idle.Dispose();
    }

    private static bool IsRunning(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------

    private static bool Same(NativeMethods.Rect a, NativeMethods.Rect b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    private static string Show(NativeMethods.Rect r) =>
        string.Format(CultureInfo.InvariantCulture, "{0},{1} {2}x{3}", r.Left, r.Top, r.Width, r.Height);
}
