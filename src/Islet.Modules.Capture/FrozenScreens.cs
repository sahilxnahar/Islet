// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>One screen as it was at the moment of the shortcut.</summary>
internal sealed record FrozenScreen(ScreenRect Bounds, double Scale, BitmapSource Picture);

/// <summary>
/// Every screen as it was. One picture each and not one of the whole desktop: screens of
/// different sizes leave corners that belong to none of them, and those need no memory.
/// </summary>
internal sealed class FrozenScreens
{
    internal FrozenScreens(IReadOnlyList<FrozenScreen> screens)
    {
        if (screens.Count == 0) throw new ArgumentException("There has to be a screen.", nameof(screens));

        Screens = screens;
        Bounds = SelectionMath.Around(screens.Select(s => s.Bounds));
    }

    internal IReadOnlyList<FrozenScreen> Screens { get; }

    internal ScreenRect Bounds { get; }

    /// <summary>The screen a point is on, or the nearest one for a point on none.</summary>
    internal FrozenScreen At(int x, int y) => Screens.MinBy(s => Distance(s.Bounds, x, y))!;

    /// <summary>
    /// An area as one picture, joined from as many screens as it crosses, pixel for pixel
    /// whatever their scaling. Parts that are on no screen are black.
    /// </summary>
    internal Pixels Crop(ScreenRect area)
    {
        var made = Pixels.Blank(area.Width, area.Height);

        foreach (var screen in Screens)
        {
            var part = area.Within(screen.Bounds);
            if (part.IsEmpty()) continue;

            screen.Picture.CopyPixels(
                new Int32Rect(part.Left - screen.Bounds.Left, part.Top - screen.Bounds.Top, part.Width, part.Height),
                made.Data,
                made.Stride,
                ((part.Top - area.Top) * made.Stride) + ((part.Left - area.Left) * 4));
        }

        made.MakeOpaque();
        return made;
    }

    internal Rgb ColourAt(int x, int y) => Crop(new ScreenRect(x, y, x + 1, y + 1)).At(0, 0);

    private static long Distance(ScreenRect screen, int x, int y)
    {
        long across = x < screen.Left ? screen.Left - x : x >= screen.Right ? x - screen.Right + 1 : 0;
        long down = y < screen.Top ? screen.Top - y : y >= screen.Bottom ? y - screen.Bottom + 1 : 0;
        return (across * across) + (down * down);
    }
}
