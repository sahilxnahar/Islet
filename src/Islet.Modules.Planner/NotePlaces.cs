// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Planner;

/// <summary>
/// Where a note goes. Only arithmetic, so that it can be asked about monitors nobody has.
///
/// A note whose monitor has gone goes on the main one for as long as that lasts. The place
/// somebody gave it is not touched, so it is there again when the monitor is.
/// </summary>
internal static class NotePlaces
{
    internal const double Width = 240, Height = 220, SmallestWidth = 160, SmallestHeight = 110;

    /// <summary>How far down and across the next one goes, so that no note is wholly under another.</summary>
    private const double Step = 32;

    /// <param name="screens">What is there now, in any order.</param>
    /// <param name="nth">How many there are before this one with no place of their own on this monitor.</param>
    /// <returns>In real pixels, or null with no monitor at all, as during a remote session's change of screens.</returns>
    internal static ScreenRect? Where(NotePlace? place, IReadOnlyList<ScreenInfo> screens, int nth = 0)
    {
        if (screens.Count == 0) return null;

        var own = place is null ? null : screens.FirstOrDefault(s => s.Id == place.Screen);
        var screen = own ?? screens.FirstOrDefault(s => s.IsPrimary) ?? screens[0];

        ScreenRect wanted;
        if (own is not null)
        {
            wanted = Rect(screen, screen.Bounds.Left, screen.Bounds.Top, place!.X, place.Y, place.Width, place.Height);
        }
        else
        {
            // Down from the top right, away from the desktop's icons and from where windows open.
            var (width, height) = (place?.Width ?? Width, place?.Height ?? Height);
            var rows = Math.Max(1, (int)((screen.WorkArea.Height / screen.Scale - height - Step) / Step));
            var x = (screen.WorkArea.Width / screen.Scale) - width - Step - (nth % 12 * Step);
            wanted = Rect(screen, screen.WorkArea.Left, screen.WorkArea.Top, x, Step + (nth % rows * Step), width, height);
        }

        return Screens.Fit(wanted, screen.WorkArea, (int)(SmallestWidth * screen.Scale), (int)(SmallestHeight * screen.Scale));

        static ScreenRect Rect(ScreenInfo on, int left, int top, double x, double y, double width, double height)
        {
            var (l, t) = (left + Pixels(x), top + Pixels(y));
            return new ScreenRect(l, t, l + Pixels(width), t + Pixels(height));

            int Pixels(double units) => (int)Math.Round(units * on.Scale);
        }
    }

    /// <summary>The place somebody has just put a note, to be written down.</summary>
    internal static NotePlace Of(ScreenRect window, ScreenInfo screen) => new(
        screen.Id,
        Units(window.Left - screen.Bounds.Left, screen), Units(window.Top - screen.Bounds.Top, screen),
        Units(window.Width, screen), Units(window.Height, screen));

    /// <summary>Two decimals, which is less than a pixel at any scale, so that putting it back lands on the same one.</summary>
    private static double Units(int pixels, ScreenInfo screen) => Math.Round(pixels / screen.Scale, 2);
}
