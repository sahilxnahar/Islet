// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>
/// Turns one image file into another, using nothing but the codecs Windows already
/// has. No bundled binary, nothing downloaded, nothing on the network — which is
/// also why the list of formats is whatever <see cref="Formats"/> found.
/// </summary>
internal static class ImageConversion
{
    // The two containers whose EXIF block WIC will both read and write back.
    private static readonly Guid JpegContainer = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    private static readonly Guid TiffContainer = new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3");

    /// <summary>Pixel formats that carry an alpha channel of their own.</summary>
    private static readonly PixelFormat[] AlphaFormats =
    [
        PixelFormats.Bgra32, PixelFormats.Pbgra32,
        PixelFormats.Rgba64, PixelFormats.Prgba64,
        PixelFormats.Rgba128Float, PixelFormats.Prgba128Float,
    ];

    /// <summary>
    /// Convert a single file. Runs on a worker thread: every WPF imaging object it
    /// makes stays on that thread and is frozen before anything else sees it.
    /// </summary>
    public static ConvertOutcome Run(string source, ImageFormat target, ConvertOptions options)
    {
        var started = DateTime.UtcNow;

        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);

        // OnLoad reads the whole image now and lets go of the stream, so the source
        // file is not held open while the rest of the batch runs — and so a file the
        // user drags from a USB stick does not fail halfway through.
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0)
        {
            throw new InvalidOperationException("the file holds no image");
        }

        var frame = decoder.Frames[0];
        var multiFrame = decoder.Frames.Count > 1;

        BitmapSource image = frame;
        image = ApplyExifOrientation(image, frame, decoder.CodecInfo?.ContainerFormat ?? Guid.Empty);
        image = ApplyLimit(image, options.MaxWidth, options.MaxHeight);

        var encoder = BitmapEncoder.Create(target.ContainerFormat);
        ApplyQuality(encoder, options.Quality);

        // A JPEG has no alpha channel. Handing it a transparent PNG gives black
        // where the transparency was, which looks like corruption; white is what
        // every other tool does and what people expect.
        if (encoder is JpegBitmapEncoder && HasAlpha(image))
        {
            image = FlattenOntoWhite(image);
        }

        var metadata = MetadataFor(frame, decoder, target);
        encoder.Frames.Add(BitmapFrame.Create(image, null, metadata, null));

        var destination = Destination(source, target, options);
        using (var output = CreateNew(destination, out var actual))
        {
            try
            {
                encoder.Save(output);
            }
            catch (Exception ex) when (metadata is not null)
            {
                // A codec can accept a metadata block at Create time and still refuse
                // it at Save. Losing the camera's notes is a far smaller loss than
                // losing the conversion, so try again with the pixels alone.
                Core.Log.Write($"convert: retried without metadata ({ex.GetType().Name})");

                output.SetLength(0);
                output.Position = 0;

                var plain = BitmapEncoder.Create(target.ContainerFormat);
                ApplyQuality(plain, options.Quality);
                plain.Frames.Add(BitmapFrame.Create(image));
                plain.Save(output);
            }

            destination = actual;
        }

        var note = multiFrame
            ? $"first frame of {decoder.Frames.Count}"
            : string.Empty;

        return ConvertOutcome.Success(
            source, destination, image.PixelWidth, image.PixelHeight,
            DateTime.UtcNow - started, note);
    }

    /// <summary>
    /// Bake the EXIF orientation into the pixels.
    ///
    /// A phone photo is almost always stored sideways with a tag saying which way up
    /// it belongs; WPF hands back the stored pixels and leaves the tag to the viewer.
    /// Convert that straight to PNG and the picture comes out rotated, because PNG
    /// has nowhere to put the tag. Rotating here means the output is right way up in
    /// anything that opens it.
    ///
    /// Only the containers whose decoders are known to leave the tag alone are
    /// rotated. The HEIF decoder applies it itself, and rotating twice is worse than
    /// not rotating at all.
    /// </summary>
    private static BitmapSource ApplyExifOrientation(BitmapSource image, BitmapFrame frame, Guid container)
    {
        if (container != JpegContainer && container != TiffContainer) return image;

        var orientation = ReadOrientation(frame);
        if (orientation is <= 1 or > 8) return image;

        // EXIF numbers the eight ways a sensor can be held. Four of them are a plain
        // turn; the other four are a turn plus a mirror, which is what a front-facing
        // camera produces.
        var (mirrored, degrees) = orientation switch
        {
            2 => (true, 0d),
            3 => (false, 180d),
            4 => (true, 180d),
            5 => (true, 270d),
            6 => (false, 90d),
            7 => (true, 90d),
            8 => (false, 270d),
            _ => (false, 0d),
        };

        // Mirror first, then turn: the other order lands four of the eight cases on
        // their side.
        if (mirrored) image = Apply(image, new ScaleTransform(-1, 1));
        if (degrees != 0) image = Apply(image, new RotateTransform(degrees));

        return image;
    }

    private static int ReadOrientation(BitmapFrame frame)
    {
        if (frame.Metadata is not BitmapMetadata metadata) return 0;

        // The same tag lives at different paths depending on the container, and
        // asking for a path a file does not have throws rather than returning null.
        foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
        {
            try
            {
                if (metadata.GetQuery(query) is ushort value) return value;
            }
            catch (Exception)
            {
                // Not present in this file; try the next spelling.
            }
        }

        return 0;
    }

    private static TransformedBitmap Apply(BitmapSource image, Transform transform)
    {
        var result = new TransformedBitmap(image, transform);
        result.Freeze();
        return result;
    }

    /// <summary>
    /// Shrink to fit inside the given box, keeping the shape. Never enlarges: asking
    /// for a 4000 px limit on a 600 px picture should leave it at 600, not invent
    /// detail that was never there.
    /// </summary>
    private static BitmapSource ApplyLimit(BitmapSource image, int maxWidth, int maxHeight)
    {
        if (maxWidth <= 0 && maxHeight <= 0) return image;

        var scaleX = maxWidth > 0 ? (double)maxWidth / image.PixelWidth : double.MaxValue;
        var scaleY = maxHeight > 0 ? (double)maxHeight / image.PixelHeight : double.MaxValue;
        var scale = Math.Min(scaleX, scaleY);

        if (scale >= 1) return image;

        return Apply(image, new ScaleTransform(scale, scale));
    }

    private static void ApplyQuality(BitmapEncoder encoder, int quality)
    {
        var clamped = Math.Clamp(quality, 1, 100);

        switch (encoder)
        {
            case JpegBitmapEncoder jpeg:
                jpeg.QualityLevel = clamped;
                break;
            case WmpBitmapEncoder wmp:
                wmp.ImageQualityLevel = clamped / 100f;
                break;
            default:
                // Lossless format: quality is not a knob it has.
                break;
        }
    }

    private static bool HasAlpha(BitmapSource image)
    {
        if (AlphaFormats.Contains(image.Format)) return true;

        // An indexed image is transparent only if some entry in its palette is.
        return image.Palette?.Colors.Any(c => c.A < 255) == true;
    }

    private static RenderTargetBitmap FlattenOntoWhite(BitmapSource image)
    {
        var dpiX = image.DpiX > 0 ? image.DpiX : 96;
        var dpiY = image.DpiY > 0 ? image.DpiY : 96;

        // RenderTargetBitmap works in device-independent units, so the rectangle has
        // to be the pixel size scaled back to 96 dpi or a 300 dpi scan comes out
        // cropped.
        var width = image.PixelWidth * 96.0 / dpiX;
        var height = image.PixelHeight * 96.0 / dpiY;

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            context.DrawImage(image, new Rect(0, 0, width, height));
        }

        var target = new RenderTargetBitmap(
            image.PixelWidth, image.PixelHeight, dpiX, dpiY, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>
    /// Carry the camera's own metadata across, but only between JPEGs or between
    /// TIFFs. Those two have a metadata model WIC will write back; a PNG's text
    /// chunks or a HEIF's boxes are a different shape, and handing a copied block to
    /// the wrong encoder makes Save throw rather than drop it.
    /// </summary>
    private static BitmapMetadata? MetadataFor(BitmapFrame frame, BitmapDecoder decoder, ImageFormat target)
    {
        var container = decoder.CodecInfo?.ContainerFormat;
        if (container != target.ContainerFormat) return null;
        if (container != JpegContainer && container != TiffContainer) return null;
        if (frame.Metadata is not BitmapMetadata source) return null;

        try
        {
            var copy = source.Clone();

            // The rotation is in the pixels now. Leaving the old tag behind would
            // have every viewer turn the picture a second time.
            try
            {
                copy.SetQuery("/app1/ifd/{ushort=274}", (ushort)1);
            }
            catch (Exception)
            {
                // No EXIF block to write into; the copy is still worth keeping.
            }

            return copy;
        }
        catch (Exception ex)
        {
            Core.Log.Write($"convert: metadata not copied ({ex.GetType().Name})");
            return null;
        }
    }

    private static string Destination(string source, ImageFormat target, ConvertOptions options)
    {
        var directory = options.OutputDirectory ?? Path.GetDirectoryName(source) ?? ".";
        var name = Path.GetFileNameWithoutExtension(source);
        return Path.Combine(directory, name + target.Extension);
    }

    /// <summary>
    /// Open the output for writing without ever destroying a file that is already
    /// there. CreateNew is what makes that a promise rather than a hope: File.Exists
    /// followed by a write has a gap in the middle, and the gap is exactly where a
    /// batch converting many files into one folder loses someone's work.
    /// </summary>
    public static FileStream CreateNew(string preferred, out string actual)
    {
        var directory = Path.GetDirectoryName(preferred);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var stem = Path.Combine(
            directory ?? ".", Path.GetFileNameWithoutExtension(preferred));
        var extension = Path.GetExtension(preferred);

        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var candidate = attempt == 0
                ? preferred
                : string.Create(CultureInfo.InvariantCulture, $"{stem} ({attempt}){extension}");

            try
            {
                var stream = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                actual = candidate;
                return stream;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                // Taken. Try the next number.
            }
        }

        throw new IOException($"a thousand files are already named like {Path.GetFileName(preferred)}");
    }
}
