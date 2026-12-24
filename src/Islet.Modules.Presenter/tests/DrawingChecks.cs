// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Presenter.Tests;

internal static partial class Checks
{
    /// <summary>Screens as people have them, and one to the left of and above the main one.</summary>
    private static readonly ScreenInfo[] Desks =
    [
        PretendWindows.Screen(1, 0, 0, 1920, 1080, 1),
        PretendWindows.Screen(1, 0, 0, 1920, 1080, 1.25),
        PretendWindows.Screen(2, -2560, -300, 2560, 1440, 1.5),
        PretendWindows.Screen(3, 1920, 200, 3840, 2160, 2),
    ];

    private static void ViewChecks()
    {
        foreach (var screen in Desks)
        {
            var bounds = screen.Bounds;
            var name = $"{bounds.Width}×{bounds.Height} at {screen.Scale * 100} %";
            var worst = 0.0;
            var jump = 0.0;
            var inside = true;
            foreach (var level in new[] { 1, 1.5, 2, 3.3, 8 })
            {
                for (var step = 0; step <= 40; step++)
                {
                    var x = bounds.Left + (step * (bounds.Width - 1) / 40);
                    var y = bounds.Top + (step * (bounds.Height - 1) / 40);
                    var view = View.Around(bounds, x, y, level);

                    // What is under the pointer: exactly what was there, to within the last pixel.
                    var at = view.ToDesktop(bounds, x, y);
                    worst = Math.Max(worst, Math.Max(Math.Abs(at.X - x), Math.Abs(at.Y - y)));

                    inside &= view.Left >= bounds.Left - 0.001 && view.Left + (bounds.Width / level) <= bounds.Right + 0.001 &&
                              view.Top >= bounds.Top - 0.001 && view.Top + (bounds.Height / level) <= bounds.Bottom + 0.001;

                    // Where the compositor puts a pixel, against where it should be.
                    var (source, destination) = view.ForThumbnail(bounds);
                    var ratio = (destination.Right - destination.Left) / (double)(source.Right - source.Left);
                    var put = destination.Left + ((x - bounds.Left - source.Left) * ratio);
                    jump = Math.Max(jump, Math.Abs(put - ((x - view.Left) * level)));
                }
            }

            Check($"{name}: what the pointer is on stays under it", worst <= 1, $"{worst}");
            Check($"{name}: a zoom never shows past the edge", inside);
            Check($"{name}: Windows draws it to within a pixel of there", jump <= 1, $"{jump}");

            var some = View.Around(bounds, bounds.Left + 700, bounds.Top + 500, 2.5);
            var units = some.ToUnits(screen.Scale).Transform(some.ToDesktop(bounds, bounds.Left + 300, bounds.Top + 200));
            Check($"{name}: to the desktop and back is the same place",
                Math.Abs((units.X * screen.Scale) - 300) < 0.001 && Math.Abs((units.Y * screen.Scale) - 200) < 0.001, $"{units}");
        }

        Check("a zoom goes from the one size to the other", ZoomView.At(1, 4, 0) == 1 && Math.Abs(ZoomView.At(1, 4, 1) - 4) < 1e-9);
        Check("without ever going back", Enumerable.Range(0, 100).All(i => ZoomView.At(1, 4, i / 100.0) < ZoomView.At(1, 4, (i + 1) / 100.0)));
    }

    private static void SketchChecks()
    {
        var sketch = new Sketch();
        var (one, two) = (Line(new Point(1, 1), new Point(9, 9)), Line(new Point(2, 2), new Point(8, 8)));
        sketch.Undo();
        Check("nothing to undo is nothing", sketch.Marks.Count == 0 && !sketch.CanUndo);
        sketch.Add(one);
        sketch.Add(two);
        sketch.Undo();
        Check("undo takes the last thing away", sketch.Marks.Count == 1 && sketch.Marks[0] == one);
        sketch.Add(two);
        sketch.Clear();
        Check("clear takes everything away", sketch.Marks.Count == 0);
        sketch.Undo();
        Check("and undo brings it all back", sketch.Marks.SequenceEqual([one, two]));
        sketch.Forget();
        Check("forgotten is gone for good", sketch.Marks.Count == 0 && !sketch.CanUndo);

        Check("a dot with a pen is something", !Line(new Point(5, 5)).IsNothing);
        Check("a click with an arrow or a box is not",
            new Mark(Tool.Arrow, [new Point(5, 5), new Point(6, 6)], Colors.Red, 3).IsNothing && new Mark(Tool.Box, [new Point(5, 5)], Colors.Red, 3).IsNothing);
        Check("and neither is text with nothing in it", new Mark(Tool.Text, [new Point(5, 5)], Colors.Red, 3, "  ").IsNothing);
    }

    /// <summary>What a window would look like, without ever showing it.</summary>
    private static (byte[] Pixels, int Width, int Height) Look(DrawWindow window)
    {
        var (width, height) = (window.Screen.Bounds.Width, window.Screen.Bounds.Height);
        var scale = window.Screen.Scale;
        var inside = (FrameworkElement)window.Content;
        inside.Measure(new Size(width / scale, height / scale));
        inside.Arrange(new Rect(0, 0, width / scale, height / scale));
        inside.UpdateLayout();
        var target = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(inside);
        var pixels = new byte[width * height * 4];
        target.CopyPixels(pixels, width * 4, 0);
        return (pixels, width, height);
    }

    private static bool Inked((byte[] Pixels, int Width, int Height) picture, int x, int y) =>
        picture.Pixels[(((y * picture.Width) + x) * 4) + 3] > 60;

    private static void DrawingChecks()
    {
        foreach (var screen in new[]
                 {
                     PretendWindows.Screen(1, 0, 0, 800, 600, 1), PretendWindows.Screen(1, 0, 0, 800, 600, 1.25),
                     PretendWindows.Screen(2, -800, -300, 800, 600, 1.5), PretendWindows.Screen(3, 1920, 200, 800, 600, 2),
                 })
        {
            var name = $"at {screen.Scale * 100} %";
            var (stage, _) = Set();
            var window = new DrawWindow(screen, stage);
            window.Use(Tool.Pen);

            // As WPF gives them: 1/96 inch, from the corner of the window.
            window.Begin(new Point(100 / screen.Scale, 100 / screen.Scale));
            window.Continue(Enumerable.Range(1, 300).Select(i => new Point((100 + i) / screen.Scale, 100 / screen.Scale)));
            Check($"{name}: a line is seen while it is drawn, all of it", Inked(Look(window), 105, 100) && Inked(Look(window), 250, 100) && Inked(Look(window), 398, 100));
            window.Finish(keep: true);
            var mark = stage.Sketch.Marks.Single();
            Check($"{name}: and is kept in the pixels of the desktop",
                (mark.Points[0] - new Point(screen.Bounds.Left + 100, screen.Bounds.Top + 100)).Length < 0.01, $"{mark.Points[0]}");
            window.Refresh();
            var picture = Look(window);
            Check($"{name}: where it was drawn", Inked(picture, 105, 100) && Inked(picture, 398, 100) && !Inked(picture, 250, 120) && window.Drawn == 1);

            window.See(View.Around(screen.Bounds, screen.Bounds.Left, screen.Bounds.Top, 2));
            picture = Look(window);
            Check($"{name}: zoomed in, on what it was drawn on", Inked(picture, 300, 200) && !Inked(picture, 300, 100));
            window.Begin(new Point(200 / screen.Scale, 400 / screen.Scale));
            window.Finish(keep: true);
            Check($"{name}: and drawn zoomed in, it is there afterwards",
                (stage.Sketch.Marks[^1].Points[0] - new Point(screen.Bounds.Left + 100, screen.Bounds.Top + 200)).Length < 0.01, $"{stage.Sketch.Marks[^1].Points[0]}");
            stage.Undo();
            window.Refresh();
            Check($"{name}: undo takes one picture away and leaves the other", window.Drawn == 1);
        }

        var desk = PretendWindows.Screen(1, 0, 0, 800, 600, 1);
        foreach (var tool in new[] { Tool.Highlighter, Tool.Arrow, Tool.Box })
        {
            var (stage, _) = Set();
            var window = new DrawWindow(desk, stage);
            window.Use(tool);
            window.Begin(new Point(100, 100));
            window.Continue([new Point(200, 150), new Point(300, 200)]);
            window.Finish(keep: true);
            window.Refresh();
            var picture = Look(window);
            Check($"{tool} draws", stage.Sketch.Marks.Single().Kind == tool && Inked(picture, 200, tool == Tool.Box ? 100 : 150));
            if (tool == Tool.Box) Check("and a box is empty inside", !Inked(picture, 200, 150));
            if (tool == Tool.Highlighter)
                Check("one can read through a highlighter", picture.Pixels[(((150 * 800) + 200) * 4) + 3] is > 80 and < 115, $"{picture.Pixels[(((150 * 800) + 200) * 4) + 3]}");
        }

        var (writing, _) = Set();
        writing.Add(new Mark(Tool.Text, [new Point(50, 50)], Colors.Red, 6, "Hello\nनमस्ते"));
        var page = new DrawWindow(desk, writing);
        page.Refresh();
        var written = Look(page);
        Check("text is drawn, in two lines and two scripts",
            Enumerable.Range(50, 40).Any(y => Inked(written, 60, y)) && Enumerable.Range(95, 40).Any(y => Enumerable.Range(50, 60).Any(x => Inked(written, x, y))));

        var (idle, _) = Set();
        var mouse = new DrawWindow(desk, idle);
        Check("with the mouse nothing is drawn", !mouse.Begin(new Point(10, 10)) && idle.Sketch.Marks.Count == 0);
        Check("and there is nothing for a click to land on", mouse.Background is null);
        mouse.Use(Tool.Pen);
        Check("with a pen there is", mouse.Background is SolidColorBrush { Color.A: 1 });
        mouse.Begin(new Point(10, 10));
        mouse.Continue([new Point(40, 40)]);
        mouse.Use(Tool.Mouse);
        Check("changing tools in the middle of a line keeps the line", idle.Sketch.Marks.Count == 1);
    }
}
