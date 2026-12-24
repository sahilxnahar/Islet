// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// Keeps somebody's window above the others until they say otherwise.
///
/// Windows does the keeping: a window has a flag for it, and once that is set there is
/// nothing here to run. What this looks after is taking the flag off again. Only windows
/// it set the flag on are ever let go, because plenty of programs set it on their own, and
/// the ones it did set are written down, so that a killed copy of Islet does not leave a
/// window stuck in front with nothing on it to say why.
///
/// Everything here is on the thread that made it, which in Islet is the UI thread.
/// </summary>
internal sealed class TopWindows : IDisposable
{
    /// <summary>Islet's own blue, as Windows wants it: blue, green, red.</summary>
    internal const int EdgeColour = 0x00FCD37D;

    /// <summary>Whatever Windows would have drawn.</summary>
    private const int NoEdge = -1;

    private const int BorderColour = 34;

    private const uint Quietly = NativeMethods.SwpNoMove | NativeMethods.SwpNoSize |
                                 NativeMethods.SwpNoActivate | NativeMethods.SwpAsync;

    private const int Patience = 250;

    private sealed record Item(HiddenWindow Window, string Title);

    private readonly HiddenNote _note;
    private readonly List<Item> _items = [];
    private bool _edge;

    internal TopWindows(HiddenNote note, bool edge)
    {
        _note = note;
        _edge = edge;
    }

    /// <summary>Raised when the list changes, for the settings page.</summary>
    internal event EventHandler? Changed;

    /// <summary>What is being kept on top, newest last.</summary>
    internal IReadOnlyList<(long Id, string Title)> OnTop
    {
        get
        {
            Forget();
            return [.. _items.Select(i => (i.Window.Handle, i.Title))];
        }
    }

    /// <summary>Whether the windows kept on top get a coloured edge.</summary>
    internal bool Edge
    {
        get => _edge;
        set
        {
            if (_edge == value) return;
            _edge = value;
            Forget();
            foreach (var item in _items) Paint(item.Window, value);
        }
    }

    /// <summary>
    /// Keeps a window on top, or lets it go if it is already being kept. Null if that was
    /// done, and otherwise why it was not, in a sentence for whoever asked.
    /// </summary>
    internal string? Toggle(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) hwnd = NativeMethods.GetAncestor(hwnd, 2);
        Forget();

        if (_items.Find(i => i.Window.Hwnd == hwnd) is { } kept)
            return LetGo(kept.Window.Handle) ? null : "That program is not responding. Try again when it does.";

        if (WindowRules.RefuseOnTop(WindowReader.Facts(hwnd)) is { } reason) return reason;
        if (WindowReader.Identify(hwnd) is not { ProcessStarted: not 0 } known)
            return "Windows would not say which program that window belongs to.";

        var item = new Item(known, WindowReader.NameOf(hwnd));

        // Written down first. Unlike a hidden window nothing is lost without it, so a disk
        // that is full does not stop somebody.
        _items.Add(item);
        WriteNote();

        NativeMethods.SetWindowPos(hwnd, NativeMethods.HwndTopmost, 0, 0, 0, 0, Quietly);
        if (!Until(() => IsOnTop(hwnd), Patience))
        {
            // It may still act on the request later, so ask for the opposite as well.
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HwndNotTopmost, 0, 0, 0, 0, Quietly);
            _items.Remove(item);
            WriteNote();
            return "That window would not stay on top.";
        }

        if (_edge) Paint(known, true);
        Log.Write($"desk: keeping a {known.ClassName} window on top, {_items.Count} now");
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <summary>Lets one go. True if it is an ordinary window again, or is not there any more.</summary>
    internal bool LetGo(long id)
    {
        if (_items.Find(i => i.Window.Handle == id) is not { } item) return true;

        Release(item.Window);
        if (!Until(() => !IsKept(item.Window), Patience)) return false;

        _items.Remove(item);
        WriteNote();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Lets them all go. True if there is nothing left on top.</summary>
    internal bool LetAllGo()
    {
        foreach (var item in _items) Release(item.Window);
        Until(() => !_items.Exists(i => IsKept(i.Window)), Patience);

        _items.RemoveAll(i => !IsKept(i.Window));
        WriteNote();
        Changed?.Invoke(this, EventArgs.Empty);
        return _items.Count == 0;
    }

    /// <summary>
    /// Called once at start-up whatever is switched on: lets go of anything a killed copy
    /// of Islet was keeping on top.
    /// </summary>
    internal static void Recover(HiddenNote note)
    {
        var left = note.Read();
        if (left.Count == 0) return;

        foreach (var window in left) Release(window);
        Until(() => !left.Any(IsKept), Patience);

        var still = left.Where(IsKept).ToList();
        note.Write(still);
        Log.Write($"desk: Islet did not shut down cleanly; {left.Count - still.Count} window(s) let go from on top, {still.Count} still there");
    }

    /// <summary>What did not let go in time stays in the note, and the next start asks again.</summary>
    public void Dispose()
    {
        LetAllGo();
        _items.Clear();
    }

    // ---- one window ----

    private static bool IsOnTop(IntPtr hwnd) =>
        ((uint)NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle) & NativeMethods.WsExTopmost) != 0;

    private static bool IsStillThere(HiddenWindow window) => window.IsStill(WindowReader.Identify(window.Hwnd));

    private static bool IsKept(HiddenWindow window) => IsStillThere(window) && IsOnTop(window.Hwnd);

    private static void Release(HiddenWindow window)
    {
        // A handle that names some other window by now is not this one's to change.
        if (!IsStillThere(window)) return;
        Paint(window, false);
        if (IsOnTop(window.Hwnd))
            NativeMethods.SetWindowPos(window.Hwnd, NativeMethods.HwndNotTopmost, 0, 0, 0, 0, Quietly);
    }

    /// <summary>Windows 10 has no such thing as an edge colour, and says so by refusing.</summary>
    private static void Paint(HiddenWindow window, bool on)
    {
        if (!WindowsVersion.IsWin11) return;
        var colour = on ? EdgeColour : NoEdge;
        _ = NativeMethods.DwmSetWindowAttribute(window.Hwnd, BorderColour, ref colour, sizeof(int));
    }

    /// <summary>
    /// Drops the ones that were closed, or that their own program has put back among the
    /// others. Done when somebody asks, so that nothing has to listen for it meanwhile.
    /// </summary>
    private void Forget()
    {
        var gone = _items.FindAll(i => !IsKept(i.Window));
        if (gone.Count == 0) return;

        foreach (var item in gone)
        {
            if (IsStillThere(item.Window)) Paint(item.Window, false);
            _items.Remove(item);
        }

        WriteNote();
    }

    private void WriteNote() => _note.Write([.. _items.Select(i => i.Window)]);

    private static bool Until(Func<bool> done, int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.ElapsedMilliseconds >= milliseconds) return false;
            Thread.Sleep(5);
        }

        return true;
    }
}