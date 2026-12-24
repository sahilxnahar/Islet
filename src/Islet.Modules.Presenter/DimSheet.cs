// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>What there is to know about a window, to decide whether it is the one in use.</summary>
internal readonly record struct WindowFacts(string Class, bool IsVisible, bool IsMinimised, int ExStyle, IntPtr Owner);

/// <summary>Which window is in use, given the one Windows says is in front.</summary>
internal static class InUse
{
    /// <summary>Come and go over everything. Whoever opens the Start menu is still using their window.</summary>
    private static readonly HashSet<string> Passing = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame", "ForegroundStaging", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow", "#32768",
    };

    // Not translated: what Windows calls these inside.
    private static readonly HashSet<string> Desktop = new(StringComparer.Ordinal) { "Progman", "WorkerW" };

    /// <summary>
    /// The window the sheet goes behind, zero for none, in which case nothing is dimmed, and null
    /// to leave it where it is.
    /// </summary>
    internal static IntPtr? BehindWhich(IntPtr front, Func<IntPtr, WindowFacts> about)
    {
        // Nobody has it for a moment, between two windows.
        if (front == IntPtr.Zero) return null;

        var facts = about(front);
        if (Desktop.Contains(facts.Class)) return IntPtr.Zero;
        if (Passing.Contains(facts.Class) || IsOurs(facts)) return null;
        if (!facts.IsVisible || facts.IsMinimised) return IntPtr.Zero;

        // A question asked by a window is part of it: the sheet goes behind both. The owner of
        // a WPF window is often a hidden one, which has a place in the order all the same.
        var lowest = front;
        var next = facts.Owner;
        for (var step = 0; next != IntPtr.Zero && step < 16; step++)
        {
            var owner = about(next);
            if (owner.IsVisible && !owner.IsMinimised) lowest = next;
            next = owner.Owner;
        }

        return lowest;
    }

    /// <summary>Tools that float, ours among them. They are in front only while somebody uses one.</summary>
    private static bool IsOurs(WindowFacts facts)
    {
        const int floats = NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow;
        return (facts.ExStyle & floats) == floats;
    }
}

/// <summary>
/// A black, see-through sheet right behind the window in use and in front of all the others.
///
/// Not a sheet over everything with a hole in it, which would have to chase the window as it is
/// dragged, always a moment late, and would cover its menus and tooltips. Behind it there is
/// nothing to follow: Windows keeps the order, and it moves only when another window comes to
/// the front. What is always on top stays bright, the taskbar too, so the way to another window
/// can be seen.
///
/// Clicks go through it. It has nothing to do with the sheet of the Display module, which is on
/// top of everything and whose own business that is: the two add up, and the window in use never
/// gets darker because of this one.
/// </summary>
internal sealed class DimSheet : IDisposable
{
    /// <summary>What is under it can still be found.</summary>
    internal const double Darkest = 0.8;

    private const uint Foreground = 0x0003;
    private const uint MinimiseEnd = 0x0017;

    private readonly PlainWindow _sheet;

    /// <summary>Held in a field: Windows keeps only the pointer.</summary>
    private readonly NativeMethods.WinEventProc _onEvent;
    private readonly IntPtr _hook;
    private readonly DispatcherTimer _again;
    private bool _disposed;

    internal DimSheet(ScreenRect everything, double amount)
    {
        _sheet = new PlainWindow(Tr("Islet: dimmed windows"), everything, NativeMethods.WsExLayered | NativeMethods.WsExTransparent);
        SetAmount(amount);

        _onEvent = (_, what, _, thing, _, _, _) =>
        {
            if (what is not (Foreground or MinimiseEnd) || thing != 0) return;
            Look();
            _again!.Stop();
            _again.Start();
        };
        _hook = NativeMethods.SetWinEventHook(Foreground, MinimiseEnd, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_onEvent), 0, 0, 0);

        // Once more a moment later, for a window that is told it is in front before it is shown.
        _again = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
        _again.Tick += (_, _) =>
        {
            _again.Stop();
            Look();
        };
        Look();
    }

    internal IntPtr Handle => _sheet.Handle;

    /// <summary>The window it is behind, or zero while it is not shown.</summary>
    internal IntPtr Behind { get; private set; }

    internal void SetAmount(double amount) => NativeMethods.SetLayeredWindowAttributes(
        _sheet.Handle, 0, (byte)Math.Round(Math.Clamp(amount, 0, Darkest) * 255), 2);

    private void Look()
    {
        if (!_disposed && InUse.BehindWhich(NativeMethods.GetForegroundWindow(), About) is { } window) GoBehind(window);
    }

    internal void GoBehind(IntPtr window)
    {
        Behind = window;
        const uint inPlace = NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate | NativeMethods.SwpNoOwner;

        if (window != IntPtr.Zero &&
            NativeMethods.SetWindowPos(_sheet.Handle, window, 0, 0, 0, 0, inPlace | NativeMethods.SwpShow) &&
            IsBehind(window))
        {
            return;
        }

        // Rather nothing dimmed than the window in use.
        Behind = IntPtr.Zero;
        _sheet.Hide();
    }

    private bool IsBehind(IntPtr window)
    {
        const uint next = 2;
        var at = window;
        for (var step = 0; step < 2000 && at != IntPtr.Zero; step++)
        {
            at = NativeMethods.GetWindow(at, next);
            if (at == _sheet.Handle) return true;
        }

        Log.Write("presenter: the window in use would not have the sheet behind it, so nothing is dimmed");
        return false;
    }

    internal static WindowFacts About(IntPtr window)
    {
        const uint owner = 4;
        var name = new char[128];
        var length = NativeMethods.GetClassName(window, name, name.Length);
        return new WindowFacts(
            new string(name, 0, Math.Max(0, length)), NativeMethods.IsWindowVisible(window), NativeMethods.IsIconic(window),
            NativeMethods.GetWindowLong(window, NativeMethods.GwlExStyle), NativeMethods.GetWindow(window, owner));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _again.Stop();
        if (_hook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_hook);
        GC.KeepAlive(_onEvent);
        _sheet.Dispose();
    }
}
