// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// Notices the pointer being pushed into a corner, by putting an invisible window one
/// pixel square in each corner that has something to do.
///
/// Three other ways were measured and turned down; the README has the numbers. A second
/// low-level mouse hook runs managed code on every movement of the mouse, ahead of
/// whatever is waiting for it. Raw input can only be registered once in a process, and
/// the Mouse and keyboard module already has it: registering here silently takes it away
/// from there. A timer wakes the machine ten times a second for ever. A window costs
/// nothing at all until the pointer touches it.
///
/// It lets go the moment it is touched. A window that stayed solid would swallow the
/// click on a maximised window's close button, which lives in exactly that pixel.
/// </summary>
internal sealed class HotCorners : IDisposable
{
    // One range covers every event wanted: a window coming to the front, and the four
    // ways Windows says a drag has finished.
    private const uint EventForeground = 0x0003;
    private const uint EventCaptureEnd = 0x0009;
    private const uint EventMoveSizeEnd = 0x000B;
    private const uint EventDragDropEnd = 0x000F;

    private readonly DeskOptions _options;
    private readonly Action<CornerAction> _run;
    private readonly CornerTracker _tracker = new();
    private readonly Dictionary<CornerPoint, BareWindow> _windows = [];

    // Held in a field, or the garbage collector takes it while Windows still has it.
    private readonly NativeMethods.WinEventProc _onEvent;

    private DispatcherTimer? _look;
    private IntPtr _hook;
    private bool _hidden;

    internal HotCorners(DeskOptions options, Action<CornerAction> run)
    {
        _options = options;
        _run = run;
        _onEvent = OnEvent;
    }

    /// <summary>How many corners are being watched. None at all if none has an action.</summary>
    internal int Watching => _windows.Count;

    /// <summary>True while the pointer is being looked at, which is only while it is in a corner.</summary>
    internal bool IsLooking => _look?.IsEnabled == true;

    /// <summary>Puts the windows where the settings and the screens say they belong.</summary>
    internal void Apply()
    {
        Clear();

        var screens = Screens.All().Select(s => s.Bounds).ToList();

        foreach (var point in CornerMap.Of(screens))
        {
            if (_options.For(point.Corner).Action == CornerAction.Nothing) continue;
            _windows[point] = Build(point);
        }

        if (_windows.Count == 0) return;

        const uint outOfContext = 0;
        _hook = NativeMethods.SetWinEventHook(EventForeground, EventDragDropEnd, IntPtr.Zero, _onEvent, 0, 0, outOfContext);
        if (_hook == IntPtr.Zero) Log.Write("desk: corners cannot hear about full-screen programs or drags on this machine");

        SyncWithForeground();
    }

    private BareWindow Build(CornerPoint point)
    {
        var window = new BareWindow(
            NativeMethods.WsExTopmost | NativeMethods.WsExToolWindow | NativeMethods.WsExLayered | NativeMethods.WsExNoActivate,
            NativeMethods.WsPopup, point.X, point.Y, 1, 1,
            (message, _, _) => OnMessage(point, message));

        // As near to invisible as a window can be and still be touched. At nought Windows
        // treats it as not there, which would defeat the purpose.
        const uint byAlpha = 2;
        NativeMethods.SetLayeredWindowAttributes(window.Handle, 0, 1, byAlpha);
        return window;
    }

    private IntPtr? OnMessage(CornerPoint point, uint message)
    {
        switch (message)
        {
            case NativeMethods.WmMouseMove:
                if (!_tracker.IsActive) Take(point, _tracker.Arrive(point, _options.For(point.Corner), Read()));
                return IntPtr.Zero;

            case NativeMethods.WmDisplayChange:
                // Every corner window is told. The first one to say so replaces the lot,
                // and not from inside its own message.
                _ = Dispatcher.CurrentDispatcher.BeginInvoke(ApplyIfMoved);
                return null;

            default:
                return null;
        }
    }

    private void ApplyIfMoved()
    {
        if (_hook == IntPtr.Zero) return;

        var wanted = CornerMap.Of([.. Screens.All().Select(s => s.Bounds)])
            .Where(p => _options.For(p.Corner).Action != CornerAction.Nothing);

        if (!wanted.ToHashSet().SetEquals(_windows.Keys)) Apply();
    }

    private void Take(CornerPoint point, CornerStep step)
    {
        SetSolid(point, step.LookAgainIn is null);

        if (step.LookAgainIn is not { } next)
        {
            _look?.Stop();
            _look = null;
        }
        else
        {
            if (_look is null)
            {
                _look = new DispatcherTimer(DispatcherPriority.Input);
                _look.Tick += (_, _) => Take(_tracker.At, _tracker.Look(Read()));
            }

            _look.Interval = TimeSpan.FromMilliseconds(next);
            if (!_look.IsEnabled) _look.Start();
        }

        if (step.Run != CornerAction.Nothing) _run(step.Run);
    }

    private void SetSolid(CornerPoint point, bool solid)
    {
        if (!_windows.TryGetValue(point, out var window)) return;

        var now = (uint)NativeMethods.GetWindowLong(window.Handle, NativeMethods.GwlExStyle);
        var wanted = solid ? now & ~NativeMethods.WsExTransparent : now | NativeMethods.WsExTransparent;
        if (now != wanted) _ = NativeMethods.SetWindowLong(window.Handle, NativeMethods.GwlExStyle, (int)wanted);
    }

    private void OnEvent(IntPtr hook, uint what, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (what == EventForeground) SyncWithForeground();
            else if (what is EventCaptureEnd or EventMoveSizeEnd or EventDragDropEnd) _tracker.DragEnded(Environment.TickCount64);
        }
        catch (Exception ex)
        {
            Log.Write($"desk: corners could not follow a window change ({ex.GetType().Name})");
        }
    }

    /// <summary>
    /// Stands down for a full-screen program, and otherwise gets back on top. The taskbar
    /// is always-on-top as well and covers the two bottom corners whenever it is used.
    /// </summary>
    private void SyncWithForeground()
    {
        _hidden = FullScreen.IsInFront();

        // Before they are shown, because showing a window under a pointer that has not
        // moved makes Windows report a movement. Somebody whose pointer sat in the corner
        // through a film would have the machine lock as the film ended.
        if (!_hidden && !_tracker.IsActive && NativeMethods.GetCursorPos(out var pointer))
        {
            foreach (var point in _windows.Keys)
            {
                if (!point.IsNear(pointer.X, pointer.Y)) continue;
                Take(point, _tracker.Arrive(point, new CornerSetting { Action = CornerAction.Nothing }, Read()));
                break;
            }
        }

        foreach (var window in _windows.Values)
        {
            NativeMethods.ShowWindow(window.Handle, _hidden ? NativeMethods.SwHide : NativeMethods.SwShowNoActivate);
            if (_hidden) continue;

            NativeMethods.SetWindowPos(window.Handle, NativeMethods.HwndTopmost, 0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        }
    }

    private static PointerState Read()
    {
        NativeMethods.GetCursorPos(out var at);

        var button = Down(NativeMethods.VkLButton) || Down(NativeMethods.VkRButton) || Down(NativeMethods.VkMButton) ||
                     Down(NativeMethods.VkXButton1) || Down(NativeMethods.VkXButton2);

        var held = (Down(NativeMethods.VkControl), Down(NativeMethods.VkShift), Down(NativeMethods.VkMenu)) switch
        {
            (false, false, false) => CornerKey.None,
            (true, false, false) => CornerKey.Ctrl,
            (false, true, false) => CornerKey.Shift,
            (false, false, true) => CornerKey.Alt,
            _ => CornerKey.Several,
        };

        return new PointerState(Environment.TickCount64, at.X, at.Y, button, held, FullScreen.IsInFront());

        static bool Down(int key) => NativeMethods.GetAsyncKeyState(key) < 0;
    }

    private void Clear()
    {
        _look?.Stop();
        _look = null;
        _tracker.Forget();

        if (_hook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;

        foreach (var window in _windows.Values) window.Dispose();
        _windows.Clear();
    }

    public void Dispose() => Clear();
}
