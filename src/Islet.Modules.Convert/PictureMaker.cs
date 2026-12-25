// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>A picture that has been through the steps and is ready to be saved, as often as it takes.</summary>
internal sealed class Finished(BitmapSource dots, Pixels? memory, ColorContext? profile) : IDisposable
{
    internal BitmapSource Dots => dots;

    internal ColorContext? Profile => profile;

    public void Dispose() => memory?.Dispose();
}

/// <summary>Takes a picture through the steps, and writes it down.</summary>
internal static class PictureMaker
{
    /// <summary>What the steps come to for this picture.</summary>
    internal static PicturePlan PlanFor(Picture picture, PictureSteps steps)
    {
        var (width, height) = SeenSize(picture, steps);
        return PicturePlan.For(width, height, steps);
    }

    private static (int Width, int Height) SeenSize(Picture picture, PictureSteps steps)
    {
        var how = picture.Orientation.Then(Orientation.From(steps.Turn));
        return how.Swap ? (picture.Dots.PixelHeight, picture.Dots.PixelWidth) : (picture.Dots.PixelWidth, picture.Dots.PixelHeight);
    }

    /// <param name="picture">Where it comes from.</param>
    /// <param name="steps">What to do.</param>
    /// <param name="plan">What that comes to.</param>
    /// <param name="onWhite">For files in which nothing can be seen through.</param>
    /// <param name="keepsProfile">Whether there is room for a colour profile where it is going.</param>
    /// <param name="isOften">It will be saved more than once, so it has to be decoded into memory first.</param>
    /// <param name="stop">Looked at between the steps.</param>
    internal static Finished Make(
        Picture picture, PictureSteps steps, PicturePlan plan, bool onWhite, bool keepsProfile, bool isOften, CancellationToken stop)
    {
        var dots = picture.Dots;
        var profile = picture.Profile;
        var how = picture.Orientation.Then(Orientation.From(steps.Turn));
        onWhite &= Colours.HasAlpha(dots);

        // A profile belongs to one way of storing colours. When that changes, the colours are
        // converted and the profile has done its work.
        var isColoured = steps.Mark is not null && dots.Format != PixelFormats.Bgr24 && dots.Format != PixelFormats.Bgra32;
        if (Colours.IsForPrint(dots) || (profile is not null && (!keepsProfile || (isColoured && Colours.KindOf(profile) != "RGB "))))
        {
            dots = Colours.ToOrdinary(dots, profile);
            profile = null;
        }

        var intoMemory = isOften || onWhite || steps.Mark is not null || !how.IsUpright;
        if (plan.Resizes || intoMemory) dots = Colours.Workable(dots);

        // Cropped and resized as it is stored, and turned after that, when there is less of it.
        // What comes out is the same as in the order the page explains.
        if (plan.Crops)
        {
            var (width, height) = SeenSize(picture, steps);
            dots = new CroppedBitmap(dots, how.ToStored(plan.Crop, width, height));
        }

        if (plan.Resizes)
            dots = how.Swap ? Colours.Resized(dots, plan.Height, plan.Width) : Colours.Resized(dots, plan.Width, plan.Height);

        // From the file through the steps into the new file, a few rows at a time.
        if (!intoMemory) return new Finished(dots, null, profile);

        if (onWhite || steps.Mark is not null) dots = Colours.As(dots, Colours.HasAlpha(dots) ? PixelFormats.Bgra32 : PixelFormats.Bgr24);

        stop.ThrowIfCancellationRequested();
        var memory = Pixels.From(dots);
        try
        {
            stop.ThrowIfCancellationRequested();
            if (!how.IsUpright)
            {
                var turned = memory.Turned(how);
                memory.Dispose();
                memory = turned;
            }

            if (onWhite) memory.PutOnWhite();
            if (steps.Mark is { } mark) Marker.Put(memory, mark, profile);
            stop.ThrowIfCancellationRequested();
            return new Finished(memory.AsSource(), memory, profile);
        }
        catch
        {
            memory.Dispose();
            throw;
        }
    }

    /// <summary>
    /// What will come out, small enough for the page and in colours it can show. The same steps by
    /// the same code; the mark is measured against the picture, so it is in proportion.
    /// </summary>
    internal static (BitmapSource Picture, PicturePlan Plan) Preview(string path, PictureSteps steps, int most, CancellationToken stop)
    {
        using var pdf = PdfSource.Is(path) ? PdfSource.Open(path, stop) : null;
        using var picture = pdf is null ? Picture.Open(path) : Picture.FromPage(pdf.Draw(0, 96));
        var plan = PlanFor(picture, steps);
        var scale = Math.Min(1, (double)most / Math.Max(plan.Width, plan.Height));
        var small = plan with
        {
            Width = (int)Math.Max(1, plan.Width * scale),
            Height = (int)Math.Max(1, plan.Height * scale),
            Resizes = plan.Resizes || scale < 1,
        };
        using var finished = Make(picture, steps, small, onWhite: false, keepsProfile: false, isOften: true, stop);
        using var dots = Pixels.From(finished.Dots);
        return (dots.Copy(96, 96), plan);
    }

    internal static void Write(Stream to, BitmapSource dots, ColorContext? profile, ImageFormat format, int quality, KeptNotes? notes = null)
    {
        if (notes?.Pieces is { Length: > 0 } pieces)
        {
            using var made = new MemoryStream();
            Save(made, null);
            var bytes = made.GetBuffer().AsSpan(0, (int)made.Length);

            // Behind the first piece, which says no more than "a JPEG" and likes to be first.
            var first = bytes is [_, _, 0xFF, 0xE0, var high, var low, ..] ? 4 + ((high << 8) | low) : 2;
            to.Write(bytes[..first]);
            to.Write(pieces);
            to.Write(bytes[first..]);
            return;
        }

        var start = to.Position;
        try
        {
            Save(to, notes?.ForWindows);
        }
        catch (Exception ex) when (notes?.ForWindows is not null && ex is not OperationCanceledException)
        {
            // A codec can accept a metadata block and still refuse it when saving. Losing the
            // camera's notes is a far smaller loss than losing the conversion.
            Core.Log.Write($"convert: retried without metadata ({ex.GetType().Name})");
            to.SetLength(start);
            to.Position = start;
            Save(to, null);
        }

        void Save(Stream where, BitmapMetadata? with)
        {
            var encoder = BitmapEncoder.Create(format.ContainerFormat);
            if (encoder is JpegBitmapEncoder jpeg) jpeg.QualityLevel = Math.Clamp(quality, 1, 100);
            if (encoder is WmpBitmapEncoder wmp) wmp.ImageQualityLevel = Math.Clamp(quality, 1, 100) / 100f;
            encoder.Frames.Add(BitmapFrame.Create(dots, null, with, profile is null ? null : new ReadOnlyCollection<ColorContext>([profile])));
            encoder.Save(where);
        }
    }
}
