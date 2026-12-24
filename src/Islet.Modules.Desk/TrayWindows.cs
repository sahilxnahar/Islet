// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// Hides somebody's window and keeps an icon in the tray that brings it back.
///
/// The one thing that must never happen is a window that does not come back, because a
/// hidden window is running, holding unsaved work, and in no list Windows shows. So:
///
///   What is about to be hidden is written to disk first. If that fails, nothing is hidden.
///   The icon goes up before the window goes away. If that fails, nothing is hidden.
///   Switching off, and Islet closing, bring everything back and check that it came.
///   Whatever did not come stays in the note, and the next start tries again.
///
/// Everything here is on the thread that made it, which in Islet is the UI thread.
/// </summary>
internal sealed class TrayWindows : IDisposable
{
    private const uint IconMessage = 0x8001;
    private const uint EventDestroy = 0x8001;
    private const uint EventShow = 0x8002;

    /// <summary>How long a window has to appear or disappear when somebody is waiting for it.</summary>
    private const int Patience = 250;

    /// <summary>How long the last goodbye waits, for all of them together.</summary>
    private const int LastPatience = 1500;

    private sealed class Item
    {
        internal required uint Id { get; init; }
        internal required string Title { get; init; }

        /// <summary>The window, and then any floating palettes of its own that were hidden with it.</summary>
        internal required List<HiddenWindow> Windows { get; init; }
        internal IntPtr Watch { get; set; }
        internal IntPtr Main => Windows[0].Hwnd;
    }

    private readonly HiddenNote _note;
    private readonly List<Item> _items = [];
    private readonly NativeMethods.WinEventProc _onEvent;
    private readonly uint _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");

    private BareWindow? _window;
    private DispatcherTimer? _noticeEnds;
    private uint _nextId = 1;

    /// <summary>
    /// Windows an earlier run hid that still have not come back, because their programs
    /// were not responding when they were asked to. Carried along so that writing the note
    /// for a new window does not forget them.
    /// </summary>
    private List<HiddenWindow> _older;

    internal TrayWindows(HiddenNote note)
    {
        _note = note;
        _older = [.. note.Read().Where(IsHidden)];
        _onEvent = OnEvent;
    }

    /// <summary>Raised when the list changes, for the settings page.</summary>
    internal event EventHandler? Changed;

    /// <summary>The window the icons report to. For the harness, which asks Windows whether they are there.</summary>
    internal IntPtr IconOwner => _window?.Handle ?? IntPtr.Zero;

    /// <summary>What is hidden, newest last.</summary>
    internal IReadOnlyList<(uint Id, string Title)> Hidden => [.. _items.Select(i => (i.Id, i.Title))];

    /// <summary>
    /// Hides a window. Returns null if it is hidden, and otherwise why it is not, in a
    /// sentence for whoever asked.
    /// </summary>
    internal string? Hide(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) hwnd = NativeMethods.GetAncestor(hwnd, 2);

        if (WindowRules.Refuse(WindowReader.Facts(hwnd)) is { } reason) return reason;

        List<HiddenWindow> windows = [];
        foreach (var each in new[] { hwnd }.Concat(PalettesOf(hwnd)))
        {
            if (WindowReader.Identify(each) is { ProcessStarted: not 0 } known) windows.Add(known);
            else if (each == hwnd) return "Windows would not say which program that window belongs to.";
        }

        var item = new Item { Id = _nextId++, Title = NameOf(hwnd), Windows = windows };

        _items.Add(item);
        if (!WriteNote())
        {
            _items.Remove(item);
            return "Islet could not record it first, so it was left alone.";
        }

        if (!AddIcon(item))
        {
            Drop(item);
            return "The tray did not take an icon for it, so it was left alone.";
        }

        // Only the thread that owns the window is listened to, and only while it is hidden.
        const uint outOfContext = 0;
        var thread = NativeMethods.GetWindowThreadProcessId(hwnd, out var process);
        item.Watch = NativeMethods.SetWinEventHook(EventDestroy, EventShow, IntPtr.Zero, _onEvent, process, thread, outOfContext);

        foreach (var window in windows) NativeMethods.ShowWindowAsync(window.Hwnd, NativeMethods.SwHide);

        if (!Until(() => !NativeMethods.IsWindowVisible(hwnd), Patience))
        {
            // It may still act on the request later, so ask for the opposite as well.
            foreach (var window in windows) NativeMethods.ShowWindowAsync(window.Hwnd, NativeMethods.SwShowNa);
            Drop(item);
            return "That window would not be hidden.";
        }

        Log.Write($"desk: hid a {windows[0].ClassName} window, {_items.Count} hidden now");
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <summary>Brings one back and gives it the keyboard.</summary>
    internal bool Show(uint id)
    {
        if (_items.Find(i => i.Id == id) is not { } item) return false;

        Ask(item.Windows);

        if (!Until(() => !StillHidden(item), Patience))
        {
            // Busy, not lost: the request is waiting for it. The icon and the note stay.
            Notify("Not back yet", $"{item.Title} is not responding. It will appear when it does.");
            return false;
        }

        Drop(item);
        NativeMethods.SetForegroundWindow(item.Main);
        Log.Write($"desk: brought a window back, {_items.Count} still hidden");
        return true;
    }

    internal bool ShowLast() => _items.Count > 0 && Show(_items[^1].Id);

    /// <summary>
    /// Brings everything back, and does not take a window's word for it. True if there is
    /// nothing left hidden.
    /// </summary>
    internal bool ShowAll()
    {
        foreach (var item in _items) Ask(item.Windows);
        Ask(_older);
        Until(() => !_items.Exists(StillHidden) && !_older.Exists(IsHidden), LastPatience);

        foreach (var item in _items.Where(i => !StillHidden(i)).ToList()) Drop(item);
        WriteNote();
        return _items.Count == 0 && _older.Count == 0;
    }

    /// <summary>
    /// Called once at start-up, whether or not the feature is on: a window hidden by a copy
    /// of Islet that was killed has to come back even if the settings have changed since.
    /// </summary>
    internal static void Recover(HiddenNote note)
    {
        var left = note.Read();
        if (left.Count == 0) return;

        Ask(left);
        Until(() => !left.Any(IsHidden), LastPatience);

        var still = left.Where(IsHidden).ToList();
        note.Write(still);
        Log.Write($"desk: Islet did not shut down cleanly; {left.Count - still.Count} hidden window(s) dealt with, {still.Count} still to come back");
    }

    public void Dispose()
    {
        if (!ShowAll()) Log.Write($"desk: {_items.Count + _older.Count} window(s) did not come back in time; the next start tries again");

        // Not Drop: what is left here has to stay in the note.
        foreach (var item in _items)
        {
            RemoveIcon(item.Id);
            if (item.Watch != IntPtr.Zero) NativeMethods.UnhookWinEvent(item.Watch);
        }

        _items.Clear();
        EndNotice();
        _window?.Dispose();
        _window = null;
    }

    // ---- the windows ----

    private static void Ask(IEnumerable<HiddenWindow> windows)
    {
        // The main window last, so that its palettes do not end up over it out of order.
        foreach (var window in windows.Reverse())
        {
            if (IsHidden(window)) NativeMethods.ShowWindowAsync(window.Hwnd, NativeMethods.SwShowNa);
        }
    }

    /// <summary>The same window as was hidden, still there, and still not on screen.</summary>
    private static bool IsHidden(HiddenWindow window) =>
        window.IsStill(WindowReader.Identify(window.Hwnd)) &&
        !NativeMethods.IsWindowVisible(window.Hwnd);

    private static bool StillHidden(Item item) => item.Windows.Exists(IsHidden);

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

    /// <summary>Windows on screen that belong to this one and would be left floating without it.</summary>
    private static List<IntPtr> PalettesOf(IntPtr main)
    {
        const uint ownerOf = 4;
        var found = new List<IntPtr>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (NativeMethods.IsWindowVisible(hwnd) && NativeMethods.GetWindow(hwnd, ownerOf) == main) found.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        return found;
    }

    private void OnEvent(IntPtr hook, uint what, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (idObject != 0 || idChild != 0 || what is not (EventDestroy or EventShow)) return;

            // The program closed it, or put it back itself. Either way the icon is now wrong.
            // A window being destroyed can still be there to look at when this arrives, so
            // only the other event is worth checking.
            if (_items.Find(i => i.Main == hwnd) is not { } item) return;
            if (what == EventShow && IsHidden(item.Windows[0])) return;

            Ask(item.Windows);
            Drop(item);
        }
        catch (Exception ex)
        {
            Log.Write($"desk: could not follow a hidden window ({ex.GetType().Name})");
        }
    }

    /// <summary>Forgets one that is no longer hidden.</summary>
    private void Drop(Item item)
    {
        if (item.Watch != IntPtr.Zero) NativeMethods.UnhookWinEvent(item.Watch);
        RemoveIcon(item.Id);
        _items.Remove(item);
        WriteNote();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool WriteNote()
    {
        _older = _older.FindAll(IsHidden);
        return _note.Write([.. _older, .. _items.SelectMany(i => i.Windows)]);
    }

    private static string NameOf(IntPtr hwnd)
    {
        var title = NativeMethods.TitleOf(hwnd).Trim();
        return title.Length == 0 ? "A window with no title" : title;
    }

    // ---- the icons ----

    /// <summary>What the icon says, and what a screen reader says for it. Windows allows 127 characters.</summary>
    internal static string TipFor(string title)
    {
        const string after = " (hidden)";
        const int room = 127;
        return (title.Length + after.Length <= room ? title : title[..(room - after.Length - 1)] + "…") + after;
    }

    private bool AddIcon(Item item)
    {
        var data = Data(item.Id);
        data.Flags = NativeMethods.NifMessage | NativeMethods.NifIcon | NativeMethods.NifTip | NativeMethods.NifShowTip;
        data.CallbackMessage = IconMessage;
        data.Icon = WindowReader.IconOf(item.Main);
        data.Tip = TipFor(item.Title);

        if (!NativeMethods.ShellNotifyIcon(NativeMethods.NimAdd, ref data)) return false;

        // Version 4 is what makes Enter and the menu key arrive as well as the mouse.
        data.Version = 4;
        NativeMethods.ShellNotifyIcon(NativeMethods.NimSetVersion, ref data);
        return true;
    }

    private void RemoveIcon(uint id)
    {
        if (_window is null) return;
        var data = Data(id);
        NativeMethods.ShellNotifyIcon(NativeMethods.NimDelete, ref data);
    }

    private NativeMethods.NotifyIconData Data(uint id)
    {
        // A real window that is never shown, not a message-only one: Explorer announces that
        // it has restarted to top-level windows only, and every icon is lost when it does.
        _window ??= new BareWindow(NativeMethods.WsExToolWindow, NativeMethods.WsPopup, 0, 0, 0, 0, OnMessage);

        return new NativeMethods.NotifyIconData
        {
            Size = Marshal.SizeOf<NativeMethods.NotifyIconData>(),
            Window = _window.Handle,
            Id = id,
            Tip = "",
            Info = "",
            InfoTitle = "",
        };
    }

    private IntPtr? OnMessage(uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == _taskbarCreated)
        {
            foreach (var item in _items) AddIcon(item);
            return IntPtr.Zero;
        }

        if (message != IconMessage) return null;

        var what = (int)(lParam.ToInt64() & 0xFFFF);
        var id = (uint)((lParam.ToInt64() >> 16) & 0xFFFF);

        if (what is NativeMethods.NinSelect or NativeMethods.NinKeySelect) Show(id);
        else if (what == NativeMethods.WmContextMenu) Menu(id, (short)(wParam.ToInt64() & 0xFFFF), (short)((wParam.ToInt64() >> 16) & 0xFFFF));

        return IntPtr.Zero;
    }

    private void Menu(uint id, int x, int y)
    {
        if (_window is null || !_items.Exists(i => i.Id == id)) return;

        const uint returnChoice = 0x0100, rightButton = 0x0002;
        const int one = 1, all = 2;

        var menu = NativeMethods.CreatePopupMenu();
        try
        {
            NativeMethods.AppendMenu(menu, 0, one, "&Bring it back");
            if (_items.Count > 1) NativeMethods.AppendMenu(menu, 0, all, "Bring &all hidden windows back");

            // A menu closes when its window loses the keyboard, so its window has to have it.
            NativeMethods.SetForegroundWindow(_window.Handle);
            var choice = NativeMethods.TrackPopupMenuEx(menu, returnChoice | rightButton, x, y, _window.Handle, IntPtr.Zero);

            if (choice == one) Show(id);
            else if (choice == all) ShowAll();
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    // ---- saying why not ----

    /// <summary>
    /// A notification, from an icon that is there only as long as it is. Islet has one icon
    /// of its own and this module cannot reach it.
    /// </summary>
    internal void Notify(string title, string text)
    {
        const uint noticeId = 0xFFFF;
        EndNotice();

        var data = Data(noticeId);
        data.Flags = NativeMethods.NifIcon | NativeMethods.NifTip | NativeMethods.NifInfo;
        data.Icon = NativeMethods.LoadIcon(NativeMethods.GetModuleHandle(IntPtr.Zero), 32512);
        if (data.Icon == IntPtr.Zero) data.Icon = NativeMethods.LoadIcon(IntPtr.Zero, 32512);
        data.Tip = "Islet";
        data.InfoTitle = title;
        data.Info = text.Length < 256 ? text : text[..255];
        if (!NativeMethods.ShellNotifyIcon(NativeMethods.NimAdd, ref data)) return;

        _noticeEnds = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _noticeEnds.Tick += (_, _) => EndNotice();
        _noticeEnds.Start();
    }

    private void EndNotice()
    {
        if (_noticeEnds is null) return;
        _noticeEnds.Stop();
        _noticeEnds = null;
        RemoveIcon(0xFFFF);
    }
}
