// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>
/// Puts a mark on a picture.
///
/// Around the mark goes a soft edge in the opposite tone, dark round a light one and light round a
/// dark one. On a light picture the edge is what is seen, on a dark one the mark itself, and
/// nobody has to choose a colour for two hundred photos that are not alike.
/// </summary>
internal static class Marker
{
    /// <summary>How strong the edge is against the mark.</summary>
    private const double EdgeStrength = 0.75;

    /// <summary>The space between the mark and the side of the picture, as a part of the shorter side.</summary>
    private const double Margin = 0.03;

    /// <summary>Changes the dots, which have to be three or four bytes each.</summary>
    internal static void Put(Pixels picture, Mark mark, ColorContext? profile)
    {
        // As much of the width as asked, and of the height half that, so that a single letter or a
        // tall logo is not the size of a door.
        var most = new Size(picture.Width * mark.Size / 100.0, picture.Height * mark.Size / 200.0);
        var drawn = mark.PicturePath is { } path ? FromPicture(path, most, profile) : FromText(mark.Text, most);
        if (drawn is not { } stamp) return;

        var (left, top) = PlaceOf(mark.Place, picture.Width, picture.Height, stamp);
        Blend(picture, stamp, left, top, Math.Clamp(mark.Strength, 0, 100) / 100.0);
    }

    /// <summary>The mark with its edge. Four bytes a dot: blue, green, red and how solid.</summary>
    private readonly record struct Stamp(byte[] Dots, int Width, int Height, int Edge);

    private static Stamp? FromText(string text, Size most)
    {
        text = text.Trim();
        if (text.Length == 0) return null;

        FormattedText Written(double size) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI, Nirmala UI, Segoe UI Emoji"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, Brushes.White, 1);

        const double Trial = 100;
        var trial = Written(Trial);
        var size = Trial * Math.Min(most.Width / trial.WidthIncludingTrailingWhitespace, most.Height / trial.Height);
        if (size < 1) size = 1;

        var written = Written(size);
        return Drawn(written.WidthIncludingTrailingWhitespace, written.Height, size, context => context.DrawText(written, default));
    }

    private static Stamp? FromPicture(string path, Size most, ColorContext? profile)
    {
        using var logo = Picture.Open(path);
        var (width, height) = logo.Orientation.Swap ? (logo.Dots.PixelHeight, logo.Dots.PixelWidth) : (logo.Dots.PixelWidth, logo.Dots.PixelHeight);
        var scale = Math.Min(most.Width / width, most.Height / height);
        var (wide, high) = ((int)Math.Max(1, width * scale), (int)Math.Max(1, height * scale));

        var dots = Colours.Workable(Colours.IsForPrint(logo.Dots) || logo.Profile is not null ? Colours.ToOrdinary(logo.Dots, logo.Profile) : logo.Dots);
        var (storedWide, storedHigh) = logo.Orientation.Swap ? (high, wide) : (wide, high);
        using var small = Pixels.From(Colours.As(Colours.Resized(dots, storedWide, storedHigh), PixelFormats.Bgra32));
        using var upright = small.Turned(logo.Orientation);

        if (profile is not null) Recolour(upright, profile);
        return Drawn(wide, high, Math.Min(wide, high), null, upright);
    }

    /// <summary>
    /// A logo is made of ordinary colours and the photo may not be: many phones store a wider
    /// range. The same numbers would come out too bright there.
    /// </summary>
    private static void Recolour(Pixels logo, ColorContext profile)
    {
        try
        {
            // Without the see-through part, which a colour conversion has no opinion about.
            var plain = Colours.As(logo.AsSource(), PixelFormats.Bgr24);
            using var converted = Pixels.From(new ColorConvertedBitmap(plain, new ColorContext(PixelFormats.Bgra32), profile, PixelFormats.Bgr24));
            for (var y = 0; y < logo.Height; y++)
            {
                var from = converted.RowBytes(y);
                var to = logo.RowBytes(y);
                for (var x = 0; x < logo.Width; x++) from.Slice(x * 3, 3).CopyTo(to[(x * 4)..]);
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // The mark is a shade off, which is no reason to have no mark.
            Core.Log.Write($"convert: the mark's colours could not be converted ({ex.GetType().Name})");
        }
    }

    private static Stamp Drawn(double width, double height, double scale, Action<DrawingContext>? draw, Pixels? picture = null)
    {
        var edge = Math.Max(2, (int)Math.Round(scale * 0.07));
        var (wide, high) = ((int)Math.Ceiling(width) + (2 * edge), (int)Math.Ceiling(height) + (2 * edge));
        var dots = new byte[wide * high * 4];

        if (draw is not null)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.PushTransform(new TranslateTransform(edge, edge));
                draw(context);
            }

            var target = new RenderTargetBitmap(wide, high, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            new FormatConvertedBitmap(target, PixelFormats.Bgra32, null, 0).CopyPixels(dots, wide * 4, 0);
        }
        else if (picture is not null)
        {
            for (var y = 0; y < picture.Height; y++) picture.RowBytes(y).CopyTo(dots.AsSpan((((y + edge) * wide) + edge) * 4));
        }

        AddEdge(dots, wide, high, edge);
        return new Stamp(dots, wide, high, edge);
    }

    /// <summary>A blurred copy of the mark's outline, underneath it.</summary>
    private static void AddEdge(byte[] dots, int width, int height, int radius)
    {
        double light = 0, solid = 0;
        var edge = new float[width * height];
        for (var i = 0; i < edge.Length; i++)
        {
            var alpha = dots[(i * 4) + 3] / 255f;
            edge[i] = alpha;
            solid += alpha;
            light += alpha * ((dots[i * 4] * 0.07) + (dots[(i * 4) + 1] * 0.72) + (dots[(i * 4) + 2] * 0.21));
        }

        var tone = (byte)(solid > 0 && light / solid < 128 ? 255 : 0);

        // Three plain averages after each other look like a real blur and cost the same however wide.
        for (var pass = 0; pass < 2; pass++)
        {
            Smear(edge, width, height, 1, width, Math.Max(1, radius / 2));
            Smear(edge, height, width, width, 1, Math.Max(1, radius / 2));
        }

        for (var i = 0; i < edge.Length; i++)
        {
            // Strengthened, or a thin letter would have hardly any edge.
            var under = Math.Min(1, edge[i] * 2.5) * EdgeStrength;
            var over = dots[(i * 4) + 3] / 255.0;
            var both = over + (under * (1 - over));
            if (both <= 0) continue;
            for (var c = 0; c < 3; c++) dots[(i * 4) + c] = (byte)Math.Round(((dots[(i * 4) + c] * over) + (tone * under * (1 - over))) / both);
            dots[(i * 4) + 3] = (byte)Math.Round(both * 255);
        }
    }

    private static void Smear(float[] values, int along, int across, int step, int next, int radius)
    {
        var line = new float[along];
        for (var row = 0; row < across; row++)
        {
            var start = row * next;
            var sum = 0f;
            for (var i = 0; i < Math.Min(along, radius); i++) sum += values[start + (i * step)];
            for (var i = 0; i < along; i++)
            {
                if (i + radius < along) sum += values[start + ((i + radius) * step)];
                if (i - radius - 1 >= 0) sum -= values[start + ((i - radius - 1) * step)];
                line[i] = sum / ((2 * radius) + 1);
            }

            for (var i = 0; i < along; i++) values[start + (i * step)] = Math.Max(0, line[i]);
        }
    }

    /// <summary>Measured to the mark and not to its soft edge, which may hang over.</summary>
    private static (int Left, int Top) PlaceOf(MarkPlace place, int width, int height, Stamp stamp)
    {
        var margin = (int)Math.Round(Math.Min(width, height) * Margin);
        var (wide, high) = (stamp.Width - (2 * stamp.Edge), stamp.Height - (2 * stamp.Edge));
        var left = ((int)place % 3) switch { 0 => margin, 1 => (width - wide) / 2, _ => width - wide - margin };
        var top = ((int)place / 3) switch { 0 => margin, 1 => (height - high) / 2, _ => height - high - margin };
        return (left - stamp.Edge, top - stamp.Edge);
    }

    private static void Blend(Pixels picture, Stamp stamp, int left, int top, double strength)
    {
        var step = picture.Step;
        for (var y = Math.Max(0, -top); y < Math.Min(stamp.Height, picture.Height - top); y++)
        {
            var row = picture.RowBytes(top + y);
            for (var x = Math.Max(0, -left); x < Math.Min(stamp.Width, picture.Width - left); x++)
            {
                var from = ((y * stamp.Width) + x) * 4;
                var over = stamp.Dots[from + 3] / 255.0 * strength;
                if (over <= 0) continue;

                var dot = row.Slice((left + x) * step, step);
                var under = step == 4 ? dot[3] / 255.0 : 1;
                var both = over + (under * (1 - over));
                for (var c = 0; c < 3; c++) dot[c] = (byte)Math.Round(((stamp.Dots[from + c] * over) + (dot[c] * under * (1 - over))) / both);
                if (step == 4) dot[3] = (byte)Math.Round(both * 255);
            }
        }
    }
}
