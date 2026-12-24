// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Islet.Core;

namespace Islet.Modules.Desk.Harness;

/// <summary>Real windows, in processes this harness started, kept on top and let go.</summary>
internal static partial class TopTrial
{
    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial uint GetPixel(IntPtr dc, int x, int y);

    private static string NewNote() => Path.Combine(Log.Directory, $"top-{Guid.NewGuid():N}.json");

    private static bool OnTop(IntPtr window) =>
        ((uint)NativeMethods.GetWindowLong(window, NativeMethods.GwlExStyle) & NativeMethods.WsExTopmost) != 0;

    private static NativeMethods.Rect Place(IntPtr window)
    {
        NativeMethods.GetWindowRect(window, out var rect);
        return rect;
    }

    /// <summary>Whether Islet's blue is drawn down the left side of a window. Reads nothing else on the screen.</summary>
    private static bool HasEdge(IntPtr window)
    {
        var at = Place(window);
        var dc = GetDC(IntPtr.Zero);
        try
        {
            var y = (at.Top + at.Bottom) / 2;
            for (var x = at.Left; x < at.Left + 14; x++)
            {
                if (GetPixel(dc, x, y) == TopWindows.EdgeColour) return true;
            }

            return false;
        }
        finally
        {
            _ = ReleaseDC(IntPtr.Zero, dc);
        }
    }

    internal static int Run()
    {
        if (!Live.WaitForPause()) return 2;
        var front = NativeMethods.GetForegroundWindow();

        Console.WriteLine("Keeping a window on top");
        var path = NewNote();
        using (var under = new Victim())
        using (var over = new Victim())
        using (var top = new TopWindows(new HiddenNote(path), edge: true))
        {
            // The two are made in the same place, so the later one covers the earlier one.
            var place = Place(under.Window);
            var (x, y) = ((place.Left + place.Right) / 2, (place.Top + place.Bottom) / 2);

            Live.Check("is done, and says nothing", top.Toggle(under.Window) is null && OnTop(under.Window));
            Live.Check("it did not move or change size", Place(under.Window).Equals(place));
            Live.Check("nothing took the keyboard", NativeMethods.GetForegroundWindow() == front);
            Live.Check("it is over a window that was over it", Live.WaitUntil(() => Live.WindowAt(x, y) == under.Window, 1000));

            NativeMethods.SetWindowPos(over.Window, IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
            Live.Wait(100);
            Live.Check("and stays there when that one is brought to the front", Live.WindowAt(x, y) == under.Window);
            Live.Check("its edge is coloured", !WindowsVersion.IsWin11 || Live.WaitUntil(() => HasEdge(under.Window), 1500));

            top.Edge = false;
            Live.Check("until that is switched off", !WindowsVersion.IsWin11 || Live.WaitUntil(() => !HasEdge(under.Window), 1500));
            top.Edge = true;
            Live.Check("and again when it is switched on", !WindowsVersion.IsWin11 || Live.WaitUntil(() => HasEdge(under.Window), 1500));
            Live.Check("it is written down", new HiddenNote(path).Read().Count == 1);

            Live.Check("a second one can be kept as well", top.Toggle(over.Window) is null && top.OnTop.Count == 2);
            Live.Check("the same again lets it go", top.Toggle(over.Window) is null && !OnTop(over.Window) && OnTop(under.Window));
            Live.Check("letting go takes the edge away", top.LetGo(under.Window.ToInt64()) && !OnTop(under.Window) &&
                (!WindowsVersion.IsWin11 || Live.WaitUntil(() => !HasEdge(under.Window), 1500)));
            Live.Check("and leaves no note", !File.Exists(path) && top.OnTop.Count == 0);

            top.Toggle(under.Window);
            top.Toggle(over.Window);
            under.Kill();
            Live.Check("a window that was closed is forgotten", Live.WaitUntil(() => top.OnTop.Count == 1, 1000));
            NativeMethods.SetWindowPos(over.Window, NativeMethods.HwndNotTopmost, 0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
            Live.Check("so is one that something else put back", top.OnTop.Count == 0 && !File.Exists(path));
        }

        Console.WriteLine("Windows it leaves alone");
        using (var top = new TopWindows(new HiddenNote(NewNote()), edge: true))
        using (var own = new BareWindow(0, 0x00CF0000, 200, 200, 200, 120, (_, _, _) => null))
        using (var dialog = new Victim("dialog"))
        using (var already = new Victim())
        {
            NativeMethods.ShowWindow(own.Handle, NativeMethods.SwShowNoActivate);
            Live.Check("its own", top.Toggle(own.Handle) is not null && !OnTop(own.Handle));
            Live.Check("a dialog", top.Toggle(dialog.Window) is not null && !OnTop(dialog.Window));
            Live.Check("the shell", top.Toggle(NativeMethods.GetShellWindow()) is not null);
            Live.Check("and nothing at all", top.Toggle(IntPtr.Zero) is not null);

            NativeMethods.SetWindowPos(already.Window, NativeMethods.HwndTopmost, 0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
            Live.Check("one that is on top by its own choice, which is not taken from it",
                top.Toggle(already.Window) is not null && top.LetAllGo() && OnTop(already.Window));
        }

        Console.WriteLine("A window with a palette of its own");
        using (var victim = new Victim("palette"))
        using (var top = new TopWindows(new HiddenNote(NewNote()), edge: true))
        {
            var palette = Live.OwnedBy(victim.Window);
            Live.Check("the palette is not left underneath", top.Toggle(victim.Window) is null && Live.WaitUntil(() => OnTop(palette), 1000));
            Live.Check("and goes back with it", top.LetAllGo() && Live.WaitUntil(() => !OnTop(palette), 1000));
        }

        Busy();
        Killed();
        Module();
        Live.SetForegroundWindow(front);
        return Live.Finish();
    }

    private static void Busy()
    {
        Console.WriteLine("A program that stops answering");
        var path = NewNote();
        using var stuck = new Victim();
        var top = new TopWindows(new HiddenNote(path), edge: true);
        top.Toggle(stuck.Window);

        stuck.Tell("hang 2500");
        Live.Wait(300);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        top.Dispose();
        Live.Check($"does not hold Islet up as it closes ({clock.ElapsedMilliseconds} ms)", clock.ElapsedMilliseconds < 1000);
        Live.Check("and is let go when it answers again", Live.WaitUntil(() => !OnTop(stuck.Window), 5000));
        TopWindows.Recover(new HiddenNote(path));
        Live.Check("the next start clears the note", !File.Exists(path));
    }

    /// <summary>What the process that is going to be killed does.</summary>
    internal static int KeepAndWait(string note, string window)
    {
        var top = new TopWindows(new HiddenNote(note), edge: true);
        Console.WriteLine(top.Toggle(IntPtr.Parse(window, CultureInfo.InvariantCulture)) ?? "kept");
        Live.Wait(60_000);
        return 0;
    }

    private static void Killed()
    {
        Console.WriteLine("The process that kept it there is killed");
        var path = NewNote();
        using var victim = new Victim();
        using (var islet = Victim.Start($"keep-and-wait \"{path}\" {victim.Window.ToInt64()}"))
        {
            Live.Check("it is kept on top by it", islet.StandardOutput.ReadLine() == "kept" && OnTop(victim.Window));
            islet.Kill();
            islet.WaitForExit();
        }

        Thread.Sleep(200);
        Live.Check("it is dead, and the window is still on top", OnTop(victim.Window));
        Live.Check("the note has no title in it", !File.ReadAllText(path).Contains("trial", StringComparison.OrdinalIgnoreCase));
        TopWindows.Recover(new HiddenNote(path));
        Live.Check("the next start lets it go", !OnTop(victim.Window) && !File.Exists(path));
        Live.Check("edge and all", !WindowsVersion.IsWin11 || Live.WaitUntil(() => !HasEdge(victim.Window), 1500));
    }

    private static void Module()
    {
        Console.WriteLine("The module, with its real shortcut");
        new DeskOptions { KeepOnTop = true }.Save();
        using var module = new DeskModule();
        module.Start();

        var bound = ShortcutRegistry.Shared.Bindings.FirstOrDefault(b => b.Action.Id == DeskModule.TopShortcutId);
        Live.Check("the shortcut is ours", bound?.IsLive == true);

        using var victim = new Victim();
        Live.ClickInto(victim.Window);

        // Clicking puts it on top to be sure of hitting it, which is not what is being tried.
        NativeMethods.SetWindowPos(victim.Window, NativeMethods.HwndNotTopmost, 0, 0, 0, 0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);

        if (NativeMethods.GetForegroundWindow() == victim.Window)
        {
            Live.Chord([0x11, 0x12, 0x10], 0x54);
            Live.Check("pressing it keeps the window in front on top", Live.WaitUntil(() => OnTop(victim.Window), 1000));
            Live.Wait(200);
            if (NativeMethods.GetForegroundWindow() == victim.Window) Live.Chord([0x11, 0x12, 0x10], 0x54);
            Live.Check("pressing it again lets it go", Live.WaitUntil(() => !OnTop(victim.Window), 1000));
        }
        else
        {
            Live.Check("pressing it (our window could not get in front, so no key was sent)", false);
        }

        module.ToggleOnTop(victim.Window);
        Live.Check("the palette offers to stop", module.Commands().Any(c => c.Id == "desk.let-windows-go"));
        module.Stop();
        Live.Check("switching it off lets it go", !OnTop(victim.Window) && !File.Exists(HiddenNote.OnTopPath));
        HotKeys.Shared.Dispose();
    }
}