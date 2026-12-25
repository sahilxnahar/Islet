// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;

namespace Islet.Modules.Convert;

/// <summary>
/// One of the eight ways a picture can be stored: perhaps with rows and columns exchanged, then
/// perhaps mirrored either way. Cameras store the picture as the sensor saw it and write down which
/// of the eight it is. Turning it by hand is the same thing, so the two are added up and done once.
/// </summary>
/// <param name="Swap">Rows are columns.</param>
/// <param name="FlipX">After that, left is right.</param>
/// <param name="FlipY">After that, top is bottom.</param>
internal readonly record struct Orientation(bool Swap, bool FlipX, bool FlipY)
{
    internal bool IsUpright => this == default;

    /// <summary>The number cameras use, 1 to 8. Anything else is taken as upright.</summary>
    internal static Orientation FromExif(int number) => number switch
    {
        2 => new(false, true, false),
        3 => new(false, true, true),
        4 => new(false, false, true),
        5 => new(true, false, false),
        6 => new(true, true, false),
        7 => new(true, true, true),
        8 => new(true, false, true),
        _ => default,
    };

    internal static Orientation From(Turn turn) => FromExif(turn switch { Turn.Right => 6, Turn.Half => 3, Turn.Left => 8, _ => 1 });

    /// <summary>This one, and the next one on top of it.</summary>
    internal Orientation Then(Orientation next) => new(
        Swap ^ next.Swap,
        (next.Swap ? FlipY : FlipX) ^ next.FlipX,
        (next.Swap ? FlipX : FlipY) ^ next.FlipY);

    /// <summary>Where a part of the picture as it is seen lies in the picture as it is stored.</summary>
    internal Int32Rect ToStored(Int32Rect seen, int seenWidth, int seenHeight)
    {
        var x = FlipX ? seenWidth - seen.X - seen.Width : seen.X;
        var y = FlipY ? seenHeight - seen.Y - seen.Height : seen.Y;
        return Swap ? new Int32Rect(y, x, seen.Height, seen.Width) : new Int32Rect(x, y, seen.Width, seen.Height);
    }
}
