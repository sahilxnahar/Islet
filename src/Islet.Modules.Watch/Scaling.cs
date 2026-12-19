// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Watch;

/// <summary>
/// The arithmetic that gets a region onto the screen and a drag back off it.
///
/// All of it is here, in one place, with no WPF and no Direct3D in sight, because
/// it is the part that is wrong in a way nobody notices. A picker that is off by
/// the letterbox margin selects a rectangle a few pixels from the one the user
/// drew, which looks like a slightly wrong crop rather than like a bug, and the
/// only way to see it is to check the numbers.
/// </summary>
internal static class Scaling
{
    /// <summary>
    /// The largest size with the same shape as <paramref name="sourceWidth"/> by
    /// <paramref name="sourceHeight"/> that fits inside the box.
    ///
    /// Never enlarges past the source: a 40-pixel-tall progress bar blown up to fill
    /// a 120-pixel panel is a blurry mess, and the island has the room to show it
    /// small and sharp instead.
    /// </summary>
    public static (double Width, double Height) FitInto(
        double sourceWidth, double sourceHeight, double boxWidth, double boxHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0) return (0, 0);
        if (boxWidth <= 0 || boxHeight <= 0) return (0, 0);

        var scale = Math.Min(boxWidth / sourceWidth, boxHeight / sourceHeight);
        if (scale > 1) scale = 1;

        return (sourceWidth * scale, sourceHeight * scale);
    }

    /// <summary>
    /// Where a point on a displayed still frame lands in the frame's own pixels.
    ///
    /// The picker shows a window's frame shrunk to fit a dialog, so every drag
    /// arrives in the shrunken space and has to be divided back. Points outside the
    /// displayed image clamp to its edges rather than producing coordinates that
    /// are off the frame — someone who drags past the bottom of the picture means
    /// "to the bottom", not "past it".
    /// </summary>
    public static (int X, int Y) ToFramePixels(
        double x, double y, double displayedWidth, double displayedHeight, int frameWidth, int frameHeight)
    {
        if (displayedWidth <= 0 || displayedHeight <= 0) return (0, 0);
        if (frameWidth <= 0 || frameHeight <= 0) return (0, 0);

        var fx = (int)Math.Round(x / displayedWidth * frameWidth);
        var fy = (int)Math.Round(y / displayedHeight * frameHeight);

        return (Math.Clamp(fx, 0, frameWidth), Math.Clamp(fy, 0, frameHeight));
    }

    /// <summary>
    /// The reverse: a frame rectangle drawn back onto the displayed still, so the
    /// picker can show the selection it already holds.
    /// </summary>
    public static (double X, double Y, double Width, double Height) ToDisplay(
        PixelRect rect, double displayedWidth, double displayedHeight, int frameWidth, int frameHeight)
    {
        if (frameWidth <= 0 || frameHeight <= 0) return (0, 0, 0, 0);

        var sx = displayedWidth / frameWidth;
        var sy = displayedHeight / frameHeight;

        return (rect.X * sx, rect.Y * sy, rect.Width * sx, rect.Height * sy);
    }

    /// <summary>
    /// The number of bytes one row of a BGRA image of this width occupies. Four
    /// bytes a pixel, no padding — the staging copy is read row by row from the
    /// Direct3D mapping, which carries its own stride, so this one only has to
    /// describe the compact buffer being written into.
    /// </summary>
    public static int Stride(int width) => width * 4;
}
