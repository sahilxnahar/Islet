// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Capture.Tests;

internal static partial class Checks
{
    /// <summary>
    /// The one that matters most. Two pictures that differ only in what is hidden have to
    /// come out as the same file, byte for byte. If they do, there is nothing in the file
    /// that depends on what was hidden, so there is nothing to work it out from.
    /// </summary>
    private static void HiddenChecks()
    {
        Console.WriteLine("Hiding part of a picture");

        var area = Rect(-200, 60, 320, 120);
        var from = new Point(-150.5, 80.5);
        var to = new Point(-31.5, 119.5);
        var hide = new Mark(MarkKind.Hide, from, to, Colors.Red, 4);
        var hidden = Rect(50, 20, 120, 40);
        Check("it covers the pixels under both corners", hide.HiddenArea == Rect(-151, 80, 120, 40));

        // In the picture's own terms: the mark's corner is one pixel left of -150.
        hidden = Rect(-151 + 200, 20, 120, 40);

        Mark[] others =
        [
            new(MarkKind.Arrow, new Point(-190, 70), new Point(-100, 100), Colors.Blue, 5),
            new(MarkKind.Text, new Point(-140, 85), new Point(-140, 85), Colors.Yellow, 4) { Text = "over" },
        ];

        foreach (var (name, marks) in new (string, Mark[])[]
                 {
                     ("alone", [hide]),
                     ("then drawn over", [hide, .. others]),
                     ("over a drawing", [.. others, hide]),
                 })
        {
            foreach (var format in (PictureFormat[])[PictureFormat.Png, PictureFormat.Jpeg])
            {
                var one = SavedWith("4929 1234 5678 9010", area, hidden, marks, format);
                var two = SavedWith("the quick brown fox", area, hidden, marks, format);
                Check($"{format}, {name}: the file is the same whatever was under it", one.AsSpan().SequenceEqual(two));
            }
        }

        var different = SavedWith("4929 1234 5678 9010", area, hidden, [], PictureFormat.Png)
            .AsSpan().SequenceEqual(SavedWith("the quick brown fox", area, hidden, [], PictureFormat.Png));
        Check("and with nothing hidden the two do differ, so the check can fail", !different);

        var saved = Decode(SavedWith("4929 1234 5678 9010", area, hidden, [hide], PictureFormat.Png));
        Check("every hidden pixel in the file is black", All(saved, hidden, c => c == Rgb.Black));
        Check("and the ones round it are untouched",
            saved.At(hidden.Left - 1, hidden.Top) == new Rgb(255, 255, 255) && saved.At(hidden.Right, hidden.Bottom - 1) == new Rgb(255, 255, 255));

        var covered = Decode(SavedWith("x", area, hidden, [.. others, hide], PictureFormat.Png));
        Check("one drawn over an arrow hides the arrow", All(covered, hidden, c => c == Rgb.Black));

        // The copy goes by the same road as the file, so the pixels are asked for there too.
        var picture = Secret("4929 1234 5678 9010", area, hidden);
        ClipboardCopy.Put(FinishedPicture.Make(picture, area, [hide]));
        var copied = Pixels.From(_copied!.GetImage());
        Check("what is copied has it hidden as well", All(copied, hidden, c => c == Rgb.Black));
    }

    private static Pixels Secret(string text, Islet.Core.ScreenRect area, Islet.Core.ScreenRect under)
    {
        var picture = Pixels.Blank(area.Width, area.Height);
        picture.Fill(Rect(0, 0, area.Width, area.Height), new Rgb(255, 255, 255));

        var written = Write([text], 14, under.Width);
        for (var y = 0; y < Math.Min(under.Height, written.Height); y++)
        {
            for (var x = 0; x < under.Width; x++) picture.Set(under.Left + x, under.Top + y, written.At(x, y));
        }

        return picture;
    }

    private static byte[] SavedWith(string text, Islet.Core.ScreenRect area, Islet.Core.ScreenRect under, Mark[] marks, PictureFormat format)
    {
        var folder = NewFolder();
        var path = PictureFile.Save(FinishedPicture.Make(Secret(text, area, under), area, marks), folder, format, When);
        return File.ReadAllBytes(path);
    }

    private static readonly DateTime When = new(2026, 12, 24, 9, 5, 7, DateTimeKind.Local);

    private static string NewFolder() => Path.Combine(Islet.Core.Log.Directory, "pictures", Guid.NewGuid().ToString("N"));

    private static Pixels Decode(byte[] file) =>
        Pixels.From(BitmapFrame.Create(new MemoryStream(file), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad));

    private static bool All(Pixels picture, Islet.Core.ScreenRect area, Func<Rgb, bool> test)
    {
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                if (!test(picture.At(x, y))) return false;
            }
        }

        return true;
    }

    private static void MarkChecks()
    {
        Console.WriteLine("Drawing");

        var area = Rect(-100, -50, 200, 100);
        var red = Color.FromRgb(0xE5, 0x1C, 0x23);
        var ink = new Rgb(0xE5, 0x1C, 0x23);

        Pixels Made(params Mark[] marks)
        {
            var paper = Pixels.Blank(area.Width, area.Height);
            paper.Fill(Rect(0, 0, 200, 100), new Rgb(255, 255, 255));
            return Pixels.From(FinishedPicture.Make(paper, area, marks));
        }

        var line = Made(new Mark(MarkKind.Line, new Point(-80, 0), new Point(80, 0), red, 4));
        Check("a line is where it was drawn, on a desktop that starts below nought",
            line.At(100, 50) == ink && line.At(100, 45) == new Rgb(255, 255, 255));

        var box = Made(new Mark(MarkKind.Box, new Point(-80, -30), new Point(80, 30), red, 4));
        Check("a box is hollow", box.At(20, 50) == ink && box.At(100, 20) == ink && box.At(100, 50) == new Rgb(255, 255, 255));

        var arrow = Made(new Mark(MarkKind.Arrow, new Point(-80, 0), new Point(80, 0), red, 4));
        int Tall(Pixels picture, int x) => Enumerable.Range(0, 100).Count(y => picture.At(x, y) == ink);
        Check("an arrow is widest near the end it was dragged to", Tall(arrow, 164) > Tall(arrow, 40) + 4);
        Check("and comes to a point there", arrow.At(178, 50) != new Rgb(255, 255, 255) && arrow.At(184, 50) == new Rgb(255, 255, 255));

        var step = Made(new Mark(MarkKind.Step, new Point(0, 0), new Point(0, 0), red, 4) { Number = 7 });
        Check("a step is a disc with a number in it",
            step.At(100 - 11, 50) == ink && Enumerable.Range(93, 14).Any(x => Enumerable.Range(43, 14).Any(y => step.At(x, y).G > 200)));

        var text = Made(new Mark(MarkKind.Text, new Point(-90, -20), default, red, 4) { Text = "Here" });
        Check("text is drawn", Enumerable.Range(0, 60).Any(x => text.At(12 + x, 45) == ink));

        var plain = Pixels.Blank(3, 1);
        plain.Set(1, 0, new Rgb(1, 2, 3));
        Check("with nothing drawn, not one pixel changes", Pixels.From(FinishedPicture.Make(plain, Rect(0, 0, 3, 1), [])).Data.AsSpan().SequenceEqual(plain.Data));
    }

    private static void FileChecks()
    {
        Console.WriteLine("Saving");

        var folder = NewFolder();
        var source = ThreeScreens().Crop(Rect(-40, 50, 90, 60));
        var picture = source.ToBitmap();

        var png = PictureFile.Save(picture, folder, PictureFormat.Png, When);
        Check("the name is the time", Path.GetFileName(png) == "Screenshot 2026-12-24 09.05.07.png");
        Check("a PNG has exactly the pixels of the screen", Decode(File.ReadAllBytes(png)).Data.AsSpan().SequenceEqual(source.Data));

        var again = PictureFile.Save(picture, folder, PictureFormat.Png, When);
        Check("a second in the same second does not replace the first",
            Path.GetFileName(again) == "Screenshot 2026-12-24 09.05.07 (2).png" && File.Exists(png));

        var jpeg = PictureFile.Save(picture, folder, PictureFormat.Jpeg, When);
        var bytes = File.ReadAllBytes(jpeg);
        Check("a JPEG is one", jpeg.EndsWith(".jpg", StringComparison.Ordinal) && bytes[0] == 0xFF && bytes[1] == 0xD8);

        var frame = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Check("with no thumbnail in it to hold an earlier picture", frame.Thumbnail is null);
    }

    private static void ColourChecks()
    {
        Console.WriteLine("Colours as text");

        (Rgb Colour, string Hex, string Rgb, string Hsl)[] known =
        [
            (new(0, 0, 0), "#000000", "rgb(0, 0, 0)", "hsl(0, 0%, 0%)"),
            (new(255, 255, 255), "#FFFFFF", "rgb(255, 255, 255)", "hsl(0, 0%, 100%)"),
            (new(255, 0, 0), "#FF0000", "rgb(255, 0, 0)", "hsl(0, 100%, 50%)"),
            (new(0, 255, 0), "#00FF00", "rgb(0, 255, 0)", "hsl(120, 100%, 50%)"),
            (new(0, 0, 255), "#0000FF", "rgb(0, 0, 255)", "hsl(240, 100%, 50%)"),
            (new(128, 128, 128), "#808080", "rgb(128, 128, 128)", "hsl(0, 0%, 50%)"),
            (new(102, 51, 153), "#663399", "rgb(102, 51, 153)", "hsl(270, 50%, 40%)"),
            (new(255, 165, 0), "#FFA500", "rgb(255, 165, 0)", "hsl(39, 100%, 50%)"),
            (new(255, 0, 1), "#FF0001", "rgb(255, 0, 1)", "hsl(0, 100%, 50%)"),
        ];

        foreach (var (colour, hex, rgb, hsl) in known)
        {
            Check($"{hex} three ways",
                ColourText.Write(colour, ColourFormat.Hex) == hex && ColourText.Write(colour, ColourFormat.Rgb) == rgb &&
                ColourText.Write(colour, ColourFormat.Hsl) == hsl);
        }

        var same = true;
        for (var i = 0; i < 4096; i++)
        {
            var colour = new Rgb((byte)(i * 7), (byte)(i * 13), (byte)(i >> 4));
            same &= ColourText.TryReadHex(ColourText.Write(colour, ColourFormat.Hex), out var back) && back == colour;
        }

        Check("HEX reads back as itself", same);
        Check("nonsense does not", !ColourText.TryReadHex("#12345", out _) && !ColourText.TryReadHex("#12345G", out _) && !ColourText.TryReadHex(null, out _));

        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("ar-SA");
        Check("and it is the same in every region", ColourText.Write(new Rgb(102, 51, 153), ColourFormat.Hsl) == "hsl(270, 50%, 40%)");
        System.Globalization.CultureInfo.CurrentCulture = before;
    }
}
