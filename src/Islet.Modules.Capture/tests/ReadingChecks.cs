// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Modules.Capture.Qr;

namespace Islet.Modules.Capture.Tests;

internal static partial class Checks
{
    /// <summary>A line as recognition gives it, with letters of one width.</summary>
    private static ReadLine Line(string text, double left, double top, double height = 14)
    {
        const double Each = 8;
        var words = new List<ReadWord>();
        var at = left;
        foreach (var word in text.Split(' '))
        {
            words.Add(new ReadWord(word, at, top, word.Length * Each, height));
            at += (word.Length + 1) * Each;
        }

        return new ReadLine(words);
    }

    private static void FlowChecks()
    {
        Console.WriteLine("Joining lines");
        var nl = Environment.NewLine;

        ReadLine[] paragraph =
        [
            Line("The recogniser gives back lines, and a", 0, 0),
            Line("paragraph on a screen is several of them", 0, 22),
            Line("that belong together.", 0, 44),
        ];
        Check("a wrapped paragraph is one line again",
            TextFlow.Join(paragraph, false) == "The recogniser gives back lines, and a paragraph on a screen is several of them that belong together.");
        Check("unless the breaks are to be kept", TextFlow.Join(paragraph, true).Split(nl).Length == 3);

        Check("a list stays a list, its longest entry included",
            TextFlow.Join([Line("Open", 0, 0), Line("Open recent file", 0, 22), Line("Save", 0, 44), Line("Close", 0, 66)], false) ==
            string.Join(nl, "Open", "Open recent file", "Save", "Close"));

        Check("a wider gap is a new paragraph",
            TextFlow.Join([.. paragraph, Line("Another one begins here and it is long", 0, 92), Line("enough to be wrapped as well.", 0, 114)], false)
                .Split(nl + nl).Length == 2);

        Check("bullets keep to themselves and their own text runs on",
            TextFlow.Join(
                [Line("• the first point goes on for longer than", 0, 0), Line("one line", 16, 22), Line("• the second point", 0, 44)], false) ==
            $"• the first point goes on for longer than one line{nl}• the second point");
        Check("so do numbered lines",
            TextFlow.Join([Line("1. a step that fills the whole of its line", 0, 0), Line("2. and the next one", 0, 22)], false).Contains(nl, StringComparison.Ordinal));

        Check("a word split by a hyphen is mended",
            TextFlow.Join([Line("Something about character recog-", 0, 0), Line("nition on a screen", 0, 22)], false) ==
            "Something about character recognition on a screen");
        Check("a dash before a name is not",
            TextFlow.Join([Line("Something about the city of Stratford-", 0, 0), Line("Upon a river of the same", 0, 22)], false).Contains("Stratford- Upon", StringComparison.Ordinal));

        Check("Chinese is not given spaces",
            TextFlow.Spaced(["屏", "幕", "截", "图"]) == "屏幕截图" && TextFlow.Spaced(["使用", "Windows", "截图"]) == "使用 Windows 截图");
        Check("a second column starts on a new line",
            TextFlow.Join([Line("left column text that is quite long here", 0, 0), Line("right column", 400, 0)], false).Contains(nl, StringComparison.Ordinal));

        ReadLine[] mirrored = [.. paragraph.Select(l => new ReadLine([.. l.Words.Select(w => w with { Left = 400 - w.Right })]))];
        Check("the same is true of a language read from the right", !TextFlow.Join(mirrored, false, rightToLeft: true).Contains(nl, StringComparison.Ordinal));
        Check("nothing gives nothing", TextFlow.Join([], false).Length == 0);
    }

    // ---- QR codes ----

    private static bool[,] Modules(string picture)
    {
        var rows = picture.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var dark = new bool[rows.Length, rows.Length];
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows.Length; c++) dark[r, c] = rows[r][c] == '#';
        }

        return dark;
    }

    private static Pixels Drawn(bool[,] dark, double module, double angle, Color ink, Color paper, int width = 0)
    {
        var count = dark.GetLength(0);
        var side = (count + 8) * module;
        var size = Math.Max(width, (int)Math.Ceiling(side * 1.45));
        var visual = new DrawingVisual();

        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(paper), null, new Rect(0, 0, size, size));
            dc.PushTransform(new RotateTransform(angle, size / 2.0, size / 2.0));

            var shape = new GeometryGroup { FillRule = FillRule.Nonzero };
            for (var r = 0; r < count; r++)
            {
                for (var c = 0; c < count; c++)
                {
                    if (dark[r, c])
                        shape.Children.Add(new RectangleGeometry(new Rect(((size - side) / 2) + ((c + 4) * module), ((size - side) / 2) + ((r + 4) * module), module, module)));
                }
            }

            dc.DrawGeometry(new SolidColorBrush(ink), null, shape);
        }

        var target = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return Pixels.From(target);
    }

    private static void QrChecks()
    {
        Console.WriteLine("QR codes");

        foreach (var (text, picture) in QrSamples.All)
        {
            var dark = Modules(picture);
            var size = dark.GetLength(0);
            Check($"{size} across: read from its modules", QrMatrix.Read(dark) == text);
            Check($"{size} across: on a page, at 125% scaling", Only(Drawn(dark, 3.75, 0, Colors.Black, Colors.White), text));
            Check($"{size} across: light on dark", Only(Drawn(dark, 4, 0, Colors.White, Color.FromRgb(0x15, 0x14, 0x1A)), text));
            Check($"{size} across: turned an eighth", Only(Drawn(dark, 5, 45, Colors.Black, Colors.White), text));
            Check($"{size} across: turned", Only(Drawn(dark, 5, 30, Color.FromRgb(0x1E, 0x40, 0x90), Color.FromRgb(0xFF, 0xEE, 0xCC)), text));
        }

        var (address, sample) = QrSamples.All[1];
        var code = Modules(sample);

        // The logo people put in the middle.
        var middle = code.GetLength(0) / 2;
        for (var r = middle - 1; r <= middle + 1; r++)
        {
            for (var c = middle - 1; c <= middle + 1; c++) code[r, c] = true;
        }

        Check("a small logo in the middle is mended", QrMatrix.Read(code) == address);

        for (var r = 9; r < code.GetLength(0); r++)
        {
            for (var c = 9; c < code.GetLength(0); c++) code[r, c] = (r + c) % 2 == 0;
        }

        Check("too much damage is no answer, and not a wrong one", QrMatrix.Read(code) is null);

        Check("two codes side by side are both read", QrReader.Read(Beside(Drawn(Modules(QrSamples.All[0].Picture), 4, 0, Colors.Black, Colors.White, 200), Drawn(Modules(sample), 4, 0, Colors.Black, Colors.White, 200))).Count == 2);
        Check("a page of text has none", QrReader.Read(Write(["There is no code on this page at all,", "only words, some boxes [] and dots ::::", "||| | || ||| ## # ## ###"], 16)).Count == 0);
        Check("neither has one colour, nor one pixel", QrReader.Read(Pixels.Blank(200, 100)).Count == 0 && QrReader.Read(Pixels.Blank(1, 1)).Count == 0);

        // The worked example in Annex I of the standard: "01234567", version 1-M.
        byte[] block =
        [
            0x10, 0x20, 0x0C, 0x56, 0x61, 0x80, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11,
            0xA5, 0x24, 0xD4, 0xC1, 0xED, 0x36, 0xC7, 0x87, 0x2C, 0x55,
        ];
        var right = (byte[])block.Clone();
        Check("the standard's own example is taken as right", ReedSolomon.Correct(block, 10) && block.AsSpan().SequenceEqual(right));
        foreach (var at in (int[])[0, 7, 15, 18, 25]) block[at] ^= 0x5A;
        Check("five wrong bytes in it are mended", ReedSolomon.Correct(block, 10) && block.AsSpan().SequenceEqual(right));
        Check("the standard's example of the format", QrMatrix.FormatBits(0b00_101) == 0b100000011001110);

        Check("an address is known for one", QrWindow.LooksLikeAddress("https://example.com/a") && QrWindow.LooksLikeAddress("HTTP://EXAMPLE.COM") && !QrWindow.LooksLikeAddress("hello") && !QrWindow.LooksLikeAddress("javascript:x"));
        Check("characters that hide are shown", QrWindow.Plain("exa\u202Emple\u200B") == "exa[U+202E]mple[U+200B]");
    }

    private static bool Only(Pixels picture, string text) => QrReader.Read(picture) is [var one] && one == text;

    private static Pixels Beside(Pixels left, Pixels right)
    {
        var both = Pixels.Blank(left.Width + right.Width, Math.Max(left.Height, right.Height));
        both.Fill(Rect(0, 0, both.Width, both.Height), new Rgb(255, 255, 255));
        for (var y = 0; y < both.Height; y++)
        {
            for (var x = 0; x < both.Width; x++)
            {
                if (x < left.Width && y < left.Height) both.Set(x, y, left.At(x, y));
                else if (x >= left.Width && y < right.Height) both.Set(x, y, right.At(x - left.Width, y));
            }
        }

        return both;
    }

    // ---- recognition ----

    private static void ReadingChecks()
    {
        Console.WriteLine("Text from a picture");

        var installed = TextReader.Installed();
        Check("a language that does not exist is not a crash", TextReader.Describe("not a language!") is null);
        Check("nor is one Windows cannot read", TextReader.ReadAsync(Pixels.Blank(50, 50), "hi-IN").GetAwaiter().GetResult() is null);

        var english = installed.FirstOrDefault(l => l.Tag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        if (english is null)
        {
            Console.WriteLine("  skip  this computer has no English text recognition, so nothing was read");
            return;
        }

        string Read(Pixels picture, bool breaks = false) =>
            TextReader.ReadAsync(picture, english.Tag).GetAwaiter().GetResult()!.ToText(breaks);

        string[] lines = ["Invoice 20418 for Mira Fernandes", "Total due 1,284.50 by 14 March"];
        var expected = string.Join(Environment.NewLine, lines);
        Check("a drawn picture is read exactly", Read(Write(lines, 20), true) == expected);
        Check("so is the size of an ordinary menu", Read(Write(lines, 15), true) == expected);
        Check("and light on dark", Read(Write(lines, 16, ink: Colors.White, paper: Color.FromRgb(0x15, 0x14, 0x1A)), true) == expected);

        string[] wrapped =
        [
            "A paragraph that the window has wrapped where it ran out of",
            "room should come back as one line, because the person who is",
            "copying it wants the sentence and not the width of the window.",
        ];
        Check("and a wrapped paragraph comes back whole", Read(Write(wrapped, 16)) == string.Join(' ', wrapped));

        var tight = Write(["Close"], 15, 200);
        var close = Pixels.Blank(42, 14);
        for (var y = 0; y < close.Height; y++)
        {
            for (var x = 0; x < close.Width; x++) close.Set(x, y, tight.At(x + 9, y + 13));
        }

        Check("a word dragged round closely is still found", Read(close) == "Close");
        Check("an empty picture has no text", Read(Pixels.Blank(300, 80)).Length == 0);

        var wide = TextReader.Prepare(Pixels.Blank(9990, 20), 10000);
        Check("a picture is never made larger than Windows takes", wide.Width <= 10000);
    }
}
