// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Capture;

internal enum MarkKind
{
    /// <summary>Not drawing: the pointer moves and resizes the area.</summary>
    None = 0,
    Arrow,
    Line,
    Box,
    Text,
    Step,
    Hide,
}

/// <summary>
/// Something drawn on the picture. Positions are desktop pixels, not picture pixels, so
/// that the area can still be adjusted afterwards without everything on it sliding along.
/// </summary>
/// <param name="Weight">Pixels: how thick a line is, and what the size of letters is worked out from.</param>
internal sealed record Mark(MarkKind Kind, Point From, Point To, Color Colour, double Weight)
{
    public string Text { get; init; } = string.Empty;

    public int Number { get; init; }

    /// <summary>The whole pixels a hidden area covers, counting the ones under both corners.</summary>
    internal ScreenRect HiddenArea => SelectionMath.FromDrag(
        (int)Math.Floor(From.X), (int)Math.Floor(From.Y), (int)Math.Floor(To.X), (int)Math.Floor(To.Y));

    /// <summary>True for a click where a drag was meant.</summary>
    internal bool IsTooSmall => Kind is MarkKind.Arrow or MarkKind.Line or MarkKind.Box or MarkKind.Hide &&
                                Math.Abs(To.X - From.X) < 3 && Math.Abs(To.Y - From.Y) < 3;
}

/// <summary>Draws marks, the same way over the frozen screen and into the finished picture.</summary>
internal static class MarkPainter
{
    private static readonly Typeface Face =
        new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    internal static double LetterSize(double weight) => 10 + (weight * 3);

    internal static double StepRadius(double weight) => 7 + (weight * 2);

    internal static void Draw(DrawingContext dc, Mark mark)
    {
        var brush = Frozen(new SolidColorBrush(mark.Colour));

        switch (mark.Kind)
        {
            case MarkKind.Line:
                dc.DrawLine(PenOf(brush, mark.Weight), mark.From, mark.To);
                break;

            case MarkKind.Arrow:
                DrawArrow(dc, mark, brush);
                break;

            case MarkKind.Box:
                dc.DrawRectangle(null, PenOf(brush, mark.Weight), new Rect(mark.From, mark.To));
                break;

            case MarkKind.Hide:
                var area = mark.HiddenArea;
                dc.DrawRectangle(Brushes.Black, null, new Rect(area.Left, area.Top, area.Width, area.Height));
                break;

            case MarkKind.Text:
                // An edge in the opposite shade, so it can be read over anything.
                var letters = Written(mark.Text, LetterSize(mark.Weight), brush).BuildGeometry(mark.From);
                dc.DrawGeometry(null, PenOf(Opposite(mark.Colour), Math.Max(2, mark.Weight * 0.9)), letters);
                dc.DrawGeometry(brush, null, letters);
                break;

            case MarkKind.Step:
                var radius = StepRadius(mark.Weight);
                dc.DrawEllipse(brush, PenOf(Opposite(mark.Colour), Math.Max(1, mark.Weight * 0.4)), mark.From, radius, radius);
                var number = Written(mark.Number.ToString(CultureInfo.CurrentCulture), radius * 1.15, Opposite(mark.Colour));
                dc.DrawText(number, new Point(mark.From.X - (number.Width / 2), mark.From.Y - (number.Height / 2)));
                break;
        }
    }

    private static void DrawArrow(DrawingContext dc, Mark mark, Brush brush)
    {
        var along = mark.To - mark.From;
        if (along.Length < 1) return;

        var length = along.Length;
        along.Normalize();
        var side = new Vector(-along.Y, along.X);

        var head = Math.Min(length, 6 + (mark.Weight * 3.5));
        var root = mark.To - (along * head);

        dc.DrawLine(PenOf(brush, mark.Weight), mark.From, root + (along * (head * 0.2)));

        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(mark.To, isFilled: true, isClosed: true);
            draw.PolyLineTo([root + (side * (head * 0.45)), root - (side * (head * 0.45))], isStroked: false, isSmoothJoin: false);
        }

        shape.Freeze();
        dc.DrawGeometry(brush, null, shape);
    }

    internal static FormattedText Written(string text, double size, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush, pixelsPerDip: 1);

    /// <summary>Black or white, whichever can be seen on a colour.</summary>
    internal static Brush Opposite(Color colour) =>
        (colour.R * 0.299) + (colour.G * 0.587) + (colour.B * 0.114) > 150 ? Brushes.Black : Brushes.White;

    private static Pen PenOf(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}

/// <summary>Makes the picture that is copied or saved.</summary>
internal static class FinishedPicture
{
    /// <summary>
    /// The hidden areas come first, and are written over the pixels themselves. Everything
    /// after that starts from a picture that never held what was there, so nothing drawn,
    /// smoothed or compressed later can carry a trace of it. A blur or a mosaic keeps a
    /// summary of what it covers, and summaries of text have been undone.
    /// </summary>
    internal static BitmapSource Make(Pixels picture, ScreenRect area, IReadOnlyList<Mark> marks)
    {
        foreach (var mark in marks)
        {
            if (mark.Kind != MarkKind.Hide) continue;
            var hidden = mark.HiddenArea;
            picture.Fill(
                new ScreenRect(hidden.Left - area.Left, hidden.Top - area.Top, hidden.Right - area.Left, hidden.Bottom - area.Top),
                Rgb.Black);
        }

        var plain = picture.ToBitmap();
        if (marks.All(m => m.Kind == MarkKind.Hide)) return plain;

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);

        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(plain, new Rect(0, 0, picture.Width, picture.Height));
            dc.PushTransform(new TranslateTransform(-area.Left, -area.Top));

            // The hidden areas again, in their turn: one drawn over an arrow hides the arrow.
            foreach (var mark in marks) MarkPainter.Draw(dc, mark);
        }

        var target = new RenderTargetBitmap(picture.Width, picture.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);

        var made = new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0);
        made.Freeze();
        return made;
    }
}
