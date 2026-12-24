// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>What the pointer does on the screen.</summary>
internal enum Tool
{
    /// <summary>The mouse is the mouse: it works whatever is underneath, and the marks stay.</summary>
    Mouse = 0,
    Pen,
    Highlighter,
    Arrow,
    Box,
    Text,
}

/// <summary>
/// Something drawn. In desktop pixels, whatever screen it is on and however far that is zoomed
/// in, so that zooming out again leaves it on what it was drawn on.
/// </summary>
/// <param name="Weight">How thick a line is, in desktop pixels.</param>
internal sealed record Mark(Tool Kind, IReadOnlyList<Point> Points, Color Colour, double Weight, string Text = "")
{
    /// <summary>A click where a drag was meant. With a pen it is a dot, and is kept.</summary>
    internal bool IsNothing => Kind switch
    {
        Tool.Mouse => true,
        Tool.Text => string.IsNullOrWhiteSpace(Text) || Points.Count == 0,
        Tool.Arrow or Tool.Box => Points.Count < 2 || (Points[^1] - Points[0]).Length < 3,
        _ => Points.Count == 0,
    };
}

/// <summary>What has been drawn. It is never written anywhere, and is gone when the tools are ended.</summary>
internal sealed class Sketch
{
    private readonly Stack<IReadOnlyList<Mark>> _before = new();

    internal IReadOnlyList<Mark> Marks { get; private set; } = [];

    internal bool CanUndo => _before.Count > 0;

    internal event Action? Changed;

    internal void Add(Mark mark)
    {
        if (!mark.IsNothing) Become([.. Marks, mark]);
    }

    /// <summary>Can be undone, because it is one button away from Undo.</summary>
    internal void Clear()
    {
        if (Marks.Count > 0) Become([]);
    }

    internal void Undo()
    {
        if (!_before.TryPop(out var marks)) return;
        Marks = marks;
        Changed?.Invoke();
    }

    internal void Forget()
    {
        _before.Clear();
        Marks = [];
    }

    private void Become(IReadOnlyList<Mark> marks)
    {
        _before.Push(Marks);
        Marks = marks;
        Changed?.Invoke();
    }
}

/// <summary>Which part of a screen is being looked at. All of it, unless it is zoomed in.</summary>
/// <param name="Left">The desktop pixel at the left edge of the screen.</param>
/// <param name="Level">How many times larger things are.</param>
internal readonly record struct View(double Left, double Top, double Level)
{
    internal static View Whole(ScreenRect screen) => new(screen.Left, screen.Top, 1);

    /// <summary>
    /// What the pointer is on stays under the pointer, and pushing it to an edge of the screen
    /// reaches that edge of the picture.
    /// </summary>
    internal static View Around(ScreenRect screen, int x, int y, double level)
    {
        level = Math.Max(1, level);
        return new View(
            screen.Left + (Along(x - screen.Left, screen.Width) * (screen.Width - (screen.Width / level))),
            screen.Top + (Along(y - screen.Top, screen.Height) * (screen.Height - (screen.Height / level))),
            level);
    }

    private static double Along(int at, int length) => length <= 1 ? 0 : Math.Clamp(at / (length - 1.0), 0, 1);

    /// <summary>From a pixel of the screen as it is seen now to the pixel of the desktop shown there.</summary>
    internal Point ToDesktop(ScreenRect screen, double x, double y) =>
        new(Left + ((x - screen.Left) / Level), Top + ((y - screen.Top) / Level));

    /// <summary>From desktop pixels to WPF's units in a window over the whole of that screen.</summary>
    internal Matrix ToUnits(double scale) => new(Level / scale, 0, 0, Level / scale, -Left * Level / scale, -Top * Level / scale);

    /// <summary>
    /// The same view for Windows, which takes only whole pixels of a picture. It is given the
    /// whole pixels round the view, and a place that hangs over the edge by the difference, so
    /// that moving slowly at four times does not go in steps of four pixels.
    /// </summary>
    internal (NativeMethods.Rect Source, NativeMethods.Rect Destination) ForThumbnail(ScreenRect screen)
    {
        var (x, y) = (Left - screen.Left, Top - screen.Top);
        var source = new NativeMethods.Rect
        {
            Left = Math.Max(0, (int)Math.Floor(x)),
            Top = Math.Max(0, (int)Math.Floor(y)),
            Right = Math.Min(screen.Width, (int)Math.Ceiling(x + (screen.Width / Level))),
            Bottom = Math.Min(screen.Height, (int)Math.Ceiling(y + (screen.Height / Level))),
        };
        return (source, new NativeMethods.Rect
        {
            Left = (int)Math.Round((source.Left - x) * Level),
            Top = (int)Math.Round((source.Top - y) * Level),
            Right = (int)Math.Round((source.Right - x) * Level),
            Bottom = (int)Math.Round((source.Bottom - y) * Level),
        });
    }
}
