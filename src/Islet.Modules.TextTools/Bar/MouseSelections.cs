// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>
/// Notices when somebody may have selected text with the mouse. Only while the bar is meant
/// to come by itself.
///
/// Windows says when a window takes the mouse for itself and when it lets go, which is what
/// happens around every drag, and nothing in between. So a mouse that only moves costs nothing.
/// </summary>
internal sealed partial class MouseSelections : IDisposable
{
    private readonly WindowEvent _event;
    private readonly IntPtr _hook;
    private readonly DispatcherTimer _settle;
    private readonly Rules _rules = new(GetDoubleClickTime());
    private readonly Action<int, int> _selected;
    private Point _at;

    /// <summary>On the UI thread, which is where it answers too.</summary>
    internal MouseSelections(Action<int, int> selected)
    {
        _selected = selected;
        _event = OnEvent;

        // The program has yet to draw its selection, and a third click may follow a second.
        _settle = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            _selected(_at.X, _at.Y);
        };
        _hook = SetWinEventHook(CaptureStart, CaptureEnd, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_event), 0, 0, SkipOwnProcess);
        if (_hook == IntPtr.Zero) Log.Write("text-tools: Windows does not say when the mouse is used, so the bar cannot come by itself");
    }

    /// <summary>Tells a drag or a double click from a click.</summary>
    internal sealed class Rules(uint doubleClick)
    {
        private const int Few = 5;
        private (int X, int Y, uint Time) _before = (int.MinValue / 2, 0, 0), _start;
        private bool _down;

        internal void Start(int x, int y, uint time, bool leftIsDown) => (_down, _start) = (leftIsDown, (x, y, time));

        internal bool End(int x, int y)
        {
            if (!_down) return false;
            _down = false;
            var twice = _start.Time - _before.Time <= doubleClick && Close(_start.X, _start.Y, _before.X, _before.Y);
            _before = _start;
            return twice || !Close(x, y, _start.X, _start.Y);
        }

        private static bool Close(int x, int y, int toX, int toY) => Math.Abs(x - toX) <= Few && Math.Abs(y - toY) <= Few;
    }

    private void OnEvent(IntPtr hook, uint kind, IntPtr window, int thing, int child, uint thread, uint time)
    {
        if (GetCursorPos(out var at) == 0) return;
        if (kind == CaptureStart)
        {
            _settle.Stop();
            _rules.Start(at.X, at.Y, time, (GetAsyncKeyState(GetSystemMetrics(ButtonsSwapped) == 0 ? 1 : 2) & 0x8000) != 0);
            return;
        }

        if (!_rules.End(at.X, at.Y)) return;
        _at = at;
        _settle.Start();
    }

    public void Dispose()
    {
        _settle.Stop();
        _ = UnhookWinEvent(_hook);
        GC.KeepAlive(_event);
    }

    private const uint CaptureStart = 0x0008;
    private const uint CaptureEnd = 0x0009;
    private const uint SkipOwnProcess = 0x0002;
    private const int ButtonsSwapped = 23;

    private delegate void WindowEvent(IntPtr hook, uint kind, IntPtr window, int thing, int child, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetWinEventHook(uint first, uint last, IntPtr module, IntPtr procedure, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int UnhookWinEvent(IntPtr hook);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out Point point);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial uint GetDoubleClickTime();
}
