// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>What the numbers of a picture mean as colours.</summary>
internal static class Colours
{
    internal static bool HasAlpha(BitmapSource picture) =>
        IsAlphaFormat(picture.Format) || picture.Palette?.Colors.Any(static c => c.A < 255) == true;

    private static bool IsAlphaFormat(PixelFormat format) =>
        format == PixelFormats.Bgra32 || format == PixelFormats.Pbgra32 || format == PixelFormats.Rgba64 ||
        format == PixelFormats.Prgba64 || format == PixelFormats.Rgba128Float || format == PixelFormats.Prgba128Float;

    /// <summary>Printing colours. Hardly anything but a printer's own programs shows them right.</summary>
    internal static bool IsForPrint(BitmapSource picture) => picture.Format == PixelFormats.Cmyk32;

    /// <summary>The kind of colour a profile is about, from its head: "RGB ", "GRAY" or "CMYK".</summary>
    internal static string KindOf(ColorContext profile)
    {
        try
        {
            using var stream = profile.OpenProfileStream();
            var head = new byte[20];
            stream.ReadExactly(head);
            return System.Text.Encoding.ASCII.GetString(head, 16, 4);
        }
        catch (Exception ex) when (IsBadProfile(ex))
        {
            return "";
        }
    }

    /// <summary>The picture's profile, or null. Never a reason to give up on the picture.</summary>
    internal static ColorContext? ProfileOf(BitmapFrame frame, Stream file, PictureParts parts)
    {
        // Windows also makes one up from a word in the camera's notes, and says "ordinary" when the
        // camera said "Adobe RGB". Only what is really in the file is good enough to be passed on.
        if (parts.Kind is FileKind.Jpeg or FileKind.Png or FileKind.WebP && !parts.Parts.Any(static p => p.Kind == PartKind.Profile)) return null;

        try
        {
            return frame.ColorContexts is { Count: > 0 } profiles ? profiles[0] : null;
        }
        catch (Exception ex) when (IsBadProfile(ex))
        {
            // Windows also looks for one in the notes of editing programs, and when it cannot make
            // sense of those it reports a fault instead of the profile that is in the file.
            Core.Log.Write($"convert: Windows could not find the colour profile ({ex.GetType().Name})");
        }

        var pieces = parts.Parts.Where(static p => p.Kind == PartKind.Profile).ToArray();
        if (parts.Kind != FileKind.Jpeg || pieces.Length == 0) return null;

        // WPF takes a profile only out of a file. So it gets one, in memory: a picture of one dot.
        using var profile = new MemoryStream();
        foreach (var piece in pieces) profile.Write(PictureParts.Take(file, piece.Body, (int)piece.BodyLength));
        try
        {
            using var small = new MemoryStream(DetailRemover.OneDot(profile.ToArray()));
            return BitmapDecoder.Create(small, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0].ColorContexts is { Count: > 0 } found ? found[0] : null;
        }
        catch (Exception ex) when (IsBadProfile(ex))
        {
            Core.Log.Write($"convert: a colour profile could not be read ({ex.GetType().Name})");
            return null;
        }
    }

    /// <summary>All the ways in which WPF says that it cannot make sense of a profile.</summary>
    private static bool IsBadProfile(Exception ex) => ex is IOException or FormatException or NotSupportedException or ArgumentException or
        InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException;

    internal static byte[] Bytes(ColorContext profile)
    {
        using var stream = profile.OpenProfileStream();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>
    /// The same colours in the numbers every screen and program understands. For printing colours,
    /// and for files that have no room for a profile.
    /// </summary>
    internal static BitmapSource ToOrdinary(BitmapSource picture, ColorContext? profile)
    {
        var format = HasAlpha(picture) ? PixelFormats.Bgra32 : PixelFormats.Bgr24;
        if (profile is null) return As(picture, format);

        try
        {
            // A palette's colours are looked up first; only dots can be converted.
            var source = picture.Palette is null ? picture : As(picture, format);
            var converted = new ColorConvertedBitmap(source, profile, new ColorContext(PixelFormats.Bgra32), format);
            converted.Freeze();
            return converted;
        }
        catch (Exception ex) when (IsBadProfile(ex))
        {
            // A profile that is damaged, or is about other colours than the picture has.
            Core.Log.Write($"convert: a colour profile could not be used ({ex.GetType().Name})");
            return As(picture, format);
        }
    }

    internal static BitmapSource As(BitmapSource picture, PixelFormat format) =>
        picture.Format == format ? picture : new FormatConvertedBitmap(picture, format, null, 0);

    /// <summary>
    /// The nearest way of storing it that can be changed: a whole number of bytes for a dot, each
    /// dot with its own colour. Sixteen bits stay sixteen bits.
    /// </summary>
    internal static BitmapSource Workable(BitmapSource picture)
    {
        var format = picture.Format;
        if (format == PixelFormats.Bgr24 || format == PixelFormats.Bgra32 || format == PixelFormats.Gray8 || format == PixelFormats.Gray16 ||
            format == PixelFormats.Rgb48 || format == PixelFormats.Rgba64) return picture;

        if (format == PixelFormats.Rgb24 || format == PixelFormats.Bgr32) return As(picture, PixelFormats.Bgr24);
        if (format == PixelFormats.Prgba64) return As(picture, PixelFormats.Rgba64);
        if (format == PixelFormats.BlackWhite || format == PixelFormats.Gray2 || format == PixelFormats.Gray4) return As(picture, PixelFormats.Gray8);
        return As(picture, HasAlpha(picture) ? PixelFormats.Bgra32 : PixelFormats.Bgr24);
    }

    /// <summary>
    /// Resized by averaging. What can be seen through is multiplied in first: otherwise the colour
    /// hidden under a transparent edge, usually black, leaks into the edge.
    /// </summary>
    internal static BitmapSource Resized(BitmapSource picture, int width, int height)
    {
        var format = picture.Format;

        // Windows would make eight bits of sixteen here, but not when there is a fourth number.
        if (format == PixelFormats.Rgb48) picture = As(picture, PixelFormats.Rgba64);
        var isSeeThrough = format == PixelFormats.Bgra32 || format == PixelFormats.Rgba64;
        if (isSeeThrough) picture = As(picture, format == PixelFormats.Bgra32 ? PixelFormats.Pbgra32 : PixelFormats.Prgba64);

        BitmapSource resized = new TransformedBitmap(picture,
            new ScaleTransform((double)width / picture.PixelWidth, (double)height / picture.PixelHeight));
        return As(resized, format);
    }
}
