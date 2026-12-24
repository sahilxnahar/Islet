// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>Where the bar goes. Only sums, in the pixels of the screen.</summary>
internal static class Placement
{
    /// <summary>How far from the text the mouse may have been let go. A line above or below is still near.</summary>
    private const int Near = 48;

    /// <summary>The screen that has the first line of the selection that can be seen, or else the mouse.</summary>
    internal static ScreenInfo? ScreenFor(IReadOnlyList<ScreenRect> where, IReadOnlyList<ScreenInfo> screens, (int X, int Y) mouse)
    {
        foreach (var line in where)
        {
            foreach (var screen in screens)
            {
                if (Common(line, screen.Bounds) is not null) return screen;
            }
        }

        return screens.FirstOrDefault(s => s.Bounds.Contains(mouse.X, mouse.Y)) ?? screens.FirstOrDefault(s => s.IsPrimary) ?? (screens.Count > 0 ? screens[0] : null);
    }

    /// <summary>
    /// Over the first line. Under the last one when there is no room, and by the mouse when
    /// the selection fills the screen or nobody knows where it is. Always all on the screen.
    /// </summary>
    internal static (int X, int Y) Spot(IReadOnlyList<ScreenRect> where, ScreenRect area, (int X, int Y) mouse, int width, int height, int gap)
    {
        var seen = where.Select(r => Common(r, area)).OfType<ScreenRect>().ToList();
        if (seen.Count > 0)
        {
            var (top, bottom) = (seen.Min(r => r.Top), seen.Max(r => r.Bottom));
            var first = seen.Where(r => r.Top < top + (r.Height / 2)).ToList();
            var last = seen.Where(r => r.Bottom > bottom - (r.Height / 2)).ToList();
            if (top - gap - height >= area.Top) return (Across(Middle(first)), top - gap - height);
            if (bottom + gap + height <= area.Bottom) return (Across(Middle(last)), bottom + gap);
        }

        var y = mouse.Y - gap - height;
        if (y < area.Top) y = mouse.Y + (2 * gap);
        return (Across(mouse.X), Math.Max(area.Top, Math.Min(y, area.Bottom - height)));

        int Across(int middle) => Math.Max(area.Left, Math.Min(middle - (width / 2), area.Right - width));
        static int Middle(List<ScreenRect> line) => (line.Min(r => r.Left) + line.Max(r => r.Right)) / 2;
    }

    /// <summary>Also true when the program does not say where its text is.</summary>
    internal static bool IsNear(IReadOnlyList<ScreenRect> where, int x, int y) =>
        where.Count == 0 || where.Any(r => new ScreenRect(r.Left - Near, r.Top - Near, r.Right + Near, r.Bottom + Near).Contains(x, y));

    private static ScreenRect? Common(ScreenRect a, ScreenRect b)
    {
        var both = new ScreenRect(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top), Math.Min(a.Right, b.Right), Math.Min(a.Bottom, b.Bottom));
        return both.Width > 0 && both.Height > 0 ? both : null;
    }
}
