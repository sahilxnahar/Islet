// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Capture.Harness;

/// <summary>Made-up pictures, and waiting for a window to catch up.</summary>
internal static class Drawn
{
    internal static Pixels Pattern(int width, int height)
    {
        var picture = Pixels.Blank(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++) picture.Set(x, y, new Rgb((byte)(x * 7), (byte)(y * 5), (byte)((x ^ y) * 3)));
        }

        return picture;
    }

    /// <summary>A page with writing on it, in the place of somebody's screen.</summary>
    internal static BitmapSource Page(int width, int height, double size = 16, string font = "Segoe UI")
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF4, 0xF1, 0xEA)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x5C, 0x8A)), null, new Rect(0, 0, width, 40));
            for (var i = 0; 60 + (i * size * 1.6) < height - 20; i++)
                dc.DrawText(Line(ReadingTrial.Sample[i % ReadingTrial.Sample.Length], size, font), new Point(24, 60 + (i * size * 1.6)));
        }

        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return Pixels.From(target).ToBitmap();
    }

    internal static FormattedText Line(string text, double size, string font) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font), size, Brushes.Black, 1);

    /// <summary>Lets windows draw and timers run, for as long as it says.</summary>
    internal static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static FrozenScreens Invented(ScreenRect bounds, double scale, BitmapSource picture) =>
        new([new FrozenScreen(bounds, scale, picture)]);
}
