// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Islet.Core;

namespace Islet.Modules.Desk;

internal enum ScreenCorner
{
    TopLeft = 0,
    TopRight = 1,
    BottomLeft = 2,
    BottomRight = 3,
}

/// <summary>One pixel a pointer can be pushed into.</summary>
internal readonly record struct CornerPoint(ScreenCorner Corner, int X, int Y)
{
    /// <summary>
    /// How far a hand may drift and still count as being in the corner. Getting there
    /// takes the exact pixel, which a push does without trying; staying there should not.
    /// </summary>
    internal const int Slack = 12;

    internal bool IsNear(int x, int y) => Math.Abs(x - X) <= Slack && Math.Abs(y - Y) <= Slack;
}

/// <summary>Which corners of which screens the pointer can actually be pushed into.</summary>
internal static class CornerMap
{
    /// <summary>
    /// A corner counts only where both edges stop the pointer. Where a second screen
    /// carries on past one of them there is nothing to push against, and an action there
    /// would go off every time somebody crossed from one screen to the other along the
    /// top of it.
    /// </summary>
    internal static IReadOnlyList<CornerPoint> Of(IReadOnlyList<ScreenRect> screens)
    {
        var found = new List<CornerPoint>();

        foreach (var screen in screens)
        {
            Add(ScreenCorner.TopLeft, screen.Left, screen.Top, -1, -1);
            Add(ScreenCorner.TopRight, screen.Right - 1, screen.Top, 1, -1);
            Add(ScreenCorner.BottomLeft, screen.Left, screen.Bottom - 1, -1, 1);
            Add(ScreenCorner.BottomRight, screen.Right - 1, screen.Bottom - 1, 1, 1);
        }

        return found;

        void Add(ScreenCorner corner, int x, int y, int outX, int outY)
        {
            foreach (var other in screens)
            {
                if (other.Contains(x + outX, y) || other.Contains(x, y + outY)) return;
            }

            var point = new CornerPoint(corner, x, y);

            // Two mirrored screens are the same corner twice.
            if (!found.Contains(point)) found.Add(point);
        }
    }
}
