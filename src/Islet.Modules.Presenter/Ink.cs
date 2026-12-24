// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Islet.Modules.Presenter;

/// <summary>Draws marks. In desktop pixels: whoever calls it has set the scale.</summary>
internal static class Ink
{
    /// <summary>
    /// A line being drawn is kept in pieces this long. Drawing it again from its beginning at
    /// every movement would make a long one slower and slower under the pen.
    /// </summary>
    internal const int Piece = 40;

    /// <summary>A highlighter covers a line of text, and one can read through it.</summary>
    internal const double HighlighterOpacity = 0.38;

    private static readonly Typeface Face =
        new(new FontFamily("Segoe UI, Nirmala UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    internal static double LetterSize(double weight) => 12 + (weight * 4);

    internal static double WidthOf(Tool tool, double weight) => tool == Tool.Highlighter ? weight * 5 : weight;

    /// <summary>
    /// One for each mark, so that only what a change touches is drawn again.
    /// </summary>
    internal static DrawingVisual Picture(Mark mark)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) Draw(dc, mark);

        // The whole line at once: where it crosses itself it must not be darker.
        if (mark.Kind == Tool.Highlighter) visual.Opacity = HighlighterOpacity;
        return visual;
    }

    internal static void Draw(DrawingContext dc, Mark mark)
    {
        if (mark.IsNothing) return;
        var brush = new SolidColorBrush(mark.Colour);
        brush.Freeze();

        switch (mark.Kind)
        {
            case Tool.Pen or Tool.Highlighter:
                DrawLine(dc, mark.Points, brush, WidthOf(mark.Kind, mark.Weight));
                break;

            case Tool.Arrow:
                DrawArrow(dc, mark.Points[0], mark.Points[^1], brush, mark.Weight);
                break;

            case Tool.Box:
                dc.DrawRoundedRectangle(null, PenOf(brush, mark.Weight), new Rect(mark.Points[0], mark.Points[^1]), mark.Weight, mark.Weight);
                break;

            case Tool.Text:
                // An edge in the opposite shade, so that it can be read over anything.
                var letters = Written(mark.Text, LetterSize(mark.Weight), brush).BuildGeometry(mark.Points[0]);
                dc.DrawGeometry(null, PenOf(Opposite(mark.Colour), Math.Max(2, mark.Weight * 0.7)), letters);
                dc.DrawGeometry(brush, null, letters);
                break;
        }
    }

    internal static void DrawLine(DrawingContext dc, IReadOnlyList<Point> points, Brush brush, double width)
    {
        if (points.Count == 1)
        {
            dc.DrawEllipse(brush, null, points[0], width / 2, width / 2);
            return;
        }

        dc.DrawGeometry(null, PenOf(brush, width), Curve(points));
    }

    /// <summary>
    /// Through the middle of each step, with the points themselves pulling the line towards them.
    /// A mouse gives a corner at every point otherwise.
    /// </summary>
    private static StreamGeometry Curve(IReadOnlyList<Point> points)
    {
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(points[0], isFilled: false, isClosed: false);
            for (var at = 1; at < points.Count - 1; at++)
                draw.QuadraticBezierTo(points[at], Middle(points[at], points[at + 1]), isStroked: true, isSmoothJoin: true);
            draw.LineTo(points[^1], isStroked: true, isSmoothJoin: true);
        }

        shape.Freeze();
        return shape;
    }

    private static Point Middle(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private static void DrawArrow(DrawingContext dc, Point from, Point to, Brush brush, double weight)
    {
        var along = to - from;
        var length = along.Length;
        along.Normalize();
        var side = new Vector(-along.Y, along.X);
        var head = Math.Min(length, 8 + (weight * 3.5));
        var root = to - (along * head);

        dc.DrawLine(PenOf(brush, weight), from, root + (along * (head * 0.2)));

        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(to, isFilled: true, isClosed: true);
            draw.PolyLineTo([root + (side * (head * 0.45)), root - (side * (head * 0.45))], isStroked: false, isSmoothJoin: false);
        }

        shape.Freeze();
        dc.DrawGeometry(brush, null, shape);
    }

    private static FormattedText Written(string text, double size, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush, pixelsPerDip: 1);

    /// <summary>Black or white, whichever can be seen on a colour.</summary>
    internal static SolidColorBrush Opposite(Color colour) =>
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
}
