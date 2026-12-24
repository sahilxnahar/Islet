// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Preview;

/// <summary>Pictures, by whatever Windows can decode. HEIC and WebP come with free extensions from the Store.</summary>
internal static class Pictures
{
    /// <summary>
    /// A picture of a few kilobytes can say that it is a hundred thousand pixels wide. Drawing it
    /// small still means working through all of them.
    /// </summary>
    internal const long MostPixels = 400_000_000;

    private const int NoCodec = unchecked((int)0x88982F50);

    private static readonly Guid Jpeg = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    private static readonly Guid Tiff = new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3");

    internal static Content Load(Facts facts, int box, CancellationToken stop)
    {
        using var stream = new LetGoStream(facts.Path, stop);
        try
        {
            return Load(stream, box, stop);
        }
        catch (NotSupportedException ex) when (ex.InnerException?.HResult == NoCodec || ex.HResult == NoCodec)
        {
            throw new NotShownException(facts.Ending is ".heic" or ".heif" or ".hif" or ".avif" or ".webp" or ".jxl"
                ? Tr("Windows cannot read this kind of picture yet. A free extension from the Microsoft Store adds it.")
                : Tr("Windows does not know this kind of picture. It may be damaged, or not be what its name says."));
        }
    }

    private static PictureContent Load(LetGoStream stream, int box, CancellationToken stop)
    {
        // Only the size and the way up, at first. No pixels.
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        var frame = decoder.Frames[0];

        // An .ico holds the same picture in several sizes.
        if (decoder.CodecInfo?.FileExtensions.Contains(".ico", StringComparison.OrdinalIgnoreCase) == true)
            frame = decoder.Frames.MaxBy(static f => f.PixelWidth) ?? frame;

        int width = frame.PixelWidth, height = frame.PixelHeight;
        if ((long)width * height > MostPixels) throw new NotShownException(Tr($"This picture is {width} × {height}, which is too large to draw here."));

        // Phones store a picture as the sensor saw it, with a note of which way up. The HEIF
        // decoder follows the note itself.
        var container = decoder.CodecInfo?.ContainerFormat ?? Guid.Empty;
        var turned = container == Jpeg || container == Tiff ? WayUp(frame) : 0;
        stop.ThrowIfCancellationRequested();

        BitmapSource picture;
        if (decoder.Frames.Count > 1 && frame != decoder.Frames[0])
        {
            picture = new CachedBitmap(frame, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        else
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;

            // Shrunk while it is decoded, so a photo of forty megapixels never exists in memory.
            if (width >= height && width > box) image.DecodePixelWidth = box;
            else if (height > box) image.DecodePixelHeight = box;

            stream.Position = 0;
            image.StreamSource = stream;
            image.EndInit();
            picture = image;
        }

        picture.Freeze();
        if (turned > 1) picture = Turn(picture, turned);
        if (turned >= 5) (width, height) = (height, width);

        return new PictureContent(picture)
        {
            About = Tr($"{width} × {height} pixels"),
            Note = decoder.Frames.Count > 1 && container == new Guid("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5")
                ? Tr("This picture moves. Only the first moment of it is shown.")
                : "",
        };
    }

    private static int WayUp(BitmapFrame frame)
    {
        foreach (var query in (string[])["/app1/ifd/{ushort=274}", "/ifd/{ushort=274}"])
        {
            try
            {
                if (frame.Metadata is BitmapMetadata metadata && metadata.GetQuery(query) is ushort way and <= 8) return way;
            }
            catch (Exception)
            {
                // Not there, or damaged. Then it is the way it is.
            }
        }

        return 0;
    }

    /// <summary>The eight ways a camera can be held. Mirrored first and turned after, or half of them come out on their side.</summary>
    private static CachedBitmap Turn(BitmapSource picture, int way)
    {
        var (mirrored, degrees) = way switch
        {
            2 => (true, 0),
            3 => (false, 180),
            4 => (true, 180),
            5 => (true, 270),
            6 => (false, 90),
            7 => (true, 90),
            _ => (false, 270),
        };

        if (mirrored) picture = new TransformedBitmap(picture, new ScaleTransform(-1, 1));
        if (degrees != 0) picture = new TransformedBitmap(picture, new RotateTransform(degrees));
        var kept = new CachedBitmap(picture, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        kept.Freeze();
        return kept;
    }
}
