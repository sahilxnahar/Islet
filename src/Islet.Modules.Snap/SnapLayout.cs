// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Snap;

/// <summary>
/// The arithmetic, with no Win32 in it: given a work area and a position, where
/// does the window go.
///
/// Kept separate from <see cref="WindowSnapper"/> because this is the part that
/// has to be exactly right — a half that is one pixel short leaves a seam down
/// the middle of the screen — and the part that can be checked without a window.
/// </summary>
internal static class SnapLayout
{
    /// <summary>
    /// The target rectangle for a position inside <paramref name="work"/>.
    ///
    /// Divisions are done as "the left piece gets the floor, the right piece gets
    /// the remainder", so two halves always add back up to the full width even
    /// when it is odd. Rounding each piece independently is what produces the
    /// one-pixel seam.
    /// </summary>
    internal static NativeMethods.Rect For(SnapPosition position, NativeMethods.Rect work, int gap)
    {
        var l = work.Left;
        var t = work.Top;
        var w = work.Width;
        var h = work.Height;

        var halfW = w / 2;
        var halfH = h / 2;
        var oneThird = w / 3;
        var twoThirds = w * 2 / 3;

        var rect = position switch
        {
            SnapPosition.LeftHalf => Make(l, t, halfW, h),
            SnapPosition.RightHalf => Make(l + halfW, t, w - halfW, h),
            SnapPosition.TopHalf => Make(l, t, w, halfH),
            SnapPosition.BottomHalf => Make(l, t + halfH, w, h - halfH),

            SnapPosition.TopLeftQuarter => Make(l, t, halfW, halfH),
            SnapPosition.TopRightQuarter => Make(l + halfW, t, w - halfW, halfH),
            SnapPosition.BottomLeftQuarter => Make(l, t + halfH, halfW, h - halfH),
            SnapPosition.BottomRightQuarter => Make(l + halfW, t + halfH, w - halfW, h - halfH),

            SnapPosition.LeftThird => Make(l, t, oneThird, h),
            SnapPosition.CentreThird => Make(l + oneThird, t, twoThirds - oneThird, h),
            SnapPosition.RightThird => Make(l + twoThirds, t, w - twoThirds, h),
            SnapPosition.LeftTwoThirds => Make(l, t, twoThirds, h),
            SnapPosition.RightTwoThirds => Make(l + oneThird, t, w - oneThird, h),

            SnapPosition.Maximise => work,

            // Centre and Restore depend on the window, not only the work area, and
            // are handled by the snapper. Falling back to the whole work area here
            // would be a silent maximise, so refuse instead.
            _ => throw new ArgumentOutOfRangeException(
                nameof(position),
                string.Format(CultureInfo.InvariantCulture, "{0} has no work-area-only rectangle", position)),
        };

        return gap > 0 ? Deflate(rect, gap) : rect;
    }

    /// <summary>
    /// Centred inside the work area at its current size, shrunk to fit if the
    /// window is larger than the monitor it is being centred on.
    /// </summary>
    internal static NativeMethods.Rect Centred(NativeMethods.Rect work, int width, int height)
    {
        var w = Math.Min(width, work.Width);
        var h = Math.Min(height, work.Height);

        return Make(work.Left + ((work.Width - w) / 2), work.Top + ((work.Height - h) / 2), w, h);
    }

    /// <summary>
    /// Pulls every edge in by <paramref name="gap"/>, outer edges included, so a
    /// gap of 8 leaves 16 between neighbours and 8 against the screen edge rather
    /// than a row of windows glued to the bezel. Never shrinks a side past 1px.
    /// </summary>
    private static NativeMethods.Rect Deflate(NativeMethods.Rect rect, int gap)
    {
        var w = Math.Max(1, rect.Width - (gap * 2));
        var h = Math.Max(1, rect.Height - (gap * 2));

        return Make(rect.Left + gap, rect.Top + gap, w, h);
    }

    private static NativeMethods.Rect Make(int x, int y, int width, int height) =>
        new() { Left = x, Top = y, Right = x + width, Bottom = y + height };
}
