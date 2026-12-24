// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>What the area is wanted for.</summary>
internal enum CaptureTool
{
    Screenshot = 0,
    Text,
    Colour,
    QrCode,

    /// <summary>The area is only chosen here. The recording begins when this has gone.</summary>
    Recording,
}

/// <summary>How the area is chosen.</summary>
internal enum CaptureAim
{
    Area = 0,
    Window,
    Screen,
}

/// <summary>
/// Choosing an area and drawing on it, with no window in sight: positions and keys go in,
/// and the overlay draws what comes out. Every position is a pixel on the whole desktop.
/// </summary>
internal sealed class CaptureSession
{
    private int _fromX, _fromY, _lastX, _lastY;
    private Grip _held;
    private bool _dragging;
    private bool _pressed;
    private ScreenRect _before;

    internal CaptureSession(
        FrozenScreens screens, IReadOnlyList<WindowBox> windows, CaptureTool tool, CaptureAim aim, int x, int y)
    {
        Screens = screens;
        Windows = windows;
        Tool = tool;
        Aim = aim;
        (X, Y) = Limit(x, y);

        if (aim == CaptureAim.Screen)
        {
            Area = Screen.Bounds;
            IsSettled = true;
        }
        else if (aim == CaptureAim.Window)
        {
            Hovered = WindowBoxes.At(windows, X, Y);
        }
    }

    internal FrozenScreens Screens { get; }

    internal IReadOnlyList<WindowBox> Windows { get; }

    internal CaptureTool Tool { get; }

    internal CaptureAim Aim { get; }

    /// <summary>The pixel pointed at, by the mouse or by the arrow keys.</summary>
    internal int X { get; private set; }

    internal int Y { get; private set; }

    /// <summary>The screen that pixel is on.</summary>
    internal FrozenScreen Screen => Screens.At(X, Y);

    /// <summary>Empty until something is chosen.</summary>
    internal ScreenRect Area { get; private set; }

    /// <summary>The window a click would take.</summary>
    internal WindowBox? Hovered { get; private set; }

    /// <summary>Chosen, and waiting to be told what to do with it. It can still be adjusted.</summary>
    internal bool IsSettled { get; private set; }

    internal bool IsDragging => _dragging;

    internal Drawing Drawing { get; } = new();

    /// <summary>Something changed that is drawn.</summary>
    internal event Action? Changed;

    /// <summary>The area, or the colour, has been chosen.</summary>
    internal event Action? Settled;

    /// <summary>The text tool was used here.</summary>
    internal event Action<int, int>? TextWanted;

    // ---- the pointer ----

    internal void PointerMoved(int x, int y)
    {
        (X, Y) = Limit(x, y);

        if (_dragging)
        {
            if (Drawing.Draft is not null) Drawing.Drag(X, Y);
            else if (_held == Grip.None) Area = SelectionMath.FromDrag(_fromX, _fromY, X, Y);
            else Area = SelectionMath.Pull(_before, _held, X - _fromX, Y - _fromY, Screens.Bounds);
        }
        else if (Aim == CaptureAim.Window && !IsSettled)
        {
            Hovered = WindowBoxes.At(Windows, X, Y);
        }

        (_lastX, _lastY) = (X, Y);
        Changed?.Invoke();
    }

    /// <summary><paramref name="reach"/> is how near an edge the pointer has to be, in pixels.</summary>
    internal void PointerDown(int x, int y, int reach)
    {
        (X, Y) = Limit(x, y);
        _pressed = true;
        if (Tool == CaptureTool.Colour) return;

        if (!IsSettled)
        {
            if (Aim == CaptureAim.Window) return;
            Begin(Grip.None);
            Area = default;
        }
        else if (Drawing.Kind != MarkKind.None)
        {
            if (!Area.Contains(X, Y)) return;

            if (Drawing.Kind == MarkKind.Text)
            {
                TextWanted?.Invoke(X, Y);
                return;
            }

            Begin(Grip.None);
            Drawing.Begin(X, Y, Screen.Scale);
        }
        else
        {
            var grip = SelectionMath.GripAt(Area, X, Y, reach);

            // A new area would leave what has been drawn outside the picture.
            if (grip == Grip.None && Drawing.Marks.Count > 0) return;
            if (grip == Grip.None) IsSettled = false;
            Begin(grip);
        }

        Changed?.Invoke();

        void Begin(Grip grip)
        {
            _held = grip;
            _dragging = true;
            _before = Area;
            (_fromX, _fromY) = (_lastX, _lastY) = (X, Y);
        }
    }

    internal void PointerUp(int x, int y)
    {
        (X, Y) = Limit(x, y);

        // A button let go here that was pressed somewhere else, such as on the command
        // that opened this, is not a choice.
        if (!_pressed) return;
        _pressed = false;

        if (Tool == CaptureTool.Colour)
        {
            Settle(new ScreenRect(X, Y, X + 1, Y + 1));
            return;
        }

        if (!_dragging)
        {
            if (Aim == CaptureAim.Window && !IsSettled) TakeWindow();
            return;
        }

        PointerMoved(X, Y);
        _dragging = false;

        if (Drawing.Draft is not null)
        {
            Drawing.End();
        }
        else if (!IsSettled)
        {
            // A click, or a hand that shook. Nobody wants a picture four pixels across.
            if (Area.Width < 5 && Area.Height < 5)
            {
                Area = _before;
                if (_before.IsEmpty())
                {
                    Changed?.Invoke();
                    return;
                }
            }

            Settle(Area);
            return;
        }

        Changed?.Invoke();
    }

    // ---- the keyboard ----

    /// <summary>
    /// An arrow key. Moves the area, or its far corner when <paramref name="grow"/>; moves
    /// the point when picking a colour; and with nothing chosen yet, starts with an area in
    /// the middle of the screen, so that the mouse is not needed at all.
    /// </summary>
    internal void Step(int byX, int byY, bool grow)
    {
        if (_dragging) return;

        if (Tool == CaptureTool.Colour)
        {
            PointerMoved(X + byX, Y + byY);
            return;
        }

        if (Aim == CaptureAim.Window && !IsSettled)
        {
            NextWindow(byX + byY > 0 ? 1 : -1);
            return;
        }

        if (Area.IsEmpty()) Area = SelectionMath.Middle(Screen.Bounds);
        else if (grow) Area = SelectionMath.Grow(Area, byX, byY, Screens.Bounds);
        else Area = SelectionMath.Move(Area, byX, byY, Screens.Bounds);

        Changed?.Invoke();
    }

    /// <summary>The next window behind, or in front.</summary>
    internal void NextWindow(int by)
    {
        var usable = Windows.Where(w => w.CanChoose && !w.Bounds.Within(Screens.Bounds).IsEmpty()).ToList();
        if (usable.Count == 0) return;

        var at = Hovered is null ? (by > 0 ? -1 : 0) : usable.IndexOf(Hovered);
        Hovered = usable[(at + by + usable.Count) % usable.Count];
        Changed?.Invoke();
    }

    /// <summary>Enter: what is marked out, or the whole screen when nothing is.</summary>
    internal void Confirm()
    {
        if (_dragging || IsSettled) return;

        if (Tool == CaptureTool.Colour) Settle(new ScreenRect(X, Y, X + 1, Y + 1));
        else if (Aim == CaptureAim.Window) TakeWindow();
        else Settle(Area.IsEmpty() ? Screen.Bounds : Area);
    }

    private void TakeWindow()
    {
        if (Hovered is null) return;
        var part = Hovered.Bounds.Within(Screens.Bounds);
        if (!part.IsEmpty()) Settle(part);
    }

    private void Settle(ScreenRect area)
    {
        Area = area;
        IsSettled = true;
        _dragging = false;
        Changed?.Invoke();
        Settled?.Invoke();
    }

    internal void Redraw() => Changed?.Invoke();

    private (int X, int Y) Limit(int x, int y) => (
        Math.Clamp(x, Screens.Bounds.Left, Screens.Bounds.Right - 1),
        Math.Clamp(y, Screens.Bounds.Top, Screens.Bounds.Bottom - 1));
}

/// <summary>What has been drawn, and what is being drawn.</summary>
internal sealed class Drawing
{
    /// <summary>Thin, medium and thick, at a scaling of 100%.</summary>
    internal static readonly double[] Weights = [2, 4, 7];

    private readonly List<Mark> _marks = [];
    private readonly Stack<Mark> _undone = [];

    internal MarkKind Kind { get; set; }

    internal Color Colour { get; set; } = Color.FromRgb(0xE5, 0x1C, 0x23);

    internal double Weight { get; set; } = Weights[1];

    internal IReadOnlyList<Mark> Marks => _marks;

    /// <summary>Under the pointer and not finished.</summary>
    internal Mark? Draft { get; private set; }

    internal bool CanRedo => _undone.Count > 0;

    internal void Begin(int x, int y, double scale)
    {
        // The middle of the pixel, which is where a line a pixel wide has to run.
        var at = new Point(x + 0.5, y + 0.5);
        Draft = new Mark(Kind, at, at, Colour, Weight * scale)
        {
            Number = Kind == MarkKind.Step ? _marks.Count(m => m.Kind == MarkKind.Step) + 1 : 0,
        };
    }

    internal void Drag(int x, int y)
    {
        if (Draft is null) return;

        var at = new Point(x + 0.5, y + 0.5);
        Draft = Draft.Kind == MarkKind.Step ? Draft with { From = at, To = at } : Draft with { To = at };
    }

    internal void End()
    {
        if (Draft is { IsTooSmall: false } mark) Add(mark);
        Draft = null;
    }

    internal void AddText(int x, int y, string text, double scale)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var at = new Point(x, y);
        Add(new Mark(MarkKind.Text, at, at, Colour, Weight * scale) { Text = text.TrimEnd() });
    }

    private void Add(Mark mark)
    {
        _marks.Add(mark);
        _undone.Clear();
    }

    internal void Undo()
    {
        if (_marks.Count == 0) return;
        _undone.Push(_marks[^1]);
        _marks.RemoveAt(_marks.Count - 1);
    }

    internal void Redo()
    {
        if (_undone.TryPop(out var mark)) _marks.Add(mark);
    }
}
