// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>
/// A notice's place in the bottom right corner of a screen, so that two of them, from modules
/// that know nothing of each other, are never on top of one another.
///
/// The first has the corner, and the next goes above it. One that is on the screen moves only
/// if another grows into it: closing the lower one does not bring the upper one down, because
/// somebody may be about to press a button on it. The next to come takes the space.
///
/// In pixels, and for the UI thread. It holds no window; it is told how big one is, and says
/// where that goes.
/// </summary>
/// <param name="moved">Called when it has to be somewhere else. Read <see cref="Spot"/> again.</param>
public sealed class CornerPlace(Action moved)
{
    private static readonly List<CornerPlace> Taken = [];

    private ScreenRect _screen;
    private int _width;
    private int _height;
    private int _gap;

    // The far edges, from the corner. A notice grows up and to the left.
    private int _fromRight;
    private int _fromBottom;

    /// <summary>The top left corner.</summary>
    public (int X, int Y) Spot => (_screen.Right - _fromRight - _width, _screen.Bottom - _fromBottom - _height);

    /// <summary>Takes a place, or says that the window is another size now.</summary>
    /// <param name="screen">The part of the screen that is free for windows.</param>
    /// <param name="gap">What is left empty round it.</param>
    public (int X, int Y) Take(ScreenRect screen, int width, int height, int gap)
    {
        var isNew = !Taken.Contains(this) || _screen != screen;
        (_screen, _width, _height, _gap) = (screen, width, height, gap);

        if (isNew)
        {
            Taken.Remove(this);
            Settle();
            Taken.Add(this);
            return Spot;
        }

        if (Spot.Y < _screen.Top) Settle();

        foreach (var other in Taken.Where(o => o != this && Meets(o)).ToList())
        {
            other.Settle();
            other.Tell();
        }

        return Spot;
    }

    /// <summary>When the window closes.</summary>
    public void Leave() => Taken.Remove(this);

    private void Tell() => moved();

    /// <summary>The lowest place that is free, and in the next column when there is none above.</summary>
    private void Settle()
    {
        var others = Taken.Where(o => o != this && o._screen == _screen).ToList();
        int[] across = [_gap, .. others.Select(o => o._fromRight + o._width + _gap).Order()];
        int[] up = [_gap, .. others.Select(o => o._fromBottom + o._height + _gap).Order()];

        foreach (var right in across)
        {
            foreach (var bottom in up)
            {
                (_fromRight, _fromBottom) = (right, bottom);
                var fits = Spot.X >= _screen.Left && Spot.Y >= _screen.Top;
                if (fits && !others.Exists(Meets)) return;
            }
        }

        // No room anywhere. The corner, on top of whatever is there, is better than nowhere.
        (_fromRight, _fromBottom) = (_gap, _gap);
    }

    private bool Meets(CornerPlace other) =>
        _screen == other._screen &&
        _fromRight < other._fromRight + other._width && other._fromRight < _fromRight + _width &&
        _fromBottom < other._fromBottom + other._height && other._fromBottom < _fromBottom + _height;
}
