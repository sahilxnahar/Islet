// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Capture.Tests;

/// <summary>Headless checks for the Capture module, on made-up screens and drawn pictures.</summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        // Before anything can copy: these checks have no business on anybody's clipboard.
        ClipboardCopy.Place = data => _copied = data;

        SelectionChecks();
        ScalingChecks();
        JoinedScreenChecks();
        SessionChecks();
        HiddenChecks();
        MarkChecks();
        FileChecks();
        ColourChecks();
        FlowChecks();
        QrChecks();
        ReadingChecks();
        WindowChecks();
        RecordingChecks();
        OptionsChecks();
        ModuleChecks();
        PageChecks();

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static DataObject? _copied;

    private static void Check(string what, bool ok)
    {
        if (ok) _passed++;
        else _failed++;

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}");
    }

    // ---- things to look at ----

    private static ScreenRect Rect(int left, int top, int width, int height) => new(left, top, left + width, top + height);

    /// <summary>A screen where every pixel says where on the desktop it is.</summary>
    private static FrozenScreen Fake(ScreenRect bounds, double scale)
    {
        var pixels = Pixels.Blank(bounds.Width, bounds.Height);
        for (var y = 0; y < bounds.Height; y++)
        {
            for (var x = 0; x < bounds.Width; x++) pixels.Set(x, y, Address(bounds.Left + x, bounds.Top + y));
        }

        return new FrozenScreen(bounds, scale, pixels.ToBitmap());
    }

    private static Rgb Address(int x, int y) => new((byte)(x & 255), (byte)(y & 255), (byte)((((x >> 8) & 15) << 4) | ((y >> 8) & 15)));

    /// <summary>The laptop at 125%, a screen to its left at 100%, and one above at 200%.</summary>
    private static FrozenScreens ThreeScreens() => new(
    [
        Fake(Rect(0, 0, 480, 270), 1.25),
        Fake(Rect(-320, 40, 320, 256), 1.0),
        Fake(Rect(100, -300, 400, 300), 2.0),
    ]);

    private static CaptureSession Session(
        CaptureTool tool = CaptureTool.Screenshot, CaptureAim aim = CaptureAim.Area,
        IReadOnlyList<WindowBox>? windows = null, int x = 50, int y = 50) =>
        new(ThreeScreens(), windows ?? [], tool, aim, x, y);

    /// <summary>Lines of text as a screen has them: black on white unless told otherwise.</summary>
    private static Pixels Write(string[] lines, double size, int width = 700, Color? ink = null, Color? paper = null, double spacing = 1.5)
    {
        var height = (int)Math.Ceiling((lines.Length * size * spacing) + 20);
        var visual = new DrawingVisual();
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);

        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(paper ?? Colors.White), null, new System.Windows.Rect(0, 0, width, height));
            for (var i = 0; i < lines.Length; i++)
            {
                var text = new FormattedText(
                    lines[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"),
                    size, new SolidColorBrush(ink ?? Colors.Black), 1);
                dc.DrawText(text, new Point(10, 10 + (i * size * spacing)));
            }
        }

        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return Pixels.From(target);
    }
}
