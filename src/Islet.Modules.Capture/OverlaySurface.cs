// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>
/// What is drawn over one frozen screen. It draws in desktop pixels, through the one
/// conversion for its screen, so an area across two screens needs nothing special.
/// </summary>
internal sealed class OverlaySurface : FrameworkElement
{
    /// <summary>Pixels across the magnifier. Odd, so that one of them is the middle.</summary>
    private const int Magnified = 15;

    private static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(0x73, 0, 0, 0)));
    private static readonly Brush Label = Frozen(new SolidColorBrush(Color.FromArgb(0xE0, 0x15, 0x14, 0x1A)));

    private readonly CaptureSession _session;
    private readonly FrozenScreen _screen;
    private readonly Func<ColourFormat> _colourFormat;

    internal OverlaySurface(CaptureSession session, FrozenScreen screen, Func<ColourFormat> colourFormat)
    {
        _session = session;
        _screen = screen;
        _colourFormat = colourFormat;
        Map = new OverlayMap(screen.Bounds, screen.Scale);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    internal OverlayMap Map { get; private set; }

    /// <summary>The window's own scale is what WPF goes by, whatever the screen said beforehand.</summary>
    internal void Rescale(double scale)
    {
        Map = Map with { Scale = scale };
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var dc = drawingContext;
        var bounds = _screen.Bounds;
        var scale = Map.Scale;

        dc.PushTransform(new MatrixTransform(1 / scale, 0, 0, 1 / scale, -bounds.Left / scale, -bounds.Top / scale));

        if (_session.Tool == CaptureTool.Colour)
        {
            // Everything to be clicked on. An element is not under the pointer where it draws nothing.
            dc.DrawRectangle(Brushes.Transparent, null, ToRect(bounds));
            if (bounds.Contains(_session.X, _session.Y)) DrawMagnifier(dc, scale);
        }
        else
        {
            DrawArea(dc, bounds, scale);
        }

        dc.Pop();
    }

    private void DrawArea(DrawingContext dc, ScreenRect bounds, double scale)
    {
        var area = _session.Area;
        if (area.IsEmpty() && _session.Hovered is { } window) area = window.Bounds.Within(_session.Screens.Bounds);

        var here = area.Within(bounds);
        if (here.IsEmpty())
        {
            dc.DrawRectangle(Dim, null, ToRect(bounds));
            return;
        }

        // Four sides rather than one shape with a hole, so the edges stay on whole pixels.
        Shade(new ScreenRect(bounds.Left, bounds.Top, bounds.Right, here.Top));
        Shade(new ScreenRect(bounds.Left, here.Bottom, bounds.Right, bounds.Bottom));
        Shade(new ScreenRect(bounds.Left, here.Top, here.Left, here.Bottom));
        Shade(new ScreenRect(here.Right, here.Top, bounds.Right, here.Bottom));
        dc.DrawRectangle(Brushes.Transparent, null, ToRect(here));

        dc.PushClip(new RectangleGeometry(ToRect(here)));
        foreach (var mark in _session.Drawing.Marks) MarkPainter.Draw(dc, mark);
        if (_session.Drawing.Draft is { } draft) MarkPainter.Draw(dc, draft);
        dc.Pop();

        // Outside the area, so that it does not cover the pixels at the edge. Two shades,
        // so that it shows on a white page and on a black one.
        var line = Math.Max(1, Math.Round(scale));
        var frame = ToRect(area);
        frame.Inflate(line / 2, line / 2);
        dc.DrawRectangle(null, new Pen(Brushes.White, line), frame);
        frame.Inflate(line, line);
        dc.DrawRectangle(null, new Pen(Brushes.Black, line), frame);

        if (_session.IsSettled && _session.Drawing.Kind == MarkKind.None) DrawHandles(dc, area, scale);
        DrawSize(dc, area, bounds, scale);

        void Shade(ScreenRect part)
        {
            if (!part.IsEmpty()) dc.DrawRectangle(Dim, null, ToRect(part));
        }
    }

    private static void DrawHandles(DrawingContext dc, ScreenRect area, double scale)
    {
        var half = Math.Round(3.5 * scale);
        var pen = new Pen(Brushes.Black, Math.Max(1, Math.Round(scale)));

        foreach (var x in (double[])[area.Left, (area.Left + area.Right) / 2.0, area.Right])
        {
            foreach (var y in (double[])[area.Top, (area.Top + area.Bottom) / 2.0, area.Bottom])
            {
                if (x > area.Left && x < area.Right && y > area.Top && y < area.Bottom) continue;
                dc.DrawRectangle(Brushes.White, pen, new Rect(x - half, y - half, 2 * half, 2 * half));
            }
        }
    }

    private static void DrawSize(DrawingContext dc, ScreenRect area, ScreenRect bounds, double scale)
    {
        // Only on the screen its corner is on, or an area across two would have two of them.
        if (!bounds.Contains(area.Left, area.Top)) return;

        var text = MarkPainter.Written(Size(area), TypeScale.Caption * scale, Brushes.White);
        var pad = Math.Round(6 * scale);
        var box = new Rect(area.Left, area.Top - text.Height - (3 * pad), text.Width + (2 * pad), text.Height + pad);
        if (box.Top < bounds.Top) box.Y = area.Top + pad;
        if (box.Right > bounds.Right) box.X = bounds.Right - box.Width;

        dc.DrawRoundedRectangle(Label, null, box, 4 * scale, 4 * scale);
        dc.DrawText(text, new Point(box.X + pad, box.Y + (pad / 2)));
    }

    internal static string Size(ScreenRect area) => string.Create(CultureInfo.CurrentCulture, $"{area.Width} × {area.Height}");

    // ---- picking a colour ----

    private void DrawMagnifier(DrawingContext dc, double scale)
    {
        var (x, y) = (_session.X, _session.Y);
        var each = Math.Round(9 * scale);
        var side = each * Magnified;
        var colour = _session.Screens.ColourAt(x, y);

        var name = MarkPainter.Written(ColourText.Write(colour, _colourFormat()), TypeScale.Body * scale, Brushes.White);
        var pad = Math.Round(8 * scale);
        var swatch = name.Height;
        var width = Math.Max(side, name.Width + swatch + (3 * pad));
        var height = side + name.Height + (2 * pad);

        // Beside the pointer, on whichever side there is room.
        var away = Math.Round(20 * scale);
        var bounds = _screen.Bounds;
        var left = x + away + width > bounds.Right ? x - away - width : x + away;
        var top = y + away + height > bounds.Bottom ? y - away - height : y + away;

        var line = Math.Max(1, Math.Round(scale));
        dc.DrawRectangle(Label, new Pen(Brushes.White, line), new Rect(left - line, top - line, width + (2 * line), height + (2 * line)));

        var half = Magnified / 2;
        var near = _session.Screens.Crop(new ScreenRect(x - half, y - half, x + half + 1, y + half + 1)).ToBitmap();
        dc.DrawImage(near, new Rect(left + ((width - side) / 2), top, side, side));

        // The one that will be copied.
        var middle = new Rect(left + ((width - side) / 2) + (half * each), top + (half * each), each, each);
        dc.DrawRectangle(null, new Pen(Brushes.White, line), middle);
        middle.Inflate(line, line);
        dc.DrawRectangle(null, new Pen(Brushes.Black, line), middle);

        dc.DrawRectangle(new SolidColorBrush(colour.ToColor()), new Pen(Brushes.White, line), new Rect(left + pad, top + side + pad, swatch, swatch));
        dc.DrawText(name, new Point(left + (2 * pad) + swatch, top + side + pad));
    }

    private static Rect ToRect(ScreenRect area) => new(area.Left, area.Top, area.Width, area.Height);

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
