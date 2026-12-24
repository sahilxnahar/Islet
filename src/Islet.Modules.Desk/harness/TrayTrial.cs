// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Islet.Core;

namespace Islet.Modules.Desk.Harness;

/// <summary>Real windows, in processes this harness started, hidden and brought back.</summary>
internal static class TrayTrial
{
    private static string NewNote() => Path.Combine(Log.Directory, $"hidden-{Guid.NewGuid():N}.json");

    private static bool Visible(IntPtr window) => NativeMethods.IsWindowVisible(window);

    private static NativeMethods.Rect Place(IntPtr window)
    {
        NativeMethods.GetWindowRect(window, out var rect);
        return rect;
    }

    internal static int Run()
    {
        if (!Live.WaitForPause()) return 2;
        var before = NativeMethods.GetForegroundWindow();

        Ordinary("plain");
        Ordinary("maximised");
        ByItself();
        Refusals();
        WithPalette();
        Module();

        Live.SetForegroundWindow(before);
        return Live.Finish();
    }

    private static void Ordinary(string kind)
    {
        Console.WriteLine($"A {kind} window");
        var path = NewNote();
        using var victim = new Victim(kind);
        using var tray = new TrayWindows(new HiddenNote(path));
        var place = Place(victim.Window);
        var style = NativeMethods.GetWindowLong(victim.Window, NativeMethods.GwlStyle);

        Live.Check("is hidden", tray.Hide(victim.Window) is null && !Visible(victim.Window));
        Live.Check("has an icon in the tray", Live.HasIcon(tray.IconOwner, tray.Hidden[0].Id));
        Live.Check("is written down", new HiddenNote(path).Read().Count == 1);

        // What Explorer sends when somebody presses Enter on the icon.
        NativeMethods.PostMessage(tray.IconOwner, 0x8001, IntPtr.Zero, (IntPtr)((tray.Hidden[0].Id << 16) | NativeMethods.NinKeySelect));
        var id = tray.Hidden[0].Id;
        Live.Check("comes back when its icon is chosen", Live.WaitUntil(() => Visible(victim.Window), 1000));
        Live.Check("exactly where and how it was",
            Place(victim.Window).Equals(place) && NativeMethods.GetWindowLong(victim.Window, NativeMethods.GwlStyle) == style);
        Live.Wait(100);
        Live.Check("leaving no icon and no note", !Live.HasIcon(tray.IconOwner, id) && !File.Exists(path) && tray.Hidden.Count == 0);
    }

    private static void ByItself()
    {
        Console.WriteLine("A window whose program changes its mind");

        foreach (var (what, act) in new (string, Action<Victim>)[]
                 {
                     ("shows itself", v => v.Tell("show")),
                     ("closes it", v => v.Tell("close")),
                     ("is ended", v => v.Kill()),
                 })
        {
            var path = NewNote();
            using var victim = new Victim();
            using var tray = new TrayWindows(new HiddenNote(path));
            tray.Hide(victim.Window);
            var id = tray.Hidden[0].Id;
            act(victim);
            Live.Check($"when the program {what}, the icon and the note go",
                Live.WaitUntil(() => tray.Hidden.Count == 0, 1500) && !Live.HasIcon(tray.IconOwner, id) && !File.Exists(path));
        }

        using var one = new Victim();
        using var kept = new TrayWindows(new HiddenNote(NewNote()));
        kept.Hide(one.Window);
        Live.RemoveIcon(kept.IconOwner, kept.Hidden[0].Id);
        NativeMethods.PostMessage(kept.IconOwner, NativeMethods.RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
        Live.Check("if Explorer restarts, the icon is put back",
            Live.WaitUntil(() => Live.HasIcon(kept.IconOwner, kept.Hidden[0].Id), 1500));
    }

    private static void Refusals()
    {
        Console.WriteLine("Windows it leaves alone");
        using var tray = new TrayWindows(new HiddenNote(NewNote()));

        using var own = new BareWindow(0, 0x00CF0000, 200, 200, 200, 120, (_, _, _) => null);
        NativeMethods.ShowWindow(own.Handle, NativeMethods.SwShowNoActivate);
        Live.Check("its own", tray.Hide(own.Handle) is not null && Visible(own.Handle));

        using var dialog = new Victim("dialog");
        Live.Check("a window that belongs to another", tray.Hide(dialog.Window) is not null && Visible(dialog.Window));

        using var tool = new Victim();
        Live.EnableWindow(tool.Window, false);
        Live.Check("one waiting for a dialog", tray.Hide(tool.Window) is not null && Visible(tool.Window));

        Live.Check("the shell", tray.Hide(NativeMethods.GetShellWindow()) is not null);
        Live.Check("and nothing at all", tray.Hide(IntPtr.Zero) is not null);

        using var plain = new Victim();
        var folder = Path.Combine(Log.Directory, "a-folder-not-a-file");
        Directory.CreateDirectory(folder);
        using var unwritable = new TrayWindows(new HiddenNote(folder));
        Live.Check("anything at all when it cannot be written down first",
            unwritable.Hide(plain.Window) is not null && Visible(plain.Window));
    }

    private static void WithPalette()
    {
        Console.WriteLine("A window with a palette of its own");
        using var victim = new Victim("palette");
        using var tray = new TrayWindows(new HiddenNote(NewNote()));
        var palette = Live.OwnedBy(victim.Window);

        Live.Check("both go", tray.Hide(victim.Window) is null && Live.WaitUntil(() => !Visible(palette) && !Visible(victim.Window), 1000));
        tray.ShowLast();
        Live.Check("and both come back", Visible(palette) && Visible(victim.Window));
    }

    private static void Module()
    {
        Console.WriteLine("The module, with its real shortcut");
        new DeskOptions { HideToTray = true }.Save();
        using var module = new DeskModule();
        module.Start();

        var bound = ShortcutRegistry.Shared.Bindings.FirstOrDefault(b => b.Action.Id == DeskModule.HideShortcutId);
        Live.Check("the shortcut is ours", bound?.IsLive == true);

        using var first = new Victim();
        using var second = new Victim();
        Live.ClickInto(first.Window);

        if (NativeMethods.GetForegroundWindow() == first.Window)
        {
            Live.Chord([0x11, 0x12, 0x10], 0x4D);
            Live.Check("pressing it hides the window in front", Live.WaitUntil(() => !Visible(first.Window), 1000));
        }
        else
        {
            Live.Check("pressing it (our window could not get in front, so no key was sent)", false);
            module.HideWindow(first.Window);
        }

        module.HideWindow(second.Window);
        Live.Check("two are hidden", module.HiddenWindowCount == 2 && !Visible(second.Window));

        module.Stop();
        Live.Check("switching it off brings both back", Visible(first.Window) && Visible(second.Window));
        Live.Check("and leaves no note", !File.Exists(HiddenNote.DefaultPath));
        HotKeys.Shared.Dispose();
    }

    // ---- programs that have stopped answering ----

    internal static int Busy()
    {
        Console.WriteLine("A program that stops answering");
        var path = NewNote();

        using var stuck = new Victim();
        using var fine = new Victim();
        var tray = new TrayWindows(new HiddenNote(path));
        tray.Hide(stuck.Window);

        // Longer than the last goodbye, so that Islet is gone before the program recovers.
        stuck.Tell("hang 7000");
        Live.Wait(300);
        var clock = Stopwatch.StartNew();
        tray.Dispose();
        Live.Check($"does not hold Islet up for long as it closes ({clock.ElapsedMilliseconds} ms)", clock.ElapsedMilliseconds < 2500);
        Live.Check("its window is not back, and the note still says so", !Visible(stuck.Window) && new HiddenNote(path).Read().Count == 1);

        using (var next = new TrayWindows(new HiddenNote(path)))
        {
            Live.Check("hiding another window does not lose track of it",
                next.Hide(fine.Window) is null && new HiddenNote(path).Read().Count == 2);
            next.ShowLast();
            Live.Check("nor does bringing that one back", new HiddenNote(path).Read().Count == 1);

            Live.Check("it comes back when its program does", Live.WaitUntil(() => Visible(stuck.Window), 9000));
        }

        Live.Check("and then there is no note", !File.Exists(path));
        return Live.Finish();
    }

    // ---- killed ----

    /// <summary>What the process that is going to be killed does.</summary>
    internal static int HideAndWait(string note, string windows)
    {
        var tray = new TrayWindows(new HiddenNote(note));
        foreach (var window in windows.Split(','))
            Console.WriteLine(tray.Hide(IntPtr.Parse(window, CultureInfo.InvariantCulture)) ?? "hidden");
        Live.Wait(60_000);
        return 0;
    }

    internal static int Killed()
    {
        Console.WriteLine("The process that hid them is killed");
        var path = NewNote();
        using var plain = new Victim();
        using var maximised = new Victim("maximised");
        var place = Place(plain.Window);
        var big = Place(maximised.Window);

        using (var islet = Victim.Start($"hide-and-wait \"{path}\" {plain.Window.ToInt64()},{maximised.Window.ToInt64()}"))
        {
            Live.Check("two windows are hidden by it",
                islet.StandardOutput.ReadLine() == "hidden" && islet.StandardOutput.ReadLine() == "hidden" &&
                !Visible(plain.Window) && !Visible(maximised.Window));
            islet.Kill();
            islet.WaitForExit();
        }

        Thread.Sleep(300);
        Live.Check("it is dead, and they are still hidden", !Visible(plain.Window) && !Visible(maximised.Window));
        Console.WriteLine($"        the note it left: {File.ReadAllText(path)}");

        var front = NativeMethods.GetForegroundWindow();
        TrayWindows.Recover(new HiddenNote(path));
        Live.Check("the next start brings both back", Visible(plain.Window) && Visible(maximised.Window));
        Live.Check("where and how they were", Place(plain.Window).Equals(place) && Place(maximised.Window).Equals(big));
        Live.Check("without taking the keyboard", NativeMethods.GetForegroundWindow() == front);
        Live.Check("and clears the note", !File.Exists(path));
        return Live.Finish();
    }

    internal static int Cost()
    {
        using var victim = new Victim();
        using var tray = new TrayWindows(new HiddenNote(NewNote()));
        tray.Hide(victim.Window);
        Live.Wait(1000);

        var process = Process.GetCurrentProcess();
        var before = process.TotalProcessorTime;
        Live.Wait(5000);
        process.Refresh();
        Console.WriteLine($"  one window hidden: {(process.TotalProcessorTime - before).TotalMilliseconds:n1} ms CPU in 5 s");
        return 0;
    }

    // ---- looking only ----

    internal static int Verdicts()
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!Visible(hwnd)) return true;
            var line = $"{NativeMethods.ClassOf(hwnd),-44} {WindowRules.Refuse(WindowReader.Facts(hwnd)) ?? "may be hidden"}";
            seen[line] = seen.GetValueOrDefault(line) + 1;
            return true;
        }, IntPtr.Zero);

        // Classes only. Titles are other people's.
        foreach (var (line, count) in seen.OrderBy(p => p.Key, StringComparer.Ordinal)) Console.WriteLine($"  {count,3} x {line}");

        Console.WriteLine($"  this process is trusted 0x{WindowReader.LevelOf((uint)Environment.ProcessId):X}");
        foreach (var name in new[] { "services", "winlogon", "csrss" })
        {
            foreach (var process in Process.GetProcessesByName(name).Take(1))
                Console.WriteLine($"  {name} is trusted {(WindowReader.LevelOf((uint)process.Id) is { } level ? $"0x{level:X}" : "(Windows will not say)")}");
        }

        return 0;
    }

    internal static int Store()
    {
        if (Process.GetProcessesByName("CalculatorApp").Length > 0)
        {
            Console.WriteLine("  Calculator is already open, and is not this harness's to touch");
            return 2;
        }

        Process.Start(new ProcessStartInfo("calculator:") { UseShellExecute = true })?.Dispose();
        var window = IntPtr.Zero;
        Live.WaitUntil(() =>
        {
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                if (Visible(hwnd) && NativeMethods.ClassOf(hwnd) == "ApplicationFrameWindow" && NativeMethods.TitleOf(hwnd) == "Calculator") window = hwnd;
                return window == IntPtr.Zero;
            }, IntPtr.Zero);
            return window != IntPtr.Zero;
        }, 6000);

        if (window == IntPtr.Zero)
        {
            Console.WriteLine("  Calculator did not open; not tried");
            return 2;
        }

        Live.Wait(800);
        using (var tray = new TrayWindows(new HiddenNote(NewNote())))
        {
            var place = Place(window);
            Live.Check("a Store app is hidden", tray.Hide(window) is null && !Visible(window));

            // Long enough for Windows to notice nobody can see it and put it to sleep.
            Live.Wait(8000);
            Live.Check("it is still running", NativeMethods.IsWindow(window) && tray.Hidden.Count == 1);
            tray.ShowLast();
            Live.Wait(500);
            Live.Check("and comes back where it was, on screen and answering",
                Visible(window) && !Live.IsCloaked(window) && Place(window).Equals(place) && !NativeMethods.IsHungAppWindow(window));
        }

        NativeMethods.PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
        return Live.Finish();
    }
}
