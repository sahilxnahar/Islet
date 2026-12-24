// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>One colour as the screen has it. Nothing on a screen is see-through.</summary>
internal readonly record struct Rgb(byte R, byte G, byte B)
{
    internal static readonly Rgb Black = new(0, 0, 0);

    internal Color ToColor() => Color.FromRgb(R, G, B);
}

/// <summary>
/// A picture as plain bytes: four to a pixel, blue first, no padding. The part of the
/// module that must be right to the pixel works on this and not on anything WPF draws.
/// </summary>
internal sealed class Pixels
{
    internal Pixels(int width, int height, byte[] data)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if (data.Length != width * height * 4) throw new ArgumentException("Not that many pixels.", nameof(data));

        Width = width;
        Height = height;
        Data = data;
    }

    internal int Width { get; }

    internal int Height { get; }

    internal byte[] Data { get; }

    internal int Stride => Width * 4;

    /// <summary>A black picture, which is also what shows where there is no screen.</summary>
    internal static Pixels Blank(int width, int height)
    {
        var made = new Pixels(width, height, new byte[width * height * 4]);
        made.MakeOpaque();
        return made;
    }

    internal static Pixels From(BitmapSource source)
    {
        var plain = source.Format == PixelFormats.Bgr32 || source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);

        var data = new byte[plain.PixelWidth * plain.PixelHeight * 4];
        plain.CopyPixels(data, plain.PixelWidth * 4, 0);

        var made = new Pixels(plain.PixelWidth, plain.PixelHeight, data);
        made.MakeOpaque();
        return made;
    }

    internal Rgb At(int x, int y)
    {
        var at = (y * Stride) + (x * 4);
        return new Rgb(Data[at + 2], Data[at + 1], Data[at]);
    }

    internal void Set(int x, int y, Rgb colour)
    {
        var at = (y * Stride) + (x * 4);
        Data[at] = colour.B;
        Data[at + 1] = colour.G;
        Data[at + 2] = colour.R;
        Data[at + 3] = 255;
    }

    /// <summary>Overwrites every pixel of an area. What was there is not kept anywhere.</summary>
    internal void Fill(ScreenRect area, Rgb colour)
    {
        for (var y = Math.Max(0, area.Top); y < Math.Min(Height, area.Bottom); y++)
        {
            for (var x = Math.Max(0, area.Left); x < Math.Min(Width, area.Right); x++) Set(x, y, colour);
        }
    }

    internal BitmapSource ToBitmap()
    {
        var made = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, Data, Stride);
        made.Freeze();
        return made;
    }

    /// <summary>GDI leaves the fourth byte at nought, which some programs read as invisible.</summary>
    internal void MakeOpaque()
    {
        for (var i = 3; i < Data.Length; i += 4) Data[i] = 255;
    }
}
