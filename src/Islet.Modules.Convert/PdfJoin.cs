// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO.Compression;
using System.Windows.Media;

namespace Islet.Modules.Convert;

/// <summary>Pictures into one PDF.</summary>
internal static class PdfJoin
{
    /// <summary>Adds one picture as a page and says what page that is. Throws when it cannot be used, and then adds nothing.</summary>
    internal static ConvertOutcome Add(PdfWriter pdf, string source, ConvertOptions options, CancellationToken stop)
    {
        using var picture = Picture.Open(source);
        var plan = PictureMaker.PlanFor(picture, options.Steps);
        var page = PdfPage.For(plan.Width, plan.Height, options.Pdf.Paper, options.Pdf.Margin);

        // Nothing goes into the file until the picture is known to be good: a page cannot be
        // taken back.
        using var finished = PhotoAsItIs(picture, options.Steps, plan) is { } photo
            ? Used(photo)
            : FromDots(picture, options, plan, stop);
        stop.ThrowIfCancellationRequested();
        pdf.Add(finished.Picture, page);

        var notes = Tr($"page {pdf.PageCount}");
        if (picture.FrameCount > 1) notes += "; " + Tr($"first frame of {picture.FrameCount}");
        if (!picture.Details.IsWhole) notes += "; " + Tr("the file breaks off, so part of the picture may be missing");
        return ConvertOutcome.Success(source, null, plan.Width, plan.Height, notes);
    }

    private sealed class Ready(PdfPicture picture, IDisposable? holds) : IDisposable
    {
        internal PdfPicture Picture => picture;

        public void Dispose() => holds?.Dispose();
    }

    private static Ready Used(PdfPicture photo) => new(photo, null);

    /// <summary>
    /// A PDF can hold a JPEG just as it is, and the page can turn it. So a photo goes in without
    /// being decoded and saved again, and without its private details, which nobody would think to
    /// look for in there.
    /// </summary>
    private static PdfPicture? PhotoAsItIs(Picture picture, PictureSteps steps, PicturePlan plan)
    {
        if (picture.Parts is not { Kind: FileKind.Jpeg, IsWhole: true } parts || plan.Crops || plan.Resizes || steps.Mark is not null) return null;

        var isGrey = picture.Dots.Format == PixelFormats.Gray8;
        if (!isGrey && picture.Dots.Format != PixelFormats.Bgr24 && picture.Dots.Format != PixelFormats.Bgr32) return null;

        var profile = picture.Profile is { } its && Colours.KindOf(its) == (isGrey ? "GRAY" : "RGB ") ? Colours.Bytes(its) : null;
        PictureJob.DecodesOrThrows(picture);

        return new PdfPicture(picture.Dots.PixelWidth, picture.Dots.PixelHeight, IsJpeg: true, isGrey, profile,
            picture.Orientation.Then(Orientation.From(steps.Turn)),
            to => DetailRemover.Copy(picture.File, to, parts, new PictureDetails(), keepProfile: false));
    }

    private static Ready FromDots(Picture picture, ConvertOptions options, PicturePlan plan, CancellationToken stop)
    {
        // On white, because that is what a page is.
        var finished = PictureMaker.Make(picture, options.Steps, plan, onWhite: true, keepsProfile: true, isOften: true, stop);
        try
        {
            var dots = finished.Dots;
            var isGrey = dots.Format == PixelFormats.Gray8 || dots.Format == PixelFormats.Gray16;
            var profile = finished.Profile is { } its && Colours.KindOf(its) == (isGrey ? "GRAY" : "RGB ") ? its : null;
            var bytes = profile is null ? null : Colours.Bytes(profile);
            var (width, height) = (dots.PixelWidth, dots.PixelHeight);

            // Screenshots and scanned text squeeze down to almost nothing without losing anything,
            // and a JPEG would put smudges round every letter. A photo would hardly squeeze at all.
            // Which of the two it is, the squeezing itself shows.
            if (!picture.IsLossy && Squeezed(dots, isGrey, stop) is { } rows)
                return new Ready(new PdfPicture(width, height, IsJpeg: false, isGrey, bytes, default, to => rows.WriteTo(to)), finished);

            var photo = new MemoryStream();
            var jpeg = Formats.Writable.First(static f => f.ContainerFormat == Formats.Jpeg);
            PictureMaker.Write(photo, Colours.As(dots, isGrey ? PixelFormats.Gray8 : PixelFormats.Bgr24), null, jpeg, options.Quality);
            return new Ready(new PdfPicture(width, height, IsJpeg: true, isGrey, bytes, default, to => photo.WriteTo(to)), finished);
        }
        catch
        {
            finished.Dispose();
            throw;
        }
    }

    /// <summary>Null when it comes to more than half a byte a dot, which is where a photo starts.</summary>
    private static MemoryStream? Squeezed(System.Windows.Media.Imaging.BitmapSource dots, bool isGrey, CancellationToken stop)
    {
        using var rows = Pixels.From(Colours.As(dots, isGrey ? PixelFormats.Gray8 : PixelFormats.Bgr24));
        var most = Math.Max(1 << 17, (long)rows.Width * rows.Height / 2);
        var step = rows.Step;
        var made = new MemoryStream();
        using (var squeeze = new ZLibStream(made, CompressionLevel.Optimal, leaveOpen: true))
        {
            var above = new byte[rows.Width * step];
            var now = new byte[rows.Width * step];
            var line = new byte[1 + (rows.Width * step)];
            for (var y = 0; y < rows.Height; y++)
            {
                rows.RowBytes(y).CopyTo(now);
                if (!isGrey)
                {
                    for (var x = 0; x < now.Length; x += 3) (now[x], now[x + 2]) = (now[x + 2], now[x]);
                }

                // Each row as its difference to the one above, which for most of a page is nothing.
                line[0] = 2;
                for (var i = 0; i < now.Length; i++) line[i + 1] = (byte)(now[i] - above[i]);
                squeeze.Write(line);
                (above, now) = (now, above);

                if ((y & 63) != 0) continue;
                stop.ThrowIfCancellationRequested();
                if (made.Length > most) return null;
            }
        }

        return made.Length > most ? null : made;
    }
}
