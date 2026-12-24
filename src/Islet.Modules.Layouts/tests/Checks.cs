// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Layouts.Tests;

/// <summary>
/// Headless checks for window layouts.
///
/// They cover what is wrong without looking wrong: a window given to the wrong place
/// because another of the same program was nearer, one that comes back seven pixels to
/// the left each time, one that lands on a monitor that is not there, and a good
/// arrangement overwritten by the heap Windows makes when a monitor goes. Nothing here
/// sees the real desktop, so it is safe to run while Islet is.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    // A 1920x1080 panel at 125% with a 60 pixel task bar, and what might be plugged in.
    private static readonly SavedScreen Laptop = Screen(@"\\?\DISPLAY#CMN1560#4&1&0&UID1#{g}", 0, 0, 1920, 1080, 1.25, primary: true, bar: 60);
    private static readonly SavedScreen Desk = Screen(@"\\?\DISPLAY#GSM5B09#5&1&0&UID7#{g}", 1920, 0, 2560, 1440, 1.0, bar: 48);
    private static readonly SavedScreen Tall4K = Screen(@"\\?\DISPLAY#DEL4100#5&2&0&UID9#{g}", -3840, 0, 3840, 2160, 2.0, bar: 96);

    private static readonly Edges Border125 = new(8, 0, 8, 8);
    private static readonly Edges Border100 = new(7, 0, 7, 7);

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        ProgramChecks();
        MarkChecks();
        MatchingChecks();
        PlacingUnchangedChecks();
        PlacingElsewhereChecks();
        AbsentMonitorChecks();
        NeverOffScreenChecks();
        WorkspaceChecks();
        RestoreChecks();
        StartingChecks();
        ReportChecks();
        MemoryChecks();
        StoreChecks();
        ModuleChecks();
        ShortcutChecks();
        SetChecks();
        PageChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ---- which program ----

    private static void ProgramChecks()
    {
        Section("Whether two windows are the same program");

        const string NotepadOld = @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2312.18.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe";
        const string NotepadNew = @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2401.26.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe";

        Eq("a Store app survives an update", ProgramName.Stable(NotepadOld), ProgramName.Stable(NotepadNew));
        Eq("so does one that updates itself",
            ProgramName.Stable(@"C:\Users\a\AppData\Local\slack\app-4.35.126\slack.exe"),
            ProgramName.Stable(@"C:\Users\a\AppData\Local\slack\app-4.36.0\slack.exe"));
        Check("two different Store apps stay different",
            ProgramName.Stable(NotepadOld) != ProgramName.Stable(NotepadOld.Replace("WindowsNotepad", "Paint", StringComparison.Ordinal)));
        Check("a folder that is only a number is a name, not a version",
            ProgramName.Stable(@"C:\Tools\7\a.exe") != ProgramName.Stable(@"C:\Tools\8\a.exe"));
        Check("the file's own name is never treated as a version",
            ProgramName.Stable(@"C:\Tools\1.2") != ProgramName.Stable(@"C:\Tools\1.3"));

        var frame = new SavedWindow { Program = @"C:\Windows\System32\ApplicationFrameHost.exe" };
        Check("two Store apps in one host are told apart by their ids", !ProgramName.IsSame(
            frame with { AppId = "Calculator!App" }, frame with { AppId = "Settings!App" }));
        Check("and matched by them", ProgramName.IsSame(
            frame with { AppId = "Calculator!App" }, frame with { AppId = "calculator!app" }));
        Check("and not guessed at without them", !ProgramName.IsSame(frame, frame));

        var browser = new SavedWindow { Program = @"C:\chrome.exe" };
        Check("an installed web app is not a browser window", !ProgramName.IsSame(
            browser with { AppId = "Chrome" }, browser with { AppId = "Chrome._crx_abc" }));
        Check("a window with no program matches nothing, itself included",
            !ProgramName.IsSame(new SavedWindow(), new SavedWindow()));

        Eq("WPF's class has a new id per window", "HwndWrapper", ProgramName.Kind("HwndWrapper[App.exe;;3f2a]"));
        Eq("Windows Forms' class differs per run", "WindowsForms10.Window.8", ProgramName.Kind("WindowsForms10.Window.8.app.0.141b42a_r6_ad1"));
        Eq("MFC's too", "Afx", ProgramName.Kind("Afx:00400000:8:00010003"));
        Eq("anything else is kept", "CabinetWClass", ProgramName.Kind("CabinetWClass"));
    }

    // ---- titles ----

    private static void MarkChecks()
    {
        Section("What is kept of a title");

        Eq("the same title and salt give the same mark", TitleMark.Of("Budget", "s"), TitleMark.Of(" Budget ", "s"));
        Check("another layout's salt gives another", TitleMark.Of("Budget", "s1") != TitleMark.Of("Budget", "s2"));
        Eq("no title, no mark", TitleMark.None, TitleMark.Of("  ", "s"));
        Eq("no salt, no mark", TitleMark.None, TitleMark.Of("Budget", ""));
        Check("salts are not reused", TitleMark.NewSalt() != TitleMark.NewSalt());

        var marks = Enumerable.Range(0, 500).Select(i => TitleMark.Of($"Document {i}", "s")).ToList();
        Check("it is sixteen bits and no more", marks.All(m => m is >= 0 and <= 0xFFFF));
        Check("and still tells hundreds of titles apart", marks.Distinct().Count() > 480);
    }

    // ---- matching ----

    private static void MatchingChecks()
    {
        Section("Which open window is which saved one");

        var left = new ScreenRect(0, 0, 900, 900);
        var right = new ScreenRect(1000, 0, 1900, 900);

        // Two windows of one program that have since swapped places. By distance each
        // looks like the other; the title says otherwise.
        var layout = Layout([Laptop],
            Window("explorer", left, title: "Photos"), Window("explorer", right, title: "Invoices"));
        var swapped = Match(layout, Open(1, "explorer", right, "Photos"), Open(2, "explorer", left, "Invoices"));
        Check("two windows of one program are told apart by title",
            swapped.SequenceEqual([new(0, 0, MatchedBy.Title), new(1, 1, MatchedBy.Title)]));

        // Same again, but the windows were never closed and both have new titles.
        layout = Layout([Laptop],
            Window("code", left, title: "a.cs", handle: 1), Window("code", right, title: "b.cs", handle: 2));
        var still = Match(layout, Open(2, "code", left, "a.cs"), Open(1, "code", right, "c.cs"));
        Check("a window still open is recognised whatever its title says now",
            still.SequenceEqual([new(0, 1, MatchedBy.Identity), new(1, 0, MatchedBy.Identity)]));

        // The handle was handed out again to another program after a restart.
        layout = Layout([Laptop], Window("word", left, handle: 1));
        Check("a reused handle is not believed about another program",
            Match(layout, Open(1, "excel", left, "x")).Count == 0);
        Check("nor about the same program started at another time",
            Match(layout, Open(1, "word", left, "x", started: 99))[0].By == MatchedBy.Nearest);

        layout = Layout([Laptop], Window("chrome", left, title: "Mail"), Window("chrome", right, title: "News"));
        var changed = Match(layout, Open(5, "chrome", new(980, 10, 1880, 910), "Maps"), Open(6, "chrome", new(20, 10, 920, 910), "Video"));
        Check("with both titles changed, each goes to the nearer place",
            changed.SequenceEqual([new(0, 1, MatchedBy.Nearest), new(1, 0, MatchedBy.Nearest)]));

        // "News" is the farther of the two from its place. It must still get it.
        var one = Match(layout, Open(5, "chrome", right, "Something else"), Open(6, "chrome", left, "News"));
        Check("a title is trusted before a distance",
            one.SequenceEqual([new(0, 0, MatchedBy.Nearest), new(1, 1, MatchedBy.Title)]));

        Eq("one open window fills only one place", 1, Match(layout, Open(5, "chrome", left, "Mail")).Count);
        Eq("and a third is left alone", 2, Match(layout,
            Open(5, "chrome", left, "a"), Open(6, "chrome", right, "b"), Open(7, "chrome", left, "c")).Count);
        Check("a different sort of window of the same program is not taken", Match(
            Layout([Laptop], Window("app", left) with { Kind = "Main" }), Open(1, "app", left, "x")).Count == 0);
        Eq("nothing open, nothing matched", 0, Match(layout).Count);

        layout = Layout([Laptop], Window("pad", left, title: "Untitled"), Window("pad", right, title: "Untitled"));
        Check("identical titles fall back on distance", Match(layout,
            Open(1, "pad", right, "Untitled"), Open(2, "pad", left, "Untitled"))
            .SequenceEqual([new(0, 1, MatchedBy.Title), new(1, 0, MatchedBy.Title)]));
    }

    // ---- placing ----

    private static void PlacingUnchangedChecks()
    {
        Section("On the monitor it came from");

        // Flush left with its invisible border off the edge. Tidying that to zero is
        // the classic way to make a window creep.
        var snapped = new ScreenRect(-8, 0, 968, 1028);
        Eq("a snapped window goes back to the pixel", snapped, Place(snapped, Laptop, [Laptop]).Bounds);

        var hanging = new ScreenRect(1500, 300, 2300, 900);
        Eq("one kept half off the side goes back there", hanging, Place(hanging, Laptop, [Laptop]).Bounds);

        var gone = new ScreenRect(3000, 300, 3800, 900);
        Check("one saved right off the screen is brought in", IsOn(Place(gone, Laptop, [Laptop])));
        var above = new ScreenRect(200, -700, 1000, -100);
        Check("so is one with its title bar above the top", IsOn(Place(above, Laptop, [Laptop])));
        var below = new ScreenRect(200, 1070, 1000, 1700);
        Check("and one with its title bar under the task bar", IsOn(Place(below, Laptop, [Laptop])));

        // The same monitor, now to the left of the laptop instead of the right.
        var onDesk = new ScreenRect(2000, 100, 2900, 800);
        var moved = Desk with { Bounds = Shift(Desk.Bounds, -4480, 0), WorkArea = Shift(Desk.WorkArea, -4480, 0) };
        Eq("a monitor dragged to the other side takes its windows along",
            Shift(onDesk, -4480, 0), Place(onDesk, Desk, [Laptop, moved]).Bounds);
    }

    private static void PlacingElsewhereChecks()
    {
        Section("At another scale or resolution");

        // The same panel, set from 125% to 150%.
        var at150 = Laptop with { Scale = 1.5, WorkArea = new(0, 0, 1920, 1008) };
        var ordinary = new ScreenRect(400, 200, 1200, 800);
        var scaled = Place(ordinary, Laptop, [at150]);
        Eq("a window keeps the size the eye sees", 1.2, Math.Round(Seen(scaled).Width / 784.0, 2));
        Check("and is on the screen", IsOn(scaled));

        // The same panel at 1280x720.
        var small = Laptop with { Bounds = new(0, 0, 1280, 720), WorkArea = new(0, 0, 1280, 660) };
        var leftHalf = Border125.Around(new ScreenRect(0, 0, 960, 1020));
        var rightHalf = Border125.Around(new ScreenRect(960, 0, 1920, 1020));
        Eq("a left half is still a left half", new ScreenRect(0, 0, 640, 660), Seen(Place(leftHalf, Laptop, [small])));
        Eq("a right half meets it exactly", new ScreenRect(640, 0, 1280, 660), Seen(Place(rightHalf, Laptop, [small])));

        var third = Border125.Around(new ScreenRect(640, 0, 1280, 1020));
        var placed = Seen(Place(third, Laptop, [small]));
        Check("a middle third stays a third", Math.Abs(placed.Width - 427) <= 1 && Math.Abs(placed.Left - 427) <= 1);

        var gap = Border125.Around(new ScreenRect(10, 10, 950, 1010));
        Check("a small gap round a tile does not stop it being one", WindowPlacer.IsTiled(Border125.Inside(gap), Laptop));

        var centred = Border125.Around(new ScreenRect(660, 310, 1260, 710));
        var c = Seen(Place(centred, Laptop, [small]));
        Check("a centred window stays centred", Math.Abs((c.Left + c.Right) - 1280) <= 2 && Math.Abs((c.Top + c.Bottom) - 660) <= 2);

        var big = Seen(Place(Border125.Around(new ScreenRect(100, 100, 1700, 900)), Laptop, [small]));
        Check("a window too big for the screen is made to fit", big.FitsInside(small.WorkArea));

        var dialog = Window("d", Border125.Around(new ScreenRect(0, 0, 500, 1020))) with { Resizable = false, ScreenId = Laptop.Id };
        var fixedSize = Place(dialog, [Laptop], [small]);
        Eq("one that cannot be resized is not, even when tiled", 500, Seen(fixedSize).Width);
        Eq("and shows its top left when it cannot fit", 0, Seen(fixedSize).Top);
    }

    private static void AbsentMonitorChecks()
    {
        Section("When a monitor is not there");

        // From 100% outside to 125% on the panel.
        var half = Border100.Around(new ScreenRect(1920, 0, 3200, 1392));
        var home = Place(Window("a", half) with { Border = Border100, ScreenId = Desk.Id }, [Laptop, Desk], [Laptop]);
        Eq("its windows go to the one that is", Laptop.Id, home.Screen.Id);
        Eq("a half of it becomes a half of this", new ScreenRect(0, 0, 960, 1020), Seen(home));
        Eq("with the wider invisible border of the higher scale", new Edges(9, 0, 9, 9), home.Border);

        var office = Screen(@"\\?\DISPLAY#AOC2701#5&9&0&UID3#{g}", 1920, 0, 1920, 1200, 1.0);
        Eq("another second monitor stands in for the one at home", office.Id,
            Place(half, Desk, [Laptop, office], [Laptop, Desk]).Screen.Id);

        var otherPort = Desk with { Id = @"\\?\DISPLAY#GSM5B09#5&1&0&UID99#{g}" };
        var stranger = Screen(@"\\?\DISPLAY#AAA0001#5&9&0&UID3#{g}", -1920, 0, 1920, 1080, 1.0);
        Eq("the same model on another port is the same monitor", otherPort.Id,
            Place(half, Desk, [stranger, Laptop, otherPort], [Laptop, Desk]).Screen.Id);

        // Two monitors of one model, one of them on a new port.
        var twin = Desk with { Id = @"\\?\DISPLAY#GSM5B09#5&1&0&UID8#{g}", Bounds = Shift(Desk.Bounds, 2560, 0), WorkArea = Shift(Desk.WorkArea, 2560, 0) };
        var map = WindowPlacer.MapScreens([Desk, twin], [twin, Desk with { Id = otherPort.Id }]);
        Check("twins keep the one whose id is known", map[twin.Id].Id == twin.Id && map[Desk.Id].Id == otherPort.Id);

        var lidShut = Place(new(400, 200, 1200, 800), Laptop, [Desk with { IsPrimary = true }], [Laptop, Desk]);
        Eq("with the lid shut the panel's windows go to the other", Desk.Id, lidShut.Screen.Id);
        Check("and are on it", IsOn(lidShut));

        var lost = Place(Window("x", new(9000, 9000, 9500, 9500)) with { ScreenId = "never described" }, [Laptop], [Laptop]);
        Check("a monitor the layout does not describe is survived", IsOn(lost));
        Check("no monitors at all is an answer, not a crash", WindowPlacer.Place(Window("x", half), [Desk], [],
            WindowPlacer.MapScreens([Desk], [])) is null);
        Eq("a monitor with no model in its id is not matched on that", null, WindowPlacer.Model(@"\\.\DISPLAY1"));
    }

    /// <summary>
    /// The promise is "never", so it is checked over every combination of a few hundred
    /// windows and monitors rather than the ones that came to mind.
    /// </summary>
    private static void NeverOffScreenChecks()
    {
        Section("Never off the screen");

        SavedScreen[] all =
        [
            Laptop, Desk, Tall4K,
            Screen("a#A#1", 0, 0, 1280, 720, 1.5, primary: true),
            Screen("b#B#2", 0, -1080, 1920, 1080, 1.0),
            Screen("c#C#3", 0, 0, 1080, 1920, 1.25, bar: 60),
        ];

        int tried = 0, off = 0, unreachable = 0;

        foreach (var from in all)
        foreach (var to in all)
        for (var x = -1; x <= 4; x++)
        for (var y = -1; y <= 4; y++)
        foreach (var size in new[] { 0.1, 0.5, 1.0, 1.7 })
        foreach (var resizable in new[] { true, false })
        {
            var b = from.Bounds;
            var left = b.Left + b.Width * x / 4;
            var top = b.Top + b.Height * y / 4;
            var rect = new ScreenRect(left, top, left + (int)(b.Width * size), top + (int)(b.Height * size));
            var window = Window("w", rect) with { ScreenId = from.Id, Resizable = resizable, Border = Border125 };
            var placed = Place(window, [from], [to]);
            var seen = Seen(placed);

            tried++;
            if (!WindowPlacer.IsReachable(seen, to)) unreachable++;
            if (from != to && resizable && !seen.FitsInside(to.WorkArea)) off++;
        }

        Eq($"every one of {tried} has its title bar within reach", 0, unreachable);
        Eq("every resizable one moved to another monitor is wholly on it", 0, off);
    }

    // ---- workspace coordinates ----

    private static void WorkspaceChecks()
    {
        Section("Windows' other coordinates");

        // A bar 38 pixels high across the top of the first monitor, as Islet's own is.
        ScreenInfo[] screens =
        [
            Info(new(0, 0, 1920, 1080), new(0, 38, 1920, 1020)),
            Info(new(1920, 0, 4480, 1440), new(1920, 0, 4480, 1392)),
        ];

        var onFirst = new ScreenRect(100, 100, 900, 700);
        Eq("a bar at the top shifts a normal position", new ScreenRect(100, 62, 900, 662), Desktop.ToWorkspace(onFirst, screens, false));
        Eq("and it shifts back", onFirst, Desktop.FromWorkspace(Desktop.ToWorkspace(onFirst, screens, false), screens, false));
        Eq("not on a monitor without the bar", new ScreenRect(2000, 100, 2900, 700),
            Desktop.ToWorkspace(new(2000, 100, 2900, 700), screens, false));
        Eq("and not for a tool window", onFirst, Desktop.ToWorkspace(onFirst, screens, true));
        Eq("a rectangle on no monitor belongs to the nearest", screens[1].Bounds,
            Desktop.Holding(new(5000, 100, 5500, 600), screens)!.Bounds);
        Eq("no monitors, no shift", onFirst, Desktop.ToWorkspace(onFirst, [], false));
    }

    // ---- whole layouts ----

    private static void RestoreChecks()
    {
        Section("Saving, moving and restoring");

        var desktop = Desktop3();
        var layout = Arranger.Capture(desktop, "id", "Work", DateTime.UtcNow);
        Eq("every window is saved", 3, layout.Windows.Count);
        Check("no title is in what is saved", !layout.ToString().Contains("secret", StringComparison.OrdinalIgnoreCase) &&
            !new LayoutStore { Layouts = [layout] }.ToJson().Contains("secret", StringComparison.OrdinalIgnoreCase));

        var was = desktop.Open.ToDictionary(w => w.Title, w => w.Facts.Bounds);
        desktop.Drag("secret plan", 300, 200);
        desktop.Drag("secret budget", -100, 50);
        desktop.Foreground = 42;

        var report = Restore(desktop, layout);
        Check("everything is back where it was", desktop.Open.All(w => w.Facts.Bounds == was[w.Title]));
        Check("and it says so", report.IsComplete && report.Describe() == "3 windows are in their places.");
        Check("the front-most is first in the stack", desktop.Stacked.SequenceEqual(desktop.Open.Select(w => w.Handle)));
        Eq("the keyboard stays where it was", 42, (int)desktop.Foreground);

        desktop.Open.RemoveAll(w => w.Title == "secret plan");
        report = Restore(desktop, layout);
        Check("a closed window is named", !report.IsComplete && !report.HasFailures &&
            report.Describe() == "2 windows are in their places. Not open: word.");

        desktop.Open.Clear();
        Eq("none of them open", "None of the windows in this layout are open.", Restore(desktop, layout).Describe());

        // Undocked: the outside monitor's window comes in, and goes out again after.
        desktop = Desktop3();
        layout = Arranger.Capture(desktop, "id", "Work", DateTime.UtcNow);
        var outside = desktop["secret chat"].Bounds;
        desktop.Attached = [Laptop];
        Restore(desktop, layout);
        Check("undocked, it is on the panel", Border100.Scaled(1.25).Inside(desktop["secret chat"].Bounds).FitsInside(Laptop.WorkArea));
        desktop.Attached = [Laptop, Desk];
        Restore(desktop, layout);
        Eq("docked again, it is back to the pixel", outside, desktop["secret chat"].Bounds);

        desktop.Refusals["secret chat"] = MoveResult.NeedsAdministrator;
        report = Restore(desktop, layout);
        Check("one it may not move is named, with the reason", report.HasFailures &&
            report.Describe().Contains("move chat, because it is running as administrator", StringComparison.Ordinal));
        Check("and is not brought forward", !desktop.Stacked.Contains(desktop.Open.Single(w => w.Title == "secret chat").Handle));

        layout = Layout([Laptop], Window("a", new(0, 0, 100, 100)) with { Shown = ShownAs.Minimised, OpensMaximised = true });
        desktop = new FakeDesktop { Attached = [Laptop], Open = [Open(1, "a", new(50, 50, 500, 500), "t")] };
        Restore(desktop, layout);
        Check("a minimised window is minimised, and still opens maximised",
            desktop["t"] is { Shown: ShownAs.Minimised, OpensMaximised: true } && desktop.Stacked.Count == 0);
    }

    private static void StartingChecks()
    {
        Section("Starting what is missing");

        var layout = Layout([Laptop],
            Window("here", new(0, 0, 500, 500)), Window("here", new(600, 0, 1100, 500)),
            Window("away", new(0, 500, 500, 1000)), Window("away", new(600, 500, 1100, 1000)),
            Window("removed", new(700, 500, 900, 1000)));

        FakeDesktop New()
        {
            var d = new FakeDesktop { Attached = [Laptop], Open = [Open(1, "here", new(5, 5, 505, 505), "x")] };
            d.Installed[PathOf("away")] = Open(9, "away", new(77, 77, 577, 577), "new");
            return d;
        }

        var desktop = New();
        Restore(desktop, layout);
        Eq("nothing is started unless asked", 0, desktop.Started.Count);

        desktop = New();
        var report = Restore(desktop, layout, start: true);
        Check("each missing program is started once, and an open one never",
            desktop.Started.SequenceEqual([PathOf("away"), PathOf("removed")]));
        Eq("its window is put in place", new ScreenRect(0, 500, 500, 1000), desktop["new"].Bounds);
        Check("one that would not start is named",
            report.Describe().Contains("Could not start removed.", StringComparison.Ordinal));

        Check("a program on this machine may be started", Desktop.MayStart(@"C:\Program Files\App\app.exe"));
        foreach (var path in new[] { @"\\server\share\app.exe", "app.exe", @"C:\a.bat", @"C:\a.lnk", "", @"C:app.exe", "https://a/b.exe" })
            Check($"'{path}' may not", !Desktop.MayStart(path));
    }

    private static void ReportChecks()
    {
        Section("Saying what happened");

        string Say(params WindowOutcome[] windows) => new RestoreReport(windows, [], []).Describe();

        Eq("one", "1 window is in its place.", Say(new WindowOutcome("a", MoveResult.Moved)));
        Eq("already there counts", "2 windows are in their places.", Say(new("a", MoveResult.Moved), new("a", MoveResult.AlreadyThere)));
        Eq("several that need administrator",
            "No windows were put back. Windows does not let Islet move A and B, because they are running as administrator.",
            Say(new("A", MoveResult.NeedsAdministrator), new("B", MoveResult.NeedsAdministrator), new("A", MoveResult.NeedsAdministrator)));
        Eq("one that is stuck", "1 window is in its place. B is not responding, so it was left alone.",
            Say(new("A", MoveResult.Moved), new("B", MoveResult.NotResponding)));
        Eq("a long list is cut short", "a, b, c, d, e and 2 more", RestoreReport.List(["a", "b", "c", "d", "e", "f", "g"]));

        Check("a plain success needs no notification", LayoutsModule.IsPlainSuccess(Say(new("a", MoveResult.Moved), new("b", MoveResult.Moved))));
        Check("a partial one does", !LayoutsModule.IsPlainSuccess(new RestoreReport([new("a", MoveResult.Moved)], ["b"], []).Describe()));
    }

    // ---- following the monitors ----

    private static void MemoryChecks()
    {
        Section("Following the monitors");

        var t0 = new DateTime(2026, 3, 2, 9, 0, 0, DateTimeKind.Utc);
        DateTime At(double seconds) => t0.AddSeconds(seconds);

        List<SavedScreen> attached = [Laptop, Desk];
        List<SavedLayout> sets = [];
        var memory = new MonitorMemory(sets, () => attached);

        SavedLayout Now(string program) => Layout([.. attached], Window(program, new(0, 0, 100, 100)));

        memory.Start(At(0));
        Eq("nothing at once", MemoryAction.Nothing, memory.Tick(At(1)).Action);
        Eq("then it records", MemoryAction.Record, memory.Tick(At(5)).Action);
        memory.Captured(Now("docked"), At(5));
        Eq("one set is remembered", 1, sets.Count);
        Eq("and with nothing happening there is no timer", null, memory.NextDue);

        memory.WindowsMoved(At(10));
        memory.WindowsMoved(At(14));
        Eq("moving windows on and on does not put recording off", At(15), memory.NextDue);
        memory.Tick(At(15));
        memory.Captured(Now("docked"), At(15));

        // Undocked. A burst of changes, with Windows moving windows in the middle of it.
        memory.DisplaysChanged(At(20));
        attached = [Laptop];
        memory.WindowsMoved(At(20.1));
        memory.DisplaysChanged(At(20.6));
        memory.DisplaysChanged(At(21.5));
        Eq("a burst is waited out", MemoryAction.Nothing, memory.Tick(At(22)).Action);
        memory.Captured(Now("heap"), At(22.5));
        Check("what is seen during one is not filed", sets.Count == 1 && sets[0].Windows[0].AppName == "docked");
        Eq("a set never seen before moves nothing", MemoryAction.Nothing, memory.Tick(At(23.5)).Action);
        Check("and is recorded in its turn", !memory.IsChanging && memory.NextDue == At(28.5));
        memory.Tick(At(28.5));
        memory.Captured(Now("undocked"), At(28.5));
        Eq("now there are two", 2, sets.Count);

        // Docked again.
        memory.DisplaysChanged(At(40));
        attached = [Laptop, Desk];
        memory.DisplaysChanged(At(40.4));
        var step = memory.Tick(At(42.4));
        Check("docked again, that set's windows go back",
            step.Action == MemoryAction.PutBack && step.Layout!.Windows[0].AppName == "docked");
        memory.WindowsMoved(At(42.5));
        Eq("the putting back is not itself recorded half way", null, memory.NextDue);
        memory.PutBackDone(At(43));
        Eq("and recording starts again after it", At(48), memory.NextDue);

        // The change arrives before the announcement of it.
        attached = [Laptop];
        Eq("a change nobody announced is noticed", MemoryAction.Nothing, memory.Tick(At(48)).Action);
        Check("and treated as one", memory.IsChanging && memory.NextDue == At(50));
        Eq("so the right set goes back", "undocked", memory.Tick(At(50)).Layout?.Windows[0].AppName);

        // It changes again while windows are being put back.
        memory.DisplaysChanged(At(50.5));
        memory.PutBackDone(At(51));
        Check("a change during a restore is not forgotten", memory.IsChanging && memory.NextDue == At(52.5));
        attached = [];
        Eq("every screen off is not a set of monitors", MemoryAction.Nothing, memory.Tick(At(52.5)).Action);
        Eq("so it looks again", At(54.5), memory.NextDue);
        attached = [Laptop];
        Eq("and carries on when one is back", MemoryAction.PutBack, memory.Tick(At(54.5)).Action);
        memory.PutBackDone(At(55));

        // A game changes the resolution and changes it back.
        attached = [Laptop with { Bounds = new(0, 0, 1280, 720) }];
        memory.DisplaysChanged(At(60));
        Eq("only a new resolution moves nothing", MemoryAction.Nothing, memory.Tick(At(62)).Action);
        attached = [Laptop];
        memory.DisplaysChanged(At(70));
        Eq("the old one coming back does", "undocked", memory.Tick(At(72)).Layout?.Windows[0].AppName);
        memory.PutBackDone(At(73));

        // Docked at a different resolution from last time.
        attached = [Laptop, Desk with { Bounds = new(1920, 0, 3840, 1080) }];
        memory.DisplaysChanged(At(80));
        Eq("known monitors at a new resolution are recognised", "docked", memory.Tick(At(82)).Layout?.Windows[0].AppName);
        memory.PutBackDone(At(83));

        memory.Locked();
        attached = [Laptop];
        memory.DisplaysChanged(At(90));
        Eq("locked, there is no timer", null, memory.NextDue);
        Eq("and nothing is done", MemoryAction.Nothing, memory.Tick(At(99)).Action);
        memory.Unlocked(At(100));
        Eq("unlocked, it is caught up with", MemoryAction.PutBack, memory.Tick(At(102)).Action);
        memory.PutBackDone(At(103));

        memory.Tick(At(108));
        memory.Captured(Now("x") with { Windows = [] }, At(108));
        Check("no windows at all does not replace a remembered set", sets.All(s => s.Windows.Count > 0));

        for (var i = 0; i < 20; i++)
        {
            attached = [Screen($"m#{i}#z", 0, 0, 1000 + i, 1000, 1.0)];
            memory.DisplaysChanged(At(200 + i * 10));
            memory.Tick(At(202 + i * 10));
            memory.Tick(At(207 + i * 10));
            memory.Captured(Now("n" + i), At(207 + i * 10));
        }

        Check("only so many sets are kept, newest first",
            sets.Count == LayoutStore.MostMonitorSets && sets[0].Windows[0].AppName == "n19");
        Check("a set is the same whichever order Windows lists it in",
            MonitorMemory.KeyOf([Laptop, Desk]) == MonitorMemory.KeyOf([Desk, Laptop]));
        Check("and a task bar is not a monitor",
            MonitorMemory.KeyOf([Laptop]) == MonitorMemory.KeyOf([Laptop with { WorkArea = Laptop.Bounds }]));
    }

    // ---- the file ----

    private static void StoreChecks()
    {
        Section("The file");

        Check("it is not in the real data folder",
            LayoutStore.FilePath.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase));

        var fresh = LayoutStore.Load();
        Check("both options start off", !fresh.StartMissing && !fresh.FollowMonitors);

        var layout = Arranger.Capture(Desktop3(), "abc", "Work", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Check("it saves", new LayoutStore { Layouts = [layout], FollowMonitors = true }.Save());
        var back = LayoutStore.Load();
        Check("and comes back the same", back.FollowMonitors && back.Layouts.Count == 1 &&
            back.Layouts[0].Windows.SequenceEqual(layout.Windows) &&
            back.Layouts[0].Screens.SequenceEqual(layout.Screens) &&
            back.Layouts[0] with { Windows = [], Screens = [] } == layout with { Windows = [], Screens = [] });

        File.WriteAllText(LayoutStore.FilePath, "{ \"layouts\": [ {");
        var broken = LayoutStore.Load();
        Check("a broken file gives an empty list", broken.WasUnreadable && broken.Layouts.Count == 0);
        broken.Save();
        Check("and is put aside rather than overwritten", File.Exists(LayoutStore.FilePath + ".unreadable"));

        var nulls = LayoutStore.Parse(
            """{"layouts":[null,{"name":null,"windows":[null,{"program":null}],"screens":null},{"id":"a","name":"A"},{"id":"a","name":"B"}],"monitorSets":null}""");
        Check("nulls in a hand-edited file are survived", nulls.Layouts.Count == 3 && nulls.MonitorSets.Count == 0 &&
            nulls.Layouts[0].Windows is [{ Program: "" }] && nulls.Layouts[0].Name == "Layout");
        Eq("and two layouts cannot share an id", 3, nulls.Layouts.Select(l => l.Id).Distinct().Count());
        Check("a window from such a file matches nothing",
            WindowMatcher.Match(nulls.Layouts[0], [Open(1, "a", new(0, 0, 9, 9), "t")]).Count == 0);

        Eq("a name is one trimmed line", "My desk", LayoutStore.CleanName("  My \r\n desk "));
        Eq("and not endless", LayoutStore.LongestName, LayoutStore.CleanName(new string('x', 500)).Length);
        File.Delete(LayoutStore.FilePath);
    }

    // ---- the module ----

    private static void ModuleChecks()
    {
        Section("Save, restore, rename, delete and undo");

        var desktop = Desktop3();
        var module = ModuleOn(desktop);
        Check("it is off until asked for", !module.EnabledByDefault);

        Eq("saving says so", "Saved 3 windows as Work.", module.SaveAsync(" Work ").Result);
        var id = module.Layouts.Single().Id;
        Check("the list describes it", module.Layouts[0].Detail.StartsWith("3 windows on 2 monitors, saved ", StringComparison.Ordinal));

        var was = desktop["secret plan"].Bounds;
        desktop.Drag("secret plan", 250, 100);
        var dragged = desktop["secret plan"].Bounds;
        Eq("restoring says so", "3 windows are in their places.", module.RestoreAsync(id).Result);
        Eq("and does it", was, desktop["secret plan"].Bounds);
        Eq("undo is on offer", "Undo restoring Work", module.UndoText);
        Eq("and puts them back again", "Back to how it was. 3 windows are in their places.", module.UndoAsync().Result);
        Eq("where they had been", dragged, desktop["secret plan"].Bounds);
        Eq("once", null, module.UndoText);

        Eq("the same name replaces, whatever its case", "Replaced Work with 3 windows.", module.SaveAsync("work").Result);
        Check("keeping its id", module.Layouts.Single().Id == id);
        module.RestoreAsync(id).Wait();
        Eq("with the new positions", dragged, desktop["secret plan"].Bounds);

        Eq("a name with nothing in it is refused", "Give the layout a name first.", module.SaveAsync("  ").Result);
        module.SaveAsync("Home").Wait();
        Eq("a name in use is refused", "There is already a layout called Home.", module.Rename(id, "HOME"));
        Eq("renaming", "Work is now called Office.", module.Rename(id, "Office"));
        Eq("undone", "Office is called Work again.", module.UndoAsync().Result);
        Eq("changing only the case is a rename", "Work is now called WORK.", module.Rename(id, "WORK"));

        Eq("deleting", "Deleted WORK.", module.Delete(id));
        Eq("leaves the other", "Home", module.Layouts.Single().Name);
        Eq("undone", "WORK is back.", module.UndoAsync().Result);
        Check("in its old place", module.Layouts[0].Id == id);
        Check("and on disk", LayoutStore.Load().Layouts.Count == 2);
        Eq("deleting what is gone", "That layout is no longer there.", module.Delete("nope"));

        desktop.Open.Clear();
        Eq("an empty desktop is not saved", "There are no open windows to save.", module.SaveAsync("Empty").Result);

        module.Delete(id);
        module.Delete(module.Layouts[0].Id);
        Eq("nothing saved, nothing restored", "No layouts have been saved yet.", module.RestoreLastAsync().Result);
    }

    private static void ShortcutChecks()
    {
        Section("Shortcuts");

        var module = ModuleOn(Desktop3());
        List<ShortcutBinding> Mine() => [.. ShortcutRegistry.Shared.Bindings.Where(b => b.Action.Id.StartsWith("layouts.", StringComparison.Ordinal))];

        module.SaveAsync("Work").Wait();
        Eq("none while it is off", 0, Mine().Count);
        module.Start();
        Eq("three and one per layout while it is on", 4, Mine().Count);
        Check("not one has a key", Mine().All(b => b.Current.IsEmpty));

        var id = module.Layouts[0].Id;
        module.Rename(id, "Desk");
        Check("a rename reaches the list", Mine().Any(b => b.Action.Name == "Restore Desk") && Mine().Count == 4);
        module.Delete(id);
        Eq("a deletion too", 3, Mine().Count);
        module.UndoAsync().Wait();
        Eq("and its undoing", 4, Mine().Count);
        module.Stop();
        Eq("all given back when it stops", 0, Mine().Count);

        // As a restored backup would: the file changes while the module is off.
        new LayoutStore { Layouts = [Layout([Laptop]) with { Id = "fromfile", Name = "From a backup" }] }.Save();
        module.Start();
        Eq("a file replaced while it was off is read again", "From a backup", module.Layouts.Single().Name);
        module.Stop();
        module.Delete("fromfile");
    }

    // ---- the page ----

    /// <summary>
    /// The settings page, built and laid out without a window, and asked what a screen
    /// reader would be told about everything on it that can take the keyboard.
    /// </summary>
    private static void PageChecks()
    {
        Section("The settings page");

        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var file in new[] { "Theme.Dark.xaml", "Theme.xaml" })
        {
            using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, file));
            Application.Current.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
        }

        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        var desktop = Desktop3();
        var module = ModuleOn(desktop);
        var view = (LayoutsSettingsView)module.CreateSettingsView();
        Lay(view);

        Check("it says when there are none", ByName<TextBlock>(view, "NoneYet").Visibility == Visibility.Visible);

        ByName<TextBox>(view, "NewName").Text = "Work";
        Click(ByName<Button>(view, "SaveButton"));
        Pump(() => module.Layouts.Count == 1);
        ByName<TextBox>(view, "NewName").Text = "Home";
        Click(ByName<Button>(view, "SaveButton"));
        Pump(() => module.Layouts.Count == 2);
        Lay(view);

        Eq("it says what happened", "Saved 3 windows as Home.", ByName<TextBlock>(view, "Status").Text);
        Eq("and offers the way back", "Undo saving Home", (string)ByName<Button>(view, "UndoButton").Content);
        CheckNames(view, "the list");

        desktop.Drag("secret plan", 100, 100);
        var before = desktop.Moves;
        Click(Named(view, "Restore Work"));
        Pump(() => module.UndoText == "Undo restoring Work");
        Check("Restore restores", desktop.Moves > before);

        Click(Named(view, "Rename Work"));
        Lay(view);
        CheckNames(view, "a row being renamed");
        var box = All(view).OfType<TextBox>().Single(b => NameOf(b) == "New name for Work");
        box.Text = "Home";
        Click(Named(view, "Save the new name for Work"));
        Lay(view);
        Check("a name in use is left there to correct",
            All(view).OfType<TextBox>().Any(b => b.Text == "Home" && NameOf(b) == "New name for Work"));
        All(view).OfType<TextBox>().Single(b => NameOf(b) == "New name for Work").Text = "Office";
        Click(Named(view, "Save the new name for Work"));
        Lay(view);
        Check("renaming renames", module.Layouts[0].Name == "Office");

        Click(Named(view, "Delete Office"));
        Pump(() => module.Layouts.Count == 1 && ByName<TextBlock>(view, "Status").Text == "Deleted Office.");
        Click(ByName<Button>(view, "UndoButton"));
        Pump(() => module.Layouts.Count == 2);
        Check("deleting can be undone from the page", module.Layouts[0].Name == "Office");

        foreach (var layout in module.Layouts) module.Delete(layout.Id);

        SetsOnThePage();
    }

    private static void CheckNames(FrameworkElement view, string where)
    {
        var controls = All(view).OfType<Control>().Where(c => c.IsVisibleIn(view) && c is Button or TextBox or CheckBox or ComboBox).ToList();
        var names = controls.Select(NameOf).ToList();

        Check($"{where}: every control can be reached with Tab", controls.Count > 5 && controls.All(c => c.IsTabStop && c.Focusable));
        Eq($"{where}: every control has a name", "",
            string.Join(", ", controls.Where(c => NameOf(c).Length == 0).Select(c => c.GetType().Name + " " + c.Name)));
        Eq($"{where}: and no two have the same one", names.Count, names.Distinct().Count());
    }

    private static bool IsVisibleIn(this Control control, FrameworkElement root)
    {
        for (DependencyObject? at = control; at is not null && at != root; at = VisualTreeHelper.GetParent(at))
        {
            if (at is UIElement { Visibility: not Visibility.Visible }) return false;
        }

        return true;
    }

    private static string NameOf(Control control) =>
        UIElementAutomationPeer.CreatePeerForElement(control).GetName();

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static Button Named(DependencyObject root, string name) =>
        All(root).OfType<Button>().Single(b => NameOf(b) == name);

    private static T ByName<T>(FrameworkElement view, string name) => (T)view.FindName(name);

    private static void Lay(FrameworkElement view)
    {
        view.Measure(new Size(760, double.PositiveInfinity));
        view.Arrange(new Rect(view.DesiredSize));
        view.UpdateLayout();
    }

    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var below in All(child)) yield return below;
        }
    }

    /// <summary>Runs the dispatcher until something is so, and then until it is idle.</summary>
    private static void Pump(Func<bool> until)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        do
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (until()) break;
            Thread.Sleep(5);
        }
        while (DateTime.UtcNow < deadline);

        for (var i = 0; i < 5; i++)
        {
            Thread.Sleep(2);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
    }

    // ---- making things ----

    private static FakeDesktop Desktop3() => new()
    {
        Attached = [Laptop, Desk],
        Open =
        [
            Open(1, "word", new(-8, 0, 968, 1028), "secret plan"),
            Open(2, "excel", new(300, 200, 1100, 800), "secret budget"),
            Open(3, "chat", new(1913, 0, 3207, 1399), "secret chat") is var chat
                ? chat with { Facts = chat.Facts with { ScreenId = Desk.Id, Border = Border100 } }
                : null!,
        ],
    };

    private static SavedScreen Screen(
        string id, int left, int top, int width, int height, double scale, bool primary = false, int bar = 0) =>
        new(id, new(left, top, left + width, top + height), new(left, top, left + width, top + height - bar), scale, primary);

    private static ScreenInfo Info(ScreenRect bounds, ScreenRect work) => new()
    {
        Id = "x", DeviceName = "x", Number = 1, Bounds = bounds, WorkArea = work, IsPrimary = false, Scale = 1,
    };

    private static string PathOf(string program) => $@"C:\Apps\{program}\{program}.exe";

    private static SavedWindow Window(string program, ScreenRect bounds, string? title = null, int handle = 0) => new()
    {
        Program = PathOf(program),
        AppName = program,
        Kind = "Window",
        Bounds = bounds,
        Border = Border125,
        ScreenId = Laptop.Id,
        Mark = TitleMark.Of(title, "salt"),
        Identity = handle == 0 ? default : new WindowIdentity(handle, 100, 1),
    };

    private static OpenWindow Open(int handle, string program, ScreenRect bounds, string title, long started = 1) => new()
    {
        Handle = handle,
        Title = title,
        Facts = Window(program, bounds) with { Identity = new WindowIdentity(handle, 100, started) },
    };

    private static SavedLayout Layout(IReadOnlyList<SavedScreen> screens, params SavedWindow[] windows) =>
        new() { Id = "id", Name = "name", Salt = "salt", Screens = screens, Windows = windows };

    private static IReadOnlyList<WindowMatch> Match(SavedLayout layout, params OpenWindow[] open) =>
        WindowMatcher.Match(layout, open);

    private static RestoreReport Restore(FakeDesktop desktop, SavedLayout layout, bool start = false) =>
        Arranger.RestoreAsync(desktop, layout, bringForward: true, start, TimeSpan.FromMilliseconds(1), looks: 3).Result;

    private static Placement Place(ScreenRect bounds, SavedScreen from, SavedScreen[] to, SavedScreen[]? saved = null) =>
        Place(Window("w", bounds) with { ScreenId = from.Id, Border = from.Scale > 1 ? Border125 : Border100 }, saved ?? [from], to);

    private static Placement Place(SavedWindow window, SavedScreen[] saved, SavedScreen[] to) =>
        WindowPlacer.Place(window, saved, to, WindowPlacer.MapScreens(saved, to))!.Value;

    private static ScreenRect Seen(Placement p) => p.Border.Inside(p.Bounds);

    private static bool IsOn(Placement p) => Seen(p).FitsInside(p.Screen.WorkArea);

    private static ScreenRect Shift(ScreenRect r, int x, int y) => new(r.Left + x, r.Top + y, r.Right + x, r.Bottom + y);

    // ---- counting ----

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) _passed++;
        else _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}");
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        var ok = EqualityComparer<T>.Default.Equals(expected, actual);
        Check(ok ? what : $"{what}: expected {expected}, got {actual}", ok);
    }
}
