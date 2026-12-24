// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Capture.Harness;

internal static class ReadingTrial
{
    internal static readonly string[] Sample =
    [
        "The meeting moved to Thursday at 14:30 in the small room.",
        "Order 58213-B: 3 lamps, 12 bulbs, total 1,947.60 paid.",
        "Open File > Preferences and turn off \"Check spelling\".",
        "Contact: mira.fernandes@example.com or +44 20 7946 0018",
        "Zoë will quickly judge five boxes; Max keeps the liquor.",
    ];

    /// <summary>The share of letters that were wrong, by size and by how much it was enlarged first.</summary>
    internal static int Run()
    {
        if (!TextReader.Installed().Any(l => l.Tag.StartsWith("en", StringComparison.Ordinal)))
        {
            Console.WriteLine("No English recognition on this computer.");
            return 1;
        }

        double[] factors = [1, 1.5, 2, 2.5, 3, 4];
        Console.WriteLine("Letters wrong, per cent. Then milliseconds for the last size.");
        Console.WriteLine("size font        " + string.Join("", factors.Select(f => $"{"x" + f,7}")));

        foreach (var font in (string[])["Segoe UI", "Consolas", "Georgia"])
        {
            foreach (var size in (double[])[10, 11, 12, 13.33, 15, 16.67, 20, 28])
            {
                var picture = Picture(size, font);
                var row = $"{size,5} {font,-11}";
                foreach (var factor in factors)
                {
                    var text = TextReader.ReadAsync(picture, "en-GB", factor).GetAwaiter().GetResult()?.ToText(true) ?? "";
                    var wanted = string.Join("\n", Sample);
                    row += $"{100.0 * Distance(text.Replace("\r", "", StringComparison.Ordinal), wanted) / wanted.Length,7:0.0}";
                }

                Console.WriteLine(row);
            }
        }

        var large = Pixels.From(Drawn.Page(1920, 1080));
        foreach (var factor in factors)
        {
            var watch = Stopwatch.StartNew();
            TextReader.ReadAsync(large, "en-GB", factor).GetAwaiter().GetResult();
            Console.WriteLine($"a whole 1920 x 1080 page at x{factor}: {watch.ElapsedMilliseconds} ms");
        }

        return 0;
    }

    private static Pixels Picture(double size, string font)
    {
        var width = (int)(size * 40);
        var height = (int)(Sample.Length * size * 1.6) + 16;
        var visual = new DrawingVisual();
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.ClearType);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            for (var i = 0; i < Sample.Length; i++) dc.DrawText(Drawn.Line(Sample[i], size, font), new Point(8, 8 + (i * size * 1.6)));
        }

        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return Pixels.From(target);
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                corner = above;
            }
        }

        return row[b.Length];
    }
}
