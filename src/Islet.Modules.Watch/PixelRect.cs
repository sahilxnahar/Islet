// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Watch;

/// <summary>
/// A rectangle of a captured frame, in frame pixels, with the origin at the frame's
/// top-left.
///
/// Frame pixels, not screen pixels, and not device-independent units. The window
/// being watched may be on a 150% display while the island is on a 100% one, and it
/// may be moved between the two while a watch is running; a rectangle stored in
/// anything but the capture's own coordinates would quietly point somewhere else
/// the moment that happened.
/// </summary>
internal readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>
    /// Trims the rectangle to what the frame actually contains.
    ///
    /// This is not a nicety. A watch is stored against a window title, and the
    /// window that comes back under that title tomorrow can be any size at all —
    /// smaller, on a different monitor, maximised, or restored to a size the user
    /// chose after the watch was made. Handing a crop box that runs past the edge
    /// of a texture to Direct3D is not a soft failure: CopySubresourceRegion with
    /// an out-of-bounds source box is undefined behaviour, and in practice it
    /// either drops the copy silently or takes the device down.
    ///
    /// Returns an empty rectangle when nothing of it is left, which the caller
    /// reads as "there is nothing to show" rather than as an error.
    /// </summary>
    public static PixelRect Clamp(PixelRect rect, int frameWidth, int frameHeight)
    {
        if (frameWidth <= 0 || frameHeight <= 0) return default;

        // A negative origin is not clamped to zero and left the same size: that
        // would slide the region sideways and show the wrong part of the window.
        // The edge that is off-frame is cut, and the opposite edge stays put.
        var left = Math.Max(0, rect.X);
        var top = Math.Max(0, rect.Y);
        var right = Math.Min(frameWidth, rect.Right);
        var bottom = Math.Min(frameHeight, rect.Bottom);

        if (right <= left || bottom <= top) return default;

        return new PixelRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The rectangle two drag corners describe, in whichever order they were given.
    /// Dragging up and to the left is as valid as dragging down and to the right.
    /// </summary>
    public static PixelRect FromCorners(int x1, int y1, int x2, int y2) => new(
        Math.Min(x1, x2),
        Math.Min(y1, y2),
        Math.Abs(x2 - x1),
        Math.Abs(y2 - y1));
}
