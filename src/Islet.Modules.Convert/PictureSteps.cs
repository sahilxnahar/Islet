// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;

namespace Islet.Modules.Convert;

/// <summary>How big the new picture is.</summary>
internal enum ResizeBy { Nothing, LongestSide, Width, Height, Fit, Percent }

/// <param name="First">Pixels, or percent. The width, for <see cref="ResizeBy.Fit"/>.</param>
/// <param name="Second">The height, for <see cref="ResizeBy.Fit"/>.</param>
internal sealed record Resize(ResizeBy By, int First = 0, int Second = 0, bool MayEnlarge = false)
{
    internal static Resize Nothing { get; } = new(ResizeBy.Nothing);
}

internal enum Shape { AsItIs, Square, FourByThree, SixteenByNine }

internal enum Turn { None, Right, Half, Left }

internal enum MarkPlace { TopLeft, Top, TopRight, Left, Middle, Right, BottomLeft, Bottom, BottomRight }

/// <param name="Text">Used when there is no picture.</param>
/// <param name="Size">How much of the picture's width it may take, in percent.</param>
/// <param name="Strength">100 is solid, 0 cannot be seen.</param>
internal sealed record Mark(string Text, string? PicturePath, MarkPlace Place, int Size, int Strength);

/// <summary>
/// What is done to a picture on its way through. Whatever is chosen, it is done in one order:
/// upright, turned, cropped, resized, marked, saved. Cropping before resizing means a size asked
/// for is the size that comes out; marking last means the mark is never blurred by the resizing.
/// </summary>
internal sealed record PictureSteps
{
    internal static PictureSteps Nothing { get; } = new();

    internal Turn Turn { get; init; }
    internal Shape Shape { get; init; }
    internal Resize Resize { get; init; } = Resize.Nothing;
    internal Mark? Mark { get; init; }

    /// <summary>The most bytes a new file may have, or 0.</summary>
    internal long MostBytes { get; init; }

    /// <summary>Whether the picture may be made smaller when a lower quality is not enough.</summary>
    internal bool MayShrink { get; init; } = true;

    internal bool RemoveDetails { get; init; }
}

/// <summary>The sizes that come out of the steps. Arithmetic only, so that it can be checked on its own.</summary>
/// <param name="Crop">The part that is kept, in the picture as it is seen, after turning.</param>
internal sealed record PicturePlan(Int32Rect Crop, int Width, int Height, bool Crops, bool Resizes)
{
    /// <param name="width">Of the picture as it is seen: upright, and turned as asked.</param>
    /// <param name="height">The same.</param>
    /// <param name="steps">What was asked for.</param>
    internal static PicturePlan For(int width, int height, PictureSteps steps)
    {
        var crop = CropTo(width, height, steps.Shape);
        var (wide, high) = ResizeTo(crop.Width, crop.Height, steps.Resize);
        return new PicturePlan(crop, wide, high,
            crop.Width != width || crop.Height != height,
            wide != crop.Width || high != crop.Height);
    }

    /// <summary>
    /// The middle of the picture in the shape asked for. A tall picture gets a tall 4:3, which is
    /// what a camera calls it too: cutting a portrait down to a wide strip is nobody's wish.
    /// </summary>
    private static Int32Rect CropTo(int width, int height, Shape shape)
    {
        var (long_, short_) = shape switch
        {
            Shape.Square => (1, 1),
            Shape.FourByThree => (4, 3),
            Shape.SixteenByNine => (16, 9),
            _ => (0, 0),
        };
        if (long_ == 0) return new Int32Rect(0, 0, width, height);

        var (across, down) = width >= height ? (long_, short_) : (short_, long_);
        var (wide, high) = (width, height);
        if ((long)width * down > (long)height * across) wide = AtLeastOne((double)height * across / down);
        else high = AtLeastOne((double)width * down / across);

        wide = Math.Min(wide, width);
        high = Math.Min(high, height);
        return new Int32Rect((width - wide) / 2, (height - high) / 2, wide, high);
    }

    private static (int Width, int Height) ResizeTo(int width, int height, Resize resize)
    {
        var scale = resize.By switch
        {
            ResizeBy.LongestSide when resize.First > 0 => (double)resize.First / Math.Max(width, height),
            ResizeBy.Width when resize.First > 0 => (double)resize.First / width,
            ResizeBy.Height when resize.First > 0 => (double)resize.First / height,
            ResizeBy.Fit when resize.First > 0 || resize.Second > 0 => Math.Min(
                resize.First > 0 ? (double)resize.First / width : double.MaxValue,
                resize.Second > 0 ? (double)resize.Second / height : double.MaxValue),
            ResizeBy.Percent when resize.First > 0 => resize.First / 100.0,
            _ => 1,
        };

        // Making a small picture bigger adds nothing but blur, so it has to be asked for.
        if (scale > 1 && !resize.MayEnlarge) scale = 1;
        return scale == 1 ? (width, height) : (AtLeastOne(width * scale), AtLeastOne(height * scale));
    }

    private static int AtLeastOne(double size) => (int)Math.Clamp(Math.Round(size), 1, int.MaxValue / 2);
}
