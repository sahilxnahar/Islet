// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Desk.Tests;

/// <summary>
/// Headless checks for the Desk module. Safe to run while Islet is live: nothing in here
/// opens a window, moves the pointer, or reads the real settings.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        CornerMapChecks();
        CornerTrackerChecks();
        FullScreenChecks();
        RuleChecks();
        TopRuleChecks();
        NoteChecks();
        ShortcutChecks();
        OptionsChecks();
        PageChecks();

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok)
    {
        if (ok) _passed++;
        else _failed++;

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}");
    }

    // ---- which corners count ----

    private static void CornerMapChecks()
    {
        Console.WriteLine("Which corners count");

        var laptop = new ScreenRect(0, 0, 1920, 1080);
        var one = CornerMap.Of([laptop]);
        Check("one screen has four", one.Count == 4);
        Check("the last pixel, not the one past it",
            one.Contains(new CornerPoint(ScreenCorner.BottomRight, 1919, 1079)));

        var right = new ScreenRect(1920, 0, 3840, 1080);
        var pair = CornerMap.Of([laptop, right]);
        Check("two screens side by side have four between them, not eight", pair.Count == 4);
        Check("none of them where the pointer slides across",
            pair.All(p => p.X is 0 or 3839));

        var taller = new ScreenRect(1920, -400, 4480, 1040);
        var uneven = CornerMap.Of([laptop, taller]);
        Check("a taller neighbour hides the corner it runs past",
            !uneven.Any(p => p is { Corner: ScreenCorner.TopRight, X: 1919 }));
        Check("and leaves the one it stops short of",
            !uneven.Any(p => p is { X: 1919, Y: 1079 }) == taller.Contains(1920, 1079));
        Check("its own far corners count",
            uneven.Contains(new CornerPoint(ScreenCorner.TopRight, 4479, -400)));

        var above = new ScreenRect(0, -1080, 1920, 0);
        Check("stacked screens lose the two corners between them", CornerMap.Of([laptop, above]).Count == 4);
        Check("a mirrored screen is not a second set of corners", CornerMap.Of([laptop, laptop]).Count == 4);
        Check("no screens, no corners", CornerMap.Of([]).Count == 0);
    }

    // ---- when a push becomes an action ----

    private static readonly CornerPoint Corner = new(ScreenCorner.TopLeft, 0, 0);

    private static PointerState At(long now, int x = 0, int y = 0, bool button = false,
        CornerKey held = CornerKey.None, bool fullScreen = false) => new(now, x, y, button, held, fullScreen);

    private static CornerSetting Set(CornerAction action = CornerAction.TaskView, int dwell = 250, CornerKey key = CornerKey.None) =>
        new() { Action = action, DwellMs = dwell, Key = key };

    /// <summary>Looks as often as it is told to, and counts how often anything ran.</summary>
    private static (int Runs, long FirstAt, int Looks) Drive(CornerTracker tracker, CornerSetting setting,
        Func<long, PointerState> world, long from, long until)
    {
        var step = tracker.Arrive(Corner, setting, world(from));
        var now = from;
        var runs = 0;
        var looks = 1;
        long first = -1;

        while (true)
        {
            if (step.Run != CornerAction.Nothing)
            {
                if (runs++ == 0) first = now - from;
            }

            if (step.LookAgainIn is not { } wait || now + wait > until) return (runs, first, looks);
            now += wait;
            looks++;
            step = tracker.Look(world(now));
        }
    }

    private static void CornerTrackerChecks()
    {
        Console.WriteLine("When a push becomes an action");

        var held = Drive(new CornerTracker(), Set(), now => At(now), 1000, 20_000);
        Check("a pointer that stays runs it once", held.Runs == 1);
        Check("after the dwell and not much later", held.FirstAt is >= 250 and <= 250 + CornerTracker.DwellingEvery);
        Check("and a pointer left there is looked at about once a second", held.Looks < 55);

        Check("a dwell of nought runs at once",
            Drive(new CornerTracker(), Set(dwell: 0), now => At(now), 0, 100).FirstAt == 0);

        var passing = Drive(new CornerTracker(), Set(), now => At(now, x: now > 200 ? 60 : 0), 0, 5000);
        Check("leaving before the dwell is up runs nothing", passing.Runs == 0);
        Check("and stops the looking", passing.Looks < 10);

        Check("a hand that drifts a few pixels is still there",
            Drive(new CornerTracker(), Set(), now => At(now, x: (int)(now / 30 % 9), y: 5), 0, 2000).Runs == 1);

        var again = new CornerTracker();
        Drive(again, Set(), now => At(now), 0, 1000);
        Check("leaving is noticed", again.Look(At(1200, 300, 300)).LookAgainIn is null && !again.IsActive);
        Check("and coming back runs it again", Drive(again, Set(), now => At(now), 2000, 3000).Runs == 1);

        Console.WriteLine("Mouse buttons and drags");
        Check("arriving with a button down runs nothing, even once it is let go",
            Drive(new CornerTracker(), Set(), now => At(now, button: now < 100), 0, 5000).Runs == 0);
        Check("clicking what is underneath cancels it",
            Drive(new CornerTracker(), Set(dwell: 500), now => At(now, button: now is > 100 and < 200), 0, 5000).Runs == 0);

        var dropped = new CornerTracker();
        dropped.DragEnded(990);
        Check("a drag dropped in the corner runs nothing", Drive(dropped, Set(), now => At(now), 1000, 5000).Runs == 0);

        var late = new CornerTracker();
        late.Arrive(Corner, Set(), At(1000));
        late.DragEnded(1005);
        var after = Enumerable.Range(1, 40).Count(i => late.Look(At(1000 + i * 30)).Run != CornerAction.Nothing);
        Check("nor when Windows mentions the drag second", after == 0);

        var earlier = new CornerTracker();
        earlier.DragEnded(0);
        Check("a drag that finished a while ago is forgotten", Drive(earlier, Set(), now => At(now), 1000, 5000).Runs == 1);
        Check("a tracker that never heard of a drag works from the first millisecond",
            Drive(new CornerTracker(), Set(), now => At(now), 0, 5000).Runs == 1);

        Console.WriteLine("Keys");
        Check("without its key it does nothing",
            Drive(new CornerTracker(), Set(key: CornerKey.Ctrl), now => At(now), 0, 9000).Runs == 0);
        Check("with it, it runs",
            Drive(new CornerTracker(), Set(key: CornerKey.Ctrl), now => At(now, held: CornerKey.Ctrl), 0, 9000).Runs == 1);
        var pressedLate = Drive(new CornerTracker(), Set(key: CornerKey.Shift),
            now => At(now, held: now >= 900 ? CornerKey.Shift : CornerKey.None), 0, 9000);
        Check("the key can come second, and the dwell is timed from it", pressedLate is { Runs: 1, FirstAt: >= 1100 and < 1250 });
        Check("but not once the pointer has been left there",
            Drive(new CornerTracker(), Set(key: CornerKey.Shift), now => At(now, held: now > 4000 ? CornerKey.Shift : CornerKey.None), 0, 9000).Runs == 0);
        Check("a different key does not count",
            Drive(new CornerTracker(), Set(key: CornerKey.Ctrl), now => At(now, held: CornerKey.Alt), 0, 9000).Runs == 0);
        Check("nor does the right one with another",
            Drive(new CornerTracker(), Set(key: CornerKey.Ctrl), now => At(now, held: CornerKey.Several), 0, 9000).Runs == 0);
        Check("a corner that wants no key ignores a push made with one",
            Drive(new CornerTracker(), Set(), now => At(now, held: CornerKey.Ctrl), 0, 9000).Runs == 0);

        Console.WriteLine("Full screen, nothing chosen, and the display");
        Check("a full-screen program in front stops it",
            Drive(new CornerTracker(), Set(), now => At(now, fullScreen: true), 0, 9000).Runs == 0);
        Check("and leaving full screen with the pointer still there does not set it off",
            Drive(new CornerTracker(), Set(), now => At(now, fullScreen: now < 3000), 0, 9000).Runs == 0);
        Check("a corner set to nothing does nothing",
            Drive(new CornerTracker(), Set(CornerAction.Nothing), now => At(now), 0, 9000).Runs == 0);
        var display = Drive(new CornerTracker(), Set(CornerAction.DisplayOff, dwell: 0), now => At(now, x: now < 600 ? (int)(now / 30 % 2) : 0), 0, 9000);
        Check("the display waits for the pointer to go still", display is { Runs: 1, FirstAt: >= 1000 and < 1200 });
    }

    private static void FullScreenChecks()
    {
        Console.WriteLine("What counts as full screen");

        const uint caption = 0x00C00000, maximised = 0x01000000, visible = 0x10000000;
        var screen = new ScreenRect(0, 0, 1920, 1080);

        Check("a borderless window the size of the screen", FullScreen.Is(screen, screen, visible, "Game"));
        Check("one that hangs over the edges", FullScreen.Is(new ScreenRect(-2, -2, 1922, 1082), screen, visible, "Game"));
        Check("not a maximised window under a taskbar that hides itself",
            !FullScreen.Is(new ScreenRect(-8, -8, 1928, 1088), screen, visible | caption | maximised, "Notepad"));
        Check("not one that leaves the taskbar showing",
            !FullScreen.Is(new ScreenRect(0, 0, 1920, 1032), screen, visible, "Notepad"));
        Check("a browser that kept its maximised style but dropped its title bar",
            FullScreen.Is(screen, screen, visible | maximised, "Chrome_WidgetWin_1"));
        Check("not the desktop", !FullScreen.Is(screen, screen, visible, "WorkerW"));
        Check("not Task View", !FullScreen.Is(screen, screen, visible, "XamlExplorerHostIslandWindow"));
        Check("only the screen it is on",
            !FullScreen.Is(new ScreenRect(0, 0, 1920, 1080), new ScreenRect(0, 0, 2560, 1440), visible, "Game"));
    }

    // ---- which windows may be hidden ----

    private static void RuleChecks()
    {
        Console.WriteLine("Which windows may be hidden");

        var ordinary = new WindowFacts { Exists = true, Visible = true, ClassName = "Notepad", Responding = true };

        Check("an ordinary one may", WindowRules.Refuse(ordinary) is null);
        Check("nothing in front", WindowRules.Refuse(default) is not null);
        Check("not one that is already hidden", WindowRules.Refuse(ordinary with { Visible = false }) is not null);
        Check("not one of Islet's", Says(ordinary with { Ours = true }, "Islet"));
        Check("not one with more rights than Islet", Says(ordinary with { OutOfReach = true }, "administrator"));
        Check("not one that has stopped answering", Says(ordinary with { Responding = false }, "not responding"));
        Check("not a dialog", Says(ordinary with { HasOwner = true }, "belongs to another"));
        Check("not one waiting for its dialog", Says(ordinary with { Disabled = true }, "dialog"));
        Check("not a tool window", WindowRules.Refuse(ordinary with { ToolWindow = true }) is not null);
        Check("not the taskbar", Says(ordinary with { ClassName = "Shell_TrayWnd", OfTheShell = true }, "Windows itself"));
        Check("not the desktop", Says(ordinary with { ClassName = "Progman", OfTheShell = true }, "Windows itself"));
        Check("not Start, which is not in the shell's process",
            Says(ordinary with { ClassName = "Windows.UI.Core.CoreWindow" }, "Windows itself"));
        Check("nor anything else the shell draws", Says(ordinary with { ClassName = "Something new", OfTheShell = true }, "Windows itself"));
        Check("but a folder may, although the shell owns it",
            WindowRules.Refuse(ordinary with { ClassName = "CabinetWClass", OfTheShell = true }) is null);

        static bool Says(WindowFacts window, string word) =>
            WindowRules.Refuse(window)?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static void TopRuleChecks()
    {
        Console.WriteLine("Which windows may be kept on top");

        var ordinary = new WindowFacts { Exists = true, Visible = true, ClassName = "Notepad", Responding = true };

        Check("an ordinary one may", WindowRules.RefuseOnTop(ordinary) is null);
        Check("a small tool window may", WindowRules.RefuseOnTop(ordinary with { ToolWindow = true }) is null);
        Check("one waiting for its dialog may", WindowRules.RefuseOnTop(ordinary with { Disabled = true }) is null);
        Check("a folder may", WindowRules.RefuseOnTop(ordinary with { ClassName = "CabinetWClass", OfTheShell = true }) is null);
        Check("nothing in front", WindowRules.RefuseOnTop(default) is not null);
        Check("not one of Islet's", Says(ordinary with { Ours = true }, "Islet"));
        Check("not one with more rights than Islet", Says(ordinary with { OutOfReach = true }, "administrator"));
        Check("not one that has stopped answering", Says(ordinary with { Responding = false }, "not responding"));
        Check("not a dialog without its window", Says(ordinary with { HasOwner = true }, "main window"));
        Check("not the taskbar", Says(ordinary with { ClassName = "Shell_TrayWnd", OfTheShell = true }, "Windows itself"));
        Check("not one that is there by its own choice", Says(ordinary with { OnTop = true }, "already"));
        Check("which is no reason not to hide it", WindowRules.Refuse(ordinary with { OnTop = true }) is null);

        static bool Says(WindowFacts window, string word) =>
            WindowRules.RefuseOnTop(window)?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static void NoteChecks()
    {
        Console.WriteLine("Finding the same window again");

        var hidden = new HiddenWindow(0x5063A, 4242, 133_700_000_000, "Notepad");
        Check("the same one", hidden.IsStill(hidden with { }));
        Check("not one that is gone", !hidden.IsStill(null));
        Check("not a new window that was given its handle", !hidden.IsStill(hidden with { ClassName = "Chrome_WidgetWin_1" }));
        Check("not a new program that was given its number", !hidden.IsStill(hidden with { ProcessStarted = 133_800_000_000 }));
        Check("not another program", !hidden.IsStill(hidden with { ProcessId = 17 }));

        var console = hidden with { ClassName = "ConsoleWindowClass" };
        Check("a console is the same one whatever is running in it", console.IsStill(console with { ProcessId = 17, ProcessStarted = 1 }));

        var path = Path.Combine(Log.Directory, "checks", "hidden.json");
        var note = new HiddenNote(path);
        Check("no note, nothing hidden", note.Read().Count == 0);
        Check("clearing a note that was never written is not a failure", note.Write([]));
        Check("what is written is what is read", note.Write([hidden, console]) && note.Read().SequenceEqual([hidden, console]));
        Check("no window's title is in it", !File.ReadAllText(path).Contains("Title", StringComparison.OrdinalIgnoreCase));
        Check("nothing hidden, no note", note.Write([]) && !File.Exists(path));

        File.WriteAllText(path, "[{\"Handle\":1");
        Check("half a note is no note, and not a crash", note.Read().Count == 0);
        Check("nor is one with holes in it", HiddenNote.Parse("[null, {\"Handle\":5}]").Count == 0);
        note.Write([]);

        Check("a short title is left alone", TrayWindows.TipFor("Notes") == "Notes (hidden)");
        Check("a long one is cut to what Windows allows and still says it is hidden",
            TrayWindows.TipFor(new string('a', 300)) is { Length: 127 } tip && tip.EndsWith("… (hidden)", StringComparison.Ordinal));
        Check("one that just fits is not cut", TrayWindows.TipFor(new string('a', 118)).Length == 127);
    }

    private static void ShortcutChecks()
    {
        Console.WriteLine("The shortcut");

        var key = DeskModule.DefaultHideShortcut;
        Check("reads the way the page says it", key.ToString() == "Ctrl+Alt+Shift+M");
        Check("takes nothing well known", ShadowedShortcuts.Describe(key) is null);
        var top = DeskModule.DefaultTopShortcut;
        Check("the one for keeping on top does too", top.ToString() == "Ctrl+Alt+Shift+T");
        Check("and takes nothing well known, nor the other one", ShadowedShortcuts.Describe(top) is null && top != key);
        Check("switched off, keeping on top says so and does nothing", new DeskModule().ToggleOnTop() is { Length: > 0 });
        Check("switched off, hiding says so and does nothing", new DeskModule().HideWindow() is { Length: > 0 });
    }

    private static void OptionsChecks()
    {
        Console.WriteLine("Settings");

        var fresh = new DeskOptions();
        Check("everything starts switched off",
            !fresh.HotCorners && !fresh.HideToTray && !fresh.KeepOnTop && Enum.GetValues<ScreenCorner>().All(c => fresh.For(c).Action == CornerAction.Nothing));

        Check("a settings file from before there was an edge gets one", DeskOptions.Parse("{ \"KeepOnTop\": true }") is { KeepOnTop: true, KeepOnTopEdge: true });

        fresh.HotCorners = true;
        fresh.BottomLeft = Set(CornerAction.Lock, 500, CornerKey.Alt);
        var back = DeskOptions.Parse(fresh.ToJson());
        Check("a corner survives being saved",
            back is { HotCorners: true, BottomLeft: { Action: CornerAction.Lock, DwellMs: 500, Key: CornerKey.Alt } });
        Check("actions are written by name", fresh.ToJson().Contains("\"Lock\"", StringComparison.Ordinal));
        Check("each corner reads its own setting",
            back.For(ScreenCorner.BottomLeft) == back.BottomLeft && back.For(ScreenCorner.TopRight) == back.TopRight);

        var edited = DeskOptions.Parse("""{ "TopLeft": null, "TopRight": { "Action": 99, "DwellMs": 999999, "Key": "Several" } }""");
        Check("a hand-edited file cannot produce a corner that breaks",
            edited.TopLeft is not null && edited.TopRight is { Action: CornerAction.Nothing, DwellMs: CornerSetting.MaxDwell, Key: CornerKey.None });
        Check("an empty object is the defaults", !DeskOptions.Parse("{}").HotCorners);
        Check("the file is in the folder every other setting is in",
            DeskOptions.FilePath.StartsWith(Log.Directory, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Built and walked, never shown.</summary>
    private static void PageChecks()
    {
        Console.WriteLine("The settings page");

        var page = (DependencyObject)new DeskModule().CreateSettingsView();
        var controls = Controls(page).ToList();
        var names = controls.Select(c => UIElementAutomationPeer.CreatePeerForElement(c)?.GetName() ?? "").ToList();

        var switches = WindowsVersion.IsWin11 ? 4 : 3;
        Check("has a switch for each feature and three lists for each corner",
            controls.OfType<CheckBox>().Count() == switches && controls.OfType<ComboBox>().Count() == 12);
        Check("every control has a name a screen reader can say", names.TrueForAll(n => n.Trim().Length > 0));
        Check("and no two have the same one", names.Distinct(StringComparer.Ordinal).Count() == names.Count);
        Check("every control can be reached with Tab", controls.TrueForAll(c => c is { Focusable: true, IsTabStop: true }));
        Check("every feature's switch starts off", controls.OfType<CheckBox>().Where(c => c.IsEnabled).All(c => c.IsChecked == false));

        static System.Collections.Generic.IEnumerable<Control> Controls(DependencyObject from)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
            {
                if (child is ComboBox or CheckBox or Button) yield return (Control)child;
                else foreach (var deeper in Controls(child)) yield return deeper;
            }
        }
    }
}
