// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Capture.Qr;

/// <summary>
/// Finds QR codes in a picture of a screen and reads them.
///
/// Written here because the alternatives are a package or nothing: Windows has no reader
/// for a still picture. It is meant for codes drawn on a screen, at any size or angle, in
/// any two colours far enough apart. A photograph of a code on a curved cup is somebody
/// else's problem.
/// </summary>
internal static class QrReader
{
    private readonly record struct Finder(double X, double Y, double Module, int Seen);

    private readonly record struct Spot(double X, double Y);

    /// <summary>Each different text found, in no particular order. Empty when there is none.</summary>
    internal static IReadOnlyList<string> Read(Pixels picture)
    {
        var grey = Grey(picture);
        var found = new List<string>();

        // Dark on light first, then light on dark for a page in its dark theme, then each
        // again with the line drawn separately for every part, for a code on a gradient.
        foreach (var local in (bool[])[false, true])
        {
            var dark = local
                ? SplitLocally(grey, picture.Width, picture.Height)
                : SplitAt(grey, Threshold(grey));

            for (var turn = 0; turn < 2; turn++)
            {
                foreach (var text in ReadAll(dark, picture.Width, picture.Height))
                {
                    if (!found.Contains(text)) found.Add(text);
                }

                for (var i = 0; i < dark.Length; i++) dark[i] = !dark[i];
            }

            if (found.Count > 0) break;
        }

        return found;
    }

    private static byte[] Grey(Pixels picture)
    {
        var grey = new byte[picture.Width * picture.Height];
        var data = picture.Data;
        for (int i = 0, at = 0; i < grey.Length; i++, at += 4)
            grey[i] = (byte)(((data[at] * 29) + (data[at + 1] * 150) + (data[at + 2] * 77)) >> 8);
        return grey;
    }

    /// <summary>Otsu: the brightness that best divides the picture into two groups.</summary>
    private static int Threshold(byte[] grey)
    {
        var counts = new int[256];
        foreach (var value in grey) counts[value]++;

        double all = 0;
        for (var i = 0; i < 256; i++) all += (double)i * counts[i];

        double below = 0, best = -1;
        long number = 0;
        int from = 128, to = 128;

        for (var i = 0; i < 255; i++)
        {
            number += counts[i];
            below += (double)i * counts[i];
            if (number == 0 || number == grey.Length) continue;

            var difference = (below / number) - ((all - below) / (grey.Length - number));
            var apart = (double)number * (grey.Length - number) * difference * difference;

            if (apart > best * 1.0000001)
            {
                best = apart;
                from = to = i;
            }
            else if (apart >= best * 0.9999999)
            {
                to = i;
            }
        }

        // Only two colours leaves a long flat stretch between them. Its middle is the safest
        // place to stand when the edges have been smoothed.
        return ((from + to) / 2) + 1;
    }

    private static bool[] SplitAt(byte[] grey, int threshold) => Array.ConvertAll(grey, g => g < threshold);

    private static bool[] SplitLocally(byte[] grey, int width, int height)
    {
        var sums = new long[(width + 1) * (height + 1)];
        for (var y = 0; y < height; y++)
        {
            long row = 0;
            for (var x = 0; x < width; x++)
            {
                row += grey[(y * width) + x];
                sums[((y + 1) * (width + 1)) + x + 1] = sums[(y * (width + 1)) + x + 1] + row;
            }
        }

        var reach = Math.Max(8, Math.Min(width, height) / 10);
        var dark = new bool[grey.Length];

        for (var y = 0; y < height; y++)
        {
            var top = Math.Max(0, y - reach);
            var bottom = Math.Min(height, y + reach + 1);

            for (var x = 0; x < width; x++)
            {
                var left = Math.Max(0, x - reach);
                var right = Math.Min(width, x + reach + 1);
                var sum = sums[(bottom * (width + 1)) + right] - sums[(top * (width + 1)) + right] -
                          sums[(bottom * (width + 1)) + left] + sums[(top * (width + 1)) + left];

                dark[(y * width) + x] = (long)grey[(y * width) + x] * (bottom - top) * (right - left) < sum;
            }
        }

        return dark;
    }

    private static List<string> ReadAll(bool[] dark, int width, int height)
    {
        var image = new Bits(dark, width, height);
        var found = new List<string>();

        // Seen on more rows is likelier to be real. A page full of text makes a few false ones.
        var finders = FindSquares(image).OrderByDescending(f => f.Seen).Take(24).ToList();
        var used = new HashSet<Finder>();

        for (var a = 0; a < finders.Count; a++)
        {
            for (var b = a + 1; b < finders.Count; b++)
            {
                for (var c = b + 1; c < finders.Count; c++)
                {
                    if (used.Contains(finders[a]) || used.Contains(finders[b]) || used.Contains(finders[c])) continue;
                    if (Arrange(finders[a], finders[b], finders[c]) is not { } corner) continue;
                    if (ReadOne(image, corner.TopLeft, corner.TopRight, corner.BottomLeft) is not { } text) continue;

                    if (!found.Contains(text)) found.Add(text);
                    used.UnionWith([finders[a], finders[b], finders[c]]);
                }
            }
        }

        return found;
    }

    // ---- the three large squares ----

    /// <summary>A line through the middle of one is dark, light, dark, light, dark as 1:1:3:1:1, at any angle.</summary>
    private static List<Finder> FindSquares(Bits image)
    {
        var found = new List<Finder>();
        var runs = new int[5];

        for (var y = 0; y < image.Height; y++)
        {
            Array.Clear(runs);
            var state = 0;

            for (var x = 0; x <= image.Width; x++)
            {
                // One step past the end, so that a code cut off at its edge still counts.
                var isDark = x < image.Width && image.Dark(x, y);

                if (x < image.Width && isDark == (state % 2 == 0))
                {
                    runs[state]++;
                    continue;
                }

                if (state == 0 && runs[0] == 0) continue;

                if (state < 4)
                {
                    if (x < image.Width) runs[++state]++;
                    continue;
                }

                if (LooksRight(runs)) Consider(image, runs, x, y, found);

                // The last three runs may be the first three of the next one.
                (runs[0], runs[1], runs[2], runs[3], runs[4]) = (runs[2], runs[3], runs[4], 1, 0);
                state = 3;
            }
        }

        return found;
    }

    private static bool LooksRight(ReadOnlySpan<int> runs)
    {
        var total = 0;
        foreach (var run in runs)
        {
            if (run == 0) return false;
            total += run;
        }

        if (total < 7) return false;

        // Generous: at two and a half pixels to a module the runs are two or three.
        var module = total / 7.0;
        var slack = Math.Max(module * 0.5, 0.75);
        return Math.Abs(runs[0] - module) < slack && Math.Abs(runs[1] - module) < slack &&
               Math.Abs(runs[2] - (3 * module)) < 3 * slack &&
               Math.Abs(runs[3] - module) < slack && Math.Abs(runs[4] - module) < slack;
    }

    private static void Consider(Bits image, int[] runs, int end, int y, List<Finder> found)
    {
        var total = runs[0] + runs[1] + runs[2] + runs[3] + runs[4];
        var x = end - runs[4] - runs[3] - (runs[2] / 2.0);

        // Down through the same middle, then across again at the height that gives.
        if (Cross(image, x, y, 0, 1, total) is not { } down) return;
        var middleY = y + down.Offset;
        if (Cross(image, x, middleY, 1, 0, total) is not { } across) return;
        var middleX = x + across.Offset;
        if (Cross(image, middleX, middleY, 1, 1, total) is null) return;

        var module = (down.Total + across.Total) / 14.0;

        for (var i = 0; i < found.Count; i++)
        {
            var other = found[i];
            if (Math.Abs(other.X - middleX) > other.Module * 2 || Math.Abs(other.Y - middleY) > other.Module * 2) continue;
            if (Math.Abs(other.Module - module) > Math.Max(1, other.Module * 0.5)) continue;

            var n = other.Seen;
            found[i] = new Finder(
                ((other.X * n) + middleX) / (n + 1), ((other.Y * n) + middleY) / (n + 1),
                ((other.Module * n) + module) / (n + 1), n + 1);
            return;
        }

        found.Add(new Finder(middleX, middleY, module, 1));
    }

    /// <summary>
    /// The same five runs, walking out both ways from a point. How long they are together,
    /// and how far the middle of them is from where it started.
    /// </summary>
    private static (double Total, double Offset)? Cross(Bits image, double x, double y, int dx, int dy, int expected)
    {
        Span<int> runs = stackalloc int[5];
        var (startX, startY) = ((int)Math.Floor(x), (int)Math.Floor(y));
        if (!image.Dark(startX, startY)) return null;

        var back = Walk(image, startX, startY, -dx, -dy, runs, 2, -1, expected);
        var forth = Walk(image, startX + dx, startY + dy, dx, dy, runs, 2, 1, expected);
        if (!back || !forth || !LooksRight(runs)) return null;

        var before = 0;
        while (image.Dark(startX - (dx * (before + 1)), startY - (dy * (before + 1)))) before++;

        var total = runs[0] + runs[1] + runs[2] + runs[3] + runs[4];

        // Turned an eighth of the way round, a slanted walk is exactly half as many steps.
        if (total > expected * 2.5 || total * 2.5 < expected) return null;

        var middle = (dx != 0 ? startX : startY) - before + (runs[2] / 2.0);
        return (total, middle - (dx != 0 ? x : y));
    }

    private static bool Walk(Bits image, int x, int y, int dx, int dy, Span<int> runs, int from, int direction, int expected)
    {
        var state = from;
        var steps = 0;

        while (steps++ <= expected * 2)
        {
            var wanted = state % 2 == 0;

            if (!image.Has(x, y)) return state == from + (2 * direction) && runs[state] > 0;

            if (image.Dark(x, y) != wanted)
            {
                state += direction;
                if (state is < 0 or > 4) return true;
            }

            runs[state]++;
            x += dx;
            y += dy;
        }

        return false;
    }

    /// <summary>Which of three squares is which corner, if they could be corners at all.</summary>
    private static (Finder TopLeft, Finder TopRight, Finder BottomLeft)? Arrange(Finder a, Finder b, Finder c)
    {
        var least = Math.Min(a.Module, Math.Min(b.Module, c.Module));
        var most = Math.Max(a.Module, Math.Max(b.Module, c.Module));
        if (most > least * 1.6) return null;

        // The longest side is opposite the top left.
        double ab = Squared(a, b), bc = Squared(b, c), ca = Squared(c, a);
        if (ab >= bc && ab >= ca) (a, b, c) = (c, a, b);
        else if (ca >= ab && ca >= bc) (a, b, c) = (b, c, a);

        double one = Squared(a, b), two = Squared(a, c), across = Squared(b, c);
        if (one > two * 1.5 || two > one * 1.5) return null;
        if (Math.Abs(across - one - two) > across * 0.2) return null;

        var modules = Math.Sqrt(one) / least;
        // Fourteen on the smallest code, but its modules are measured along a row, and turned
        // an eighth of the way round they measure longer by the square root of two.
        if (modules is < 8 or > 200) return null;

        // Clockwise from the top left, with y going down.
        var turn = ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
        return turn > 0 ? (a, b, c) : (a, c, b);
    }

    private static double Squared(Finder a, Finder b) => ((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y));

    // ---- from three squares to a grid ----

    private static string? ReadOne(Bits image, Finder topLeft, Finder topRight, Finder bottomLeft)
    {
        var side = (Math.Sqrt(Squared(topLeft, topRight)) + Math.Sqrt(Squared(topLeft, bottomLeft))) / 2;

        // Runs along a row are longer when the code is turned, by up to the square root of two.
        var angle = Math.Atan2(topRight.Y - topLeft.Y, topRight.X - topLeft.X);
        var stretch = 1 / Math.Max(Math.Abs(Math.Cos(angle)), Math.Abs(Math.Sin(angle)));
        var module = (topLeft.Module + topRight.Module + bottomLeft.Module) / 3;

        // The measure is a little off, and on a large code a little is several modules. The
        // dotted line between the squares says which size it really is.
        var sizes = new List<(double Fit, int Size)>();
        var least = (side / module) + 7;
        var most = (side / (module / stretch)) + 7;

        for (var version = 1; version <= QrLayout.MaxVersion; version++)
        {
            var size = QrLayout.SizeOf(version);
            if (size < (least * 0.85) - 4 || size > (most * 1.15) + 4) continue;

            var fit = Dots(image, Grid.Of(size, topLeft, topRight, bottomLeft), size);
            if (fit > 0.75) sizes.Add((fit, size));
        }

        foreach (var (_, size) in sizes.OrderByDescending(s => s.Fit))
        {
            var grid = Grid.Of(size, topLeft, topRight, bottomLeft);
            if (QrMatrix.Read(Sample(image, grid, size)) is { } text) return text;

            // The fourth corner has a small square near it. Finding that one straightens a
            // code that is leaning, or whose squares were measured half a pixel out.
            if (size > 21 && FindFourth(image, grid, size) is { } fourth &&
                QrMatrix.Read(Sample(image, Grid.Of(size, topLeft, topRight, bottomLeft, fourth), size)) is { } mended)
            {
                return mended;
            }
        }

        return null;
    }

    private static double Dots(Bits image, Grid grid, int size)
    {
        var right = 0;
        for (var i = 8; i < size - 8; i++)
        {
            if (image.Dark(grid.At(i + 0.5, 6.5)) == (i % 2 == 0)) right++;
            if (image.Dark(grid.At(6.5, i + 0.5)) == (i % 2 == 0)) right++;
        }

        return right / (2.0 * (size - 16));
    }

    private static bool[,] Sample(Bits image, Grid grid, int size)
    {
        var dark = new bool[size, size];
        for (var row = 0; row < size; row++)
        {
            for (var column = 0; column < size; column++) dark[row, column] = image.Dark(grid.At(column + 0.5, row + 0.5));
        }

        return dark;
    }

    private static Spot? FindFourth(Bits image, Grid grid, int size)
    {
        var expected = size - 6.5;
        var best = 21;
        double sumX = 0, sumY = 0;
        var count = 0;

        for (var down = -3.0; down <= 3.0; down += 0.25)
        {
            for (var across = -3.0; across <= 3.0; across += 0.25)
            {
                var alike = 0;
                for (var row = -2; row <= 2; row++)
                {
                    for (var column = -2; column <= 2; column++)
                    {
                        var ring = Math.Max(Math.Abs(row), Math.Abs(column));
                        if (image.Dark(grid.At(expected + across + column, expected + down + row)) == (ring != 1)) alike++;
                    }
                }

                if (alike < best) continue;
                if (alike > best)
                {
                    best = alike;
                    sumX = sumY = count = 0;
                }

                sumX += expected + across;
                sumY += expected + down;
                count++;
            }
        }

        if (count == 0) return null;
        var (x, y) = grid.At(sumX / count, sumY / count);
        return new Spot(x, y);
    }

    /// <summary>Where a module is in the picture. Straight lines stay straight; nothing else is assumed.</summary>
    private readonly record struct Grid(double A, double B, double C, double D, double E, double F, double G, double H)
    {
        internal (double X, double Y) At(double column, double row)
        {
            var depth = (G * column) + (H * row) + 1;
            return (((A * column) + (B * row) + C) / depth, ((D * column) + (E * row) + F) / depth);
        }

        internal static Grid Of(int size, Finder topLeft, Finder topRight, Finder bottomLeft)
        {
            double reach = size - 7;
            var a = (topRight.X - topLeft.X) / reach;
            var b = (bottomLeft.X - topLeft.X) / reach;
            var d = (topRight.Y - topLeft.Y) / reach;
            var e = (bottomLeft.Y - topLeft.Y) / reach;
            return new Grid(a, b, topLeft.X - ((a + b) * 3.5), d, e, topLeft.Y - ((d + e) * 3.5), 0, 0);
        }

        /// <summary>With the small square as well: four points fix a surface seen at an angle.</summary>
        internal static Grid Of(int size, Finder topLeft, Finder topRight, Finder bottomLeft, Spot fourth)
        {
            (double U, double V, double X, double Y)[] pairs =
            [
                (3.5, 3.5, topLeft.X, topLeft.Y),
                (size - 3.5, 3.5, topRight.X, topRight.Y),
                (3.5, size - 3.5, bottomLeft.X, bottomLeft.Y),
                (size - 6.5, size - 6.5, fourth.X, fourth.Y),
            ];

            var rows = new double[8, 9];
            for (var i = 0; i < 4; i++)
            {
                var (u, v, x, y) = pairs[i];
                Put(i * 2, u, v, 1, 0, 0, 0, -u * x, -v * x, x);
                Put((i * 2) + 1, 0, 0, 0, u, v, 1, -u * y, -v * y, y);
            }

            for (var column = 0; column < 8; column++)
            {
                var pivot = column;
                for (var r = column + 1; r < 8; r++)
                {
                    if (Math.Abs(rows[r, column]) > Math.Abs(rows[pivot, column])) pivot = r;
                }

                if (Math.Abs(rows[pivot, column]) < 1e-12) return Of(size, topLeft, topRight, bottomLeft);

                for (var k = 0; k < 9; k++) (rows[column, k], rows[pivot, k]) = (rows[pivot, k], rows[column, k]);

                for (var r = 0; r < 8; r++)
                {
                    if (r == column) continue;
                    var factor = rows[r, column] / rows[column, column];
                    for (var k = column; k < 9; k++) rows[r, k] -= factor * rows[column, k];
                }
            }

            double Value(int i) => rows[i, 8] / rows[i, i];
            return new Grid(Value(0), Value(1), Value(2), Value(3), Value(4), Value(5), Value(6), Value(7));

            void Put(int row, params ReadOnlySpan<double> values)
            {
                for (var k = 0; k < values.Length; k++) rows[row, k] = values[k];
            }
        }
    }

    private sealed class Bits(bool[] dark, int width, int height)
    {
        internal int Width => width;

        internal int Height => height;

        internal bool Has(int x, int y) => x >= 0 && y >= 0 && x < width && y < height;

        internal bool Dark(int x, int y) => Has(x, y) && dark[(y * width) + x];

        internal bool Dark((double X, double Y) at) => Dark((int)Math.Floor(at.X), (int)Math.Floor(at.Y));
    }
}
