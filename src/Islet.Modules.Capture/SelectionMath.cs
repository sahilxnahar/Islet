// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>Which part of a selection the pointer is on.</summary>
internal enum Grip
{
    None = 0,
    Inside,
    Left,
    Top,
    Right,
    Bottom,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>
/// The arithmetic of choosing an area. Everything is in physical pixels on the whole
/// desktop, where a screen to the left of the main one, or above it, is negative.
/// </summary>
internal static class SelectionMath
{
    /// <summary>
    /// The area between two pixels, with both of them in it. The pointer cannot reach past
    /// the last pixel of a screen, so without counting that one the right and bottom edges
    /// could never be selected.
    /// </summary>
    internal static ScreenRect FromDrag(int fromX, int fromY, int toX, int toY) => new(
        Math.Min(fromX, toX), Math.Min(fromY, toY), Math.Max(fromX, toX) + 1, Math.Max(fromY, toY) + 1);

    internal static bool IsEmpty(this ScreenRect area) => area.Width <= 0 || area.Height <= 0;

    /// <summary>The part of an area that is inside another; empty if none is.</summary>
    internal static ScreenRect Within(this ScreenRect area, ScreenRect bounds)
    {
        var cut = new ScreenRect(
            Math.Max(area.Left, bounds.Left), Math.Max(area.Top, bounds.Top),
            Math.Min(area.Right, bounds.Right), Math.Min(area.Bottom, bounds.Bottom));

        return cut.IsEmpty() ? default : cut;
    }

    internal static ScreenRect Around(IEnumerable<ScreenRect> areas)
    {
        ScreenRect? all = null;

        foreach (var area in areas)
        {
            all = all is not { } so
                ? area
                : new ScreenRect(
                    Math.Min(so.Left, area.Left), Math.Min(so.Top, area.Top),
                    Math.Max(so.Right, area.Right), Math.Max(so.Bottom, area.Bottom));
        }

        return all ?? default;
    }

    /// <summary>Moves an area without changing its size. It stops at the edge.</summary>
    internal static ScreenRect Move(ScreenRect area, int byX, int byY, ScreenRect bounds)
    {
        var x = Limit(byX, bounds.Left - area.Left, bounds.Right - area.Right);
        var y = Limit(byY, bounds.Top - area.Top, bounds.Bottom - area.Bottom);
        return new ScreenRect(area.Left + x, area.Top + y, area.Right + x, area.Bottom + y);
    }

    /// <summary>Moves the right and bottom edges. Never smaller than one pixel.</summary>
    internal static ScreenRect Grow(ScreenRect area, int byX, int byY, ScreenRect bounds) => area with
    {
        Right = Limit(area.Right + byX, area.Left + 1, bounds.Right),
        Bottom = Limit(area.Bottom + byY, area.Top + 1, bounds.Bottom),
    };

    /// <summary>
    /// Pulls one edge or corner, or the whole area. Pulling an edge past the one opposite
    /// turns the area over, as it does in every other program.
    /// </summary>
    internal static ScreenRect Pull(ScreenRect area, Grip grip, int byX, int byY, ScreenRect bounds)
    {
        if (grip == Grip.None) return area;
        if (grip == Grip.Inside) return Move(area, byX, byY, bounds);

        var (left, top, right, bottom) = (area.Left, area.Top, area.Right, area.Bottom);

        if (grip is Grip.Left or Grip.TopLeft or Grip.BottomLeft) left += byX;
        if (grip is Grip.Right or Grip.TopRight or Grip.BottomRight) right += byX;
        if (grip is Grip.Top or Grip.TopLeft or Grip.TopRight) top += byY;
        if (grip is Grip.Bottom or Grip.BottomLeft or Grip.BottomRight) bottom += byY;

        if (left > right) (left, right) = (right, left);
        if (top > bottom) (top, bottom) = (bottom, top);
        if (left == right) right++;
        if (top == bottom) bottom++;

        var pulled = new ScreenRect(left, top, right, bottom).Within(bounds);
        return pulled.IsEmpty() ? area : pulled;
    }

    /// <summary>What a press here would take hold of. <paramref name="reach"/> is how near an edge counts.</summary>
    internal static Grip GripAt(ScreenRect area, int x, int y, int reach)
    {
        if (area.IsEmpty()) return Grip.None;
        if (x < area.Left - reach || x >= area.Right + reach || y < area.Top - reach || y >= area.Bottom + reach)
            return Grip.None;

        // On a small area the edges would otherwise leave no middle to take hold of.
        var insideX = Math.Min(reach, area.Width / 4);
        var insideY = Math.Min(reach, area.Height / 4);

        var left = x < area.Left + insideX;
        var right = x >= area.Right - insideX;
        var top = y < area.Top + insideY;
        var bottom = y >= area.Bottom - insideY;

        return (left, right, top, bottom) switch
        {
            (true, _, true, _) => Grip.TopLeft,
            (true, _, _, true) => Grip.BottomLeft,
            (_, true, true, _) => Grip.TopRight,
            (_, true, _, true) => Grip.BottomRight,
            (true, _, _, _) => Grip.Left,
            (_, true, _, _) => Grip.Right,
            (_, _, true, _) => Grip.Top,
            (_, _, _, true) => Grip.Bottom,
            _ => Grip.Inside,
        };
    }

    /// <summary>Half the screen, in the middle: where somebody using only the keyboard begins.</summary>
    internal static ScreenRect Middle(ScreenRect screen)
    {
        var width = Math.Max(1, screen.Width / 2);
        var height = Math.Max(1, screen.Height / 2);
        var left = screen.Left + ((screen.Width - width) / 2);
        var top = screen.Top + ((screen.Height - height) / 2);
        return new ScreenRect(left, top, left + width, top + height);
    }

    /// <summary>
    /// Where something of a given size goes beside an area: under it, over it, or inside at
    /// the bottom when the area leaves no room for either. Always whole and on the screen.
    /// </summary>
    internal static (int X, int Y) Beside(ScreenRect area, ScreenRect screen, int width, int height, int gap)
    {
        var x = Limit(area.Right - width, screen.Left + gap, screen.Right - width - gap);

        var y = area.Bottom + gap;
        if (y + height + gap > screen.Bottom) y = area.Top - height - gap;
        if (y < screen.Top + gap) y = Math.Min(area.Bottom, screen.Bottom) - height - gap;

        return (x, Limit(y, screen.Top + gap, screen.Bottom - height - gap));
    }

    /// <summary>Like Math.Clamp, but limits that have crossed are not a crash: the first one wins.</summary>
    private static int Limit(int value, int least, int most) => Math.Max(least, Math.Min(value, most));
}

/// <summary>
/// One overlay window: it covers one screen exactly, and WPF measures it in units that
/// depend on that screen's scaling. This is the only place the two are converted.
/// </summary>
internal readonly record struct OverlayMap(ScreenRect Screen, double Scale)
{
    /// <summary>
    /// The pixel under a WPF position. Rounded, not cut off: WPF arrived at the position by
    /// dividing a whole pixel by the scale, and 101 / 1.25 * 1.25 can come back as 100.99.
    /// A position outside the window is fine, and is on whichever screen is there.
    /// </summary>
    internal (int X, int Y) ToDesktop(double x, double y) =>
        (Screen.Left + (int)Math.Round(x * Scale), Screen.Top + (int)Math.Round(y * Scale));

    internal (double X, double Y) ToUnits(double x, double y) => ((x - Screen.Left) / Scale, (y - Screen.Top) / Scale);

    internal double Units(double pixels) => pixels / Scale;
}
