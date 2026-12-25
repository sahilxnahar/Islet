// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>
/// Makes a file no bigger than it may be, with as little lost as that takes.
///
/// First a lower quality, because that is hardly seen until it is quite low. Only when that is not
/// enough, and if it is allowed, fewer dots. The picture is decoded once and saved as often as it
/// takes to find out, always from the same dots, so the trying itself costs no quality.
/// </summary>
internal static class SizeSearch
{
    /// <summary>
    /// Below this, blocks and smears are plain to see, and a smaller picture at a better quality
    /// looks better in the same number of bytes.
    /// </summary>
    private const int LowestBeforeShrinking = 60;

    /// <summary>When the picture may not be made smaller, everything down to here is tried.</summary>
    private const int Lowest = 10;

    /// <summary>Good enough that nobody would complain, for finding out how many dots there is room for.</summary>
    private const int Decent = 75;

    internal sealed record Fit(byte[] Bytes, int Width, int Height, int Quality);

    internal static Fit Find(BitmapSource dots, ImageFormat format, long most, int quality, bool mayShrink, Func<BitmapSource, int, byte[]> save, CancellationToken stop)
    {
        var (width, height) = (dots.PixelWidth, dots.PixelHeight);

        byte[] Try(BitmapSource what, int at)
        {
            stop.ThrowIfCancellationRequested();
            return save(what, at);
        }

        var first = Try(dots, quality);
        if (first.Length <= most) return new Fit(first, width, height, quality);

        var smallest = (long)first.Length;
        if (format.HasQuality)
        {
            var floor = Math.Min(quality, mayShrink ? LowestBeforeShrinking : Lowest);
            var lowest = Try(dots, floor);
            if (lowest.Length <= most) return Best(dots, floor, lowest, quality);
            smallest = lowest.Length;
        }

        if (!mayShrink) throw TooBig(smallest);

        // The size of a file goes roughly with the number of dots, so the first guess is close.
        // The best that fits and the smallest that does not close in on each other from there.
        var start = format.HasQuality ? Math.Min(quality, Decent) : quality;
        var length = (double)(format.HasQuality ? Try(dots, start).Length : first.Length);
        var (fits, tooBig) = (0.0, 1.0);
        (byte[] Bytes, BitmapSource Dots)? found = null;
        var scale = Math.Sqrt(most / length) * 0.97;

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var (wide, high) = ((int)Math.Max(1, width * scale), (int)Math.Max(1, height * scale));
            var smaller = Colours.Resized(dots, wide, high);
            var bytes = Try(smaller, start);
            smallest = Math.Min(smallest, bytes.Length);

            if (bytes.Length <= most)
            {
                (fits, found) = (scale, (bytes, smaller));

                // Close enough that nobody sees a difference.
                if (bytes.Length > most * 0.88 || tooBig - fits < 0.01) break;
            }
            else
            {
                tooBig = scale;
                if (wide == 1 && high == 1) break;
            }

            var guess = scale * Math.Sqrt((double)most / bytes.Length) * 0.98;
            scale = guess > fits && guess < tooBig ? guess : (fits + tooBig) / 2;
        }

        if (found is not { } best) throw TooBig(smallest);
        return format.HasQuality ? Best(best.Dots, start, best.Bytes, quality) : new Fit(best.Bytes, best.Dots.PixelWidth, best.Dots.PixelHeight, quality);

        // The highest quality that still fits, between one that does and one that does not.
        Fit Best(BitmapSource what, int fitting, byte[] bytes, int notFitting)
        {
            while (notFitting - fitting > 1)
            {
                var middle = (fitting + notFitting) / 2;
                var trial = Try(what, middle);
                if (trial.Length <= most) (fitting, bytes) = (middle, trial);
                else notFitting = middle;
            }

            return new Fit(bytes, what.PixelWidth, what.PixelHeight, fitting);
        }

        NotDoneException TooBig(long reached) => new(mayShrink
            ? Tr($"cannot be made as small as {FileSize.Of(most)}; {FileSize.Of(reached)} is the least")
            : Tr($"cannot be made as small as {FileSize.Of(most)} without fewer pixels; {FileSize.Of(reached)} is the least"));
    }
}

/// <summary>A number of bytes in words. In thousands, as websites count when they refuse a file.</summary>
internal static class FileSize
{
    internal const int Kilobyte = 1000;

    internal static string Of(long bytes) => bytes switch
    {
        < Kilobyte => Plural(bytes, $"{bytes} byte", $"{bytes} bytes"),
        < Kilobyte * Kilobyte => Tr($"{Math.Ceiling(bytes / (double)Kilobyte):0} KB"),
        _ => Tr($"{bytes / 1e6:0.0} MB"),
    };
}
