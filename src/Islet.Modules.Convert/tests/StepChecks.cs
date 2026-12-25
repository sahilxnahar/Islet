// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert.Tests;

internal static partial class Checks
{
    // ---- arithmetic ----

    private static void PlanChecks()
    {
        static string Of(int width, int height, Resize? resize = null, Shape shape = Shape.AsItIs)
        {
            var plan = PicturePlan.For(width, height, new PictureSteps { Resize = resize ?? Resize.Nothing, Shape = shape });
            return $"{plan.Crop.X},{plan.Crop.Y} {plan.Crop.Width}x{plan.Crop.Height} > {plan.Width}x{plan.Height}";
        }

        Is("nothing asked, nothing done", Of(4000, 3000), "0,0 4000x3000 > 4000x3000");
        Is("longest side of a wide one", Of(4000, 3000, new(ResizeBy.LongestSide, 1000)), "0,0 4000x3000 > 1000x750");
        Is("longest side of a tall one", Of(3000, 4000, new(ResizeBy.LongestSide, 1000)), "0,0 3000x4000 > 750x1000");
        Is("exact width", Of(4000, 3000, new(ResizeBy.Width, 800)), "0,0 4000x3000 > 800x600");
        Is("exact height", Of(4000, 3000, new(ResizeBy.Height, 600)), "0,0 4000x3000 > 800x600");
        Is("inside a box", Of(4000, 1000, new(ResizeBy.Fit, 1920, 1080)), "0,0 4000x1000 > 1920x480");
        Is("half", Of(401, 301, new(ResizeBy.Percent, 50)), "0,0 401x301 > 200x150");
        Is("a small one is not made bigger", Of(400, 300, new(ResizeBy.LongestSide, 1000)), "0,0 400x300 > 400x300");
        Is("nor by a percentage", Of(400, 300, new(ResizeBy.Percent, 200)), "0,0 400x300 > 400x300");
        Is("unless it is asked for", Of(400, 300, new(ResizeBy.LongestSide, 1000, 0, MayEnlarge: true)), "0,0 400x300 > 1000x750");
        Is("never less than one dot", Of(5000, 2, new(ResizeBy.LongestSide, 10)), "0,0 5000x2 > 10x1");
        Is("a square from the middle", Of(4000, 3000, shape: Shape.Square), "500,0 3000x3000 > 3000x3000");
        Is("16:9 from the middle", Of(4000, 3000, shape: Shape.SixteenByNine), "0,375 4000x2250 > 4000x2250");
        Is("4:3 of a wide one", Of(1920, 1080, shape: Shape.FourByThree), "240,0 1440x1080 > 1440x1080");
        Is("a tall one gets a tall shape", Of(3000, 4000, shape: Shape.SixteenByNine), "375,0 2250x4000 > 2250x4000");
        Is("cropped before it is resized", Of(4000, 3000, new(ResizeBy.LongestSide, 1000), Shape.Square), "500,0 3000x3000 > 1000x1000");
        Is("one dot stays one dot", Of(1, 1, new(ResizeBy.LongestSide, 100), Shape.SixteenByNine), "0,0 1x1 > 1x1");
    }

    private static void NameChecks()
    {
        var date = new DateTime(2024, 3, 5, 14, 25, 36);
        string Of(string pattern, string old = "IMG_1", int place = 7, int count = 120) => NamePattern.Make(pattern, old, place, count, date);

        Is("the old name", Of("[name]"), "IMG_1");
        Is("numbers sort", Of("Goa [number]"), "Goa 007");
        Is("two places at least", Of("Goa [number]", count: 5), "Goa 07");
        Is("the date", Of("[date] [name]"), "2024-03-05 IMG_1");
        Is("large and small letters", Of("[NAME]-[Number]"), "IMG_1-007");
        Is("nothing typed keeps the old name", Of("  "), "IMG_1");
        Is("signs Windows does not allow", Of("a/b:c*?\"<>|\\ [number]"), "a-b-c------- 007");
        Is("no way out of the folder", Of("..\\..\\[name]"), "..-..-IMG_1");
        Is("dots and spaces at the end", Of("photo. . "), "photo");
        Is("only dots", Of("..."), "IMG_1");
        Is("a printer's name", Of("con"), "_con");
        Is("a printer's name with an ending", Of("LPT1.[number]"), "_LPT1.007");
        Is("an old name that looks like a pattern", Of("[name] [number]", "[date]"), "[date] 007");
        Is("other languages", Of("गोवा [number] 🏖"), "गोवा 007 🏖");
    }

    // ---- which way up ----

    /// <summary>
    /// How a picture whose corners are RGBY is stored, for each number a camera can write. By the
    /// words of the standard: where the first row and the first column belong.
    /// </summary>
    private static readonly string[] StoredAs = ["", "RGBY", "GRYB", "YBGR", "BYRG", "RBGY", "GYRB", "YGBR", "BRYG"];

    private static void UprightChecks()
    {
        for (var number = 1; number <= 8; number++)
        {
            var (width, height) = number >= 5 ? (240, 320) : (320, 240);
            var path = Make($"turned {number}.jpg", With(Jpeg(Quarters(width, height, StoredAs[number])), ExifSegment(AllCameraNotes(number))));

            var png = One(path, To(Formats.Png));
            var seen = See(png.Output!);
            Check($"camera's number {number}: upright as a PNG", seen is { Width: 320, Height: 240, Corners: "RGBY" }, $"{seen.Width}x{seen.Height} {seen.Corners}");

            // Same format: still upright, and the note must not turn it a second time.
            var jpeg = One(path, To(Formats.Jpeg));
            seen = See(jpeg.Output!);
            Check($"camera's number {number}: upright as a JPEG, once",
                seen is { Width: 320, Height: 240, Corners: "RGBY" } && PictureDetails.Read(jpeg.Output!).Orientation == 1,
                $"{seen.Width}x{seen.Height} {seen.Corners}, says {PictureDetails.Read(jpeg.Output!).Orientation}");

            foreach (var (turn, corners) in new[] { (Turn.Right, "BRYG"), (Turn.Half, "YBGR"), (Turn.Left, "GYRB") })
            {
                var steps = new PictureSteps { Turn = turn, Shape = Shape.Square, Resize = new(ResizeBy.LongestSide, 100) };
                seen = See(One(path, To(Formats.Png), steps).Output!);
                if (seen is not { Width: 100, Height: 100 } || seen.Corners != corners)
                    Check($"camera's number {number}, {turn}, cropped and resized", false, $"{seen.Width}x{seen.Height} {seen.Corners}, wanted {corners}");
                else _passed++;
            }
        }

        // Off the middle by colour: the crop has to be of the picture as it is seen.
        var tall = Make("tall.jpg", With(Jpeg(Dots(400, 200, static (x, _) => x < 100 ? (230, 20, 20, 255) : (20, 20, 230, 255))), ExifSegment(AllCameraNotes(6))));
        var cropped = See(One(tall, To(Formats.Png), new PictureSteps { Shape = Shape.Square }).Output!);
        Check("a tall photo cropped: the top quarter is cut off", cropped is { Width: 200, Height: 200, Corners: "BBBB" } && cropped.At(0.5, 0.02).Blue > 128,
            $"{cropped.Width}x{cropped.Height} {cropped.Corners}");

        var wide = See(One(tall, To(Formats.Png)).Output!);
        Check("and before that, it was at the top", wide is { Width: 200, Height: 400 } && wide.At(0.5, 0.1).Red > 128 && wide.At(0.5, 0.4).Blue > 128);
    }

    // ---- formats ----

    private static void FormatChecks()
    {
        var photo = Make("photo.png", Png(Quarters(320, 240)));
        foreach (var format in Formats.Writable)
        {
            var made = One(photo, To(format.ContainerFormat));
            Check($"to {format.Name}", made.Ok, made.Message);
            if (!made.Ok) continue;
            var seen = See(made.Output!);
            Check($"{format.Name} read back", seen is { Width: 320, Height: 240, Corners: "RGBY" } && seen.Container == format.ContainerFormat, $"{seen.Width}x{seen.Height} {seen.Corners}");
            Check($"{format.Name} is called {format.Extension}", made.Output!.EndsWith("photo" + format.Extension, StringComparison.Ordinal), made.Output);
        }

        var low = new FileInfo(One(Make("grain.png", Png(Photo(400, 300))), To(Formats.Jpeg), quality: 40).Output!).Length;
        var high = new FileInfo(One(Path.Combine(Folder, "grain.png"), To(Formats.Jpeg), quality: 95).Output!).Length;
        Check("the quality is used", low * 2 < high, $"{low} and {high} bytes");

        // Sixteen bits a colour are kept where the new format has them.
        var deep = new byte[64 * 64 * 6];
        for (var i = 0; i < deep.Length; i += 2) (deep[i], deep[i + 1]) = ((byte)(i / 2), 100);
        var path = Make("deep.png", Png(BitmapSource.Create(64, 64, 96, 96, PixelFormats.Rgb48, null, deep, 64 * 6)));
        Is("sixteen bits stay sixteen", See(One(path, To(Formats.Tiff)).Output!).Format, PixelFormats.Rgb48);
        Is("also when it is resized", See(One(path, To(Formats.Png), new PictureSteps { Resize = new(ResizeBy.Width, 32) }).Output!).Format, PixelFormats.Rgb48);
    }

    /// <summary>"Same as now".</summary>
    private static void KeepChecks()
    {
        var jpeg = Make("keep.jpeg", FullJpeg(6));
        var copied = One(jpeg, Same);
        Is("nothing to do: the same file, dot for dot", Hash(copied.Output!), Hash(jpeg));
        Check("with its own ending", copied.Output!.EndsWith("keep.jpeg", StringComparison.Ordinal), copied.Output);

        var smaller = new PictureSteps { Resize = new(ResizeBy.LongestSide, 120) };
        foreach (var (name, bytes, container) in new (string, byte[], Guid)[]
        {
            ("a.jpg", Jpeg(Quarters(320, 240)), Formats.Jpeg), ("a.png", Png(Quarters(320, 240)), Formats.Png),
            ("a.bmp", Encoded(new BmpBitmapEncoder(), Quarters(320, 240)), Formats.Bmp), ("a.tif", Encoded(new TiffBitmapEncoder(), Quarters(320, 240)), Formats.Tiff),
        })
        {
            var made = One(Make(name, bytes), Same, smaller);
            var seen = See(made.Output!);
            Check($"{name} resized stays what it is", seen is { Width: 120, Height: 90, Corners: "RGBY" } && seen.Container == container, $"{seen.Width}x{seen.Height} {seen.Corners} {made.Output}");
        }

        // The camera's notes go along, brought up to date.
        var kept = One(jpeg, Same, smaller);
        var details = PictureDetails.Read(kept.Output!);
        Check("resizing keeps the camera's notes", details.Kinds.Contains(DetailKind.Place) && details.Kinds.Contains(DetailKind.Camera) && details.Taken == new DateTime(2024, 3, 5, 14, 25, 36),
            string.Join(", ", details.Found));
        Is("but not which way up, which has been done", details.Orientation, 1);
        Check("nor the small copy of the old picture", !details.Kinds.Contains(DetailKind.SmallCopy), string.Join(", ", details.Kinds));
        Is("not a byte of it", File.ReadAllBytes(kept.Output!).AsSpan().IndexOf(ScanOf(Jpeg(Quarters(40, 30)))), -1);
        using (var file = File.OpenRead(kept.Output!))
        {
            var notes = (BitmapMetadata)BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].Metadata;
            Is("Windows can read them too", $"{notes.GetQuery("/app1/ifd/{ushort=272}")} {notes.GetQuery("/app1/ifd/exif/{ushort=36867}")} {notes.GetQuery("/app1/ifd/{ushort=274}")}", "Pretend Phone 7 2024:03:05 14:25:36 1");
        }

        var broken = One(Make("keep broken.jpg", FullJpeg(6, isBroken: true)), Same, smaller);
        Check("also when they are slightly broken", broken.Ok && See(broken.Output!) is { Width: 90 or 120 } && PictureDetails.Read(broken.Output!).Kinds.Contains(DetailKind.Camera), broken.Message);

        var artist = new BitmapMetadata("tiff");
        artist.SetQuery("/ifd/{ushort=315}", "Artist " + Secret);
        var encoder = new TiffBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Quarters(320, 240), null, artist, null));
        using var tiff = new MemoryStream();
        encoder.Save(tiff);
        var smallTiff = One(Make("keep.tif", tiff.ToArray()), Same, smaller);
        Check("a TIFF keeps its notes as well", smallTiff.Ok && See(smallTiff.Output!) is { Width: 120, Corners: "RGBY" } && PictureDetails.Read(smallTiff.Output!).Kinds.Contains(DetailKind.Person), smallTiff.Message);
    }

    // ---- size in dots ----

    private static void ResizeChecks()
    {
        var path = Make("size.png", Png(Quarters(400, 200)));
        foreach (var (what, resize, width, height) in new[]
        {
            ("longest side", new Resize(ResizeBy.LongestSide, 100), 100, 50), ("width", new Resize(ResizeBy.Width, 200), 200, 100),
            ("height", new Resize(ResizeBy.Height, 50), 100, 50), ("a quarter", new Resize(ResizeBy.Percent, 25), 100, 50),
            ("not enlarged", new Resize(ResizeBy.Width, 800), 400, 200), ("enlarged when asked", new Resize(ResizeBy.Width, 800, 0, true), 800, 400),
        })
        {
            var seen = See(One(path, Same, new PictureSteps { Resize = resize }).Output!);
            Check(what, seen.Width == width && seen.Height == height && seen.Corners == "RGBY", $"{seen.Width}x{seen.Height} {seen.Corners}");
        }

        // Fine lines have to become grey. Picking every tenth dot would give black, white or stripes.
        var lines = Make("lines.png", Png(Dots(1000, 1000, static (x, _) => x % 2 == 0 ? (0, 0, 0, 255) : (255, 255, 255, 255))));
        var grey = See(One(lines, Same, new PictureSteps { Resize = new(ResizeBy.Width, 100) }).Output!);
        var tones = Enumerable.Range(5, 90).Select(x => grey.At(x / 100.0, 0.5).Red).ToArray();
        Check("fine lines are averaged", tones.Min() > 100 && tones.Max() < 156, $"{tones.Min()} to {tones.Max()}");

        var tiny = Make("tiny.png", Png(Plain(1, 1, 200)));
        foreach (var steps in new[]
        {
            new PictureSteps { Resize = new(ResizeBy.Percent, 10) }, new PictureSteps { Shape = Shape.SixteenByNine, Turn = Turn.Left },
            new PictureSteps { Mark = new Mark("Hello", null, MarkPlace.Middle, 50, 80) }, new PictureSteps { MostBytes = 100_000 }, new PictureSteps { RemoveDetails = true },
        })
        {
            var made = One(tiny, To(Formats.Jpeg), steps);
            Check("a picture of one dot", made.Ok && See(made.Output!) is { Width: 1, Height: 1 }, made.Message);
        }
    }

    // ---- size in bytes ----

    private static void LimitChecks()
    {
        var photo = Make("big.jpg", Jpeg(Photo(1600, 1200), 98));
        var before = new FileInfo(photo).Length;

        foreach (var kilobytes in new[] { 500, 200, 50 })
        {
            var made = One(photo, Same, new PictureSteps { MostBytes = kilobytes * 1000 });
            var size = made.Ok ? new FileInfo(made.Output!).Length : -1;
            Check($"{before / 1000} KB to under {kilobytes} KB, and close to it", made.Ok && size <= kilobytes * 1000 && size > kilobytes * 600, $"{size}: {made.Message}");
        }

        var kept = One(photo, Same, new PictureSteps { MostBytes = 500_000 });
        Check("pixels are kept when the quality alone will do", See(kept.Output!) is { Width: 1600, Height: 1200 }, kept.Message);

        // The best that fits: one step better would not.
        var quality = int.Parse(kept.Message[(kept.Message.LastIndexOf(' ') + 1)..], CultureInfo.InvariantCulture);
        var next = One(photo, To(Formats.Jpeg), quality: quality + 1);
        Check("it is the best quality that fits", new FileInfo(next.Output!).Length > 500_000 || quality == 90, $"quality {quality}, one more is {new FileInfo(next.Output!).Length}");

        var fixedSize = One(photo, Same, new PictureSteps { MostBytes = 5_000, MayShrink = false });
        Check("without fewer pixels it cannot be done, and that is said", !fixedSize.Ok && fixedSize.Output is null && fixedSize.Message.Contains("without fewer pixels", StringComparison.Ordinal), fixedSize.Message);

        var folder = Out();
        var impossible = One(photo, Same, new PictureSteps { MostBytes = 100 }, into: folder);
        Check("a hundred bytes is not possible, and that is said", !impossible.Ok && impossible.Message.StartsWith("cannot be made as small as 100 bytes", StringComparison.Ordinal), impossible.Message);
        Is("and nothing is left behind", FilesIn(folder).Length, 0);

        var png = Make("big.png", Png(Photo(900, 700)));
        var less = One(png, Same, new PictureSteps { MostBytes = 300_000 });
        Check("a PNG gets fewer pixels", less.Ok && new FileInfo(less.Output!).Length is <= 300_000 and > 200_000 && See(less.Output!) is { Width: < 900 } it && it.Container == Formats.Png, less.Message);

        var small = Make("small.jpg", Jpeg(Quarters(100, 80)));
        Is("one that is small enough already is left as it is", Hash(One(small, Same, new PictureSteps { MostBytes = 500_000 }).Output!), Hash(small));
        var clean = One(Make("small notes.jpg", FullJpeg()), Same, new PictureSteps { MostBytes = 500_000, RemoveDetails = true });
        Check("also without its private details", clean.Ok && !Holds(clean.Output!, Secret), clean.Message);
    }

    // ---- watermark ----

    private static void MarkChecks()
    {
        foreach (var tone in new byte[] { 0, 60, 128, 200, 255 })
        {
            var plain = Make($"plain {tone}.png", Png(Plain(600, 400, tone)));
            var seen = See(One(plain, Same, new PictureSteps { Mark = new Mark("© Asha", null, MarkPlace.BottomRight, 40, 70) }).Output!);
            var tones = Enumerable.Range(0, 600 * 400).Select(i => (int)seen.Dots[i * 4]).ToArray();
            var (dark, light) = (tones.Min(), tones.Max());
            Check($"can be read on a tone of {tone}", light - dark > 90, $"{dark} to {light}");
        }

        // Where it goes: which ninth of the picture has changed the most.
        var grey = Make("plain.png", Png(Plain(900, 900, 128)));
        foreach (var place in Enum.GetValues<MarkPlace>())
        {
            var seen = See(One(grey, Same, new PictureSteps { Mark = new Mark("Abc", null, place, 20, 100) }).Output!);
            var changed = new int[9];
            for (var i = 0; i < 900 * 900; i++) if (Math.Abs(seen.Dots[i * 4] - 128) > 20) changed[(i / 900 / 300 * 3) + (i % 900 / 300)]++;
            Is($"at {place}", (MarkPlace)Array.IndexOf(changed, changed.Max()), place);
        }

        int Changed(int size, int strength)
        {
            var seen = See(One(grey, Same, new PictureSteps { Mark = new Mark("Abc", null, MarkPlace.Middle, size, strength) }).Output!);
            return Enumerable.Range(0, 900 * 900).Sum(i => Math.Abs(seen.Dots[i * 4] - 128));
        }

        var (little, large, weak) = (Changed(20, 80), Changed(60, 80), Changed(60, 20));
        Check("a larger one is larger", large > little * 3, $"{little} and {large}");
        Check("a weaker one is weaker", weak * 3 < large && weak > 0, $"{weak} and {large}");

        // The same share of a small and of a large picture, so that a batch looks alike.
        double Share(int side)
        {
            var seen = See(One(Make($"side {side}.png", Png(Plain(side, side, 128))), Same, new PictureSteps { Mark = new Mark("Abc", null, MarkPlace.Middle, 50, 100) }).Output!);
            return Enumerable.Range(0, side * side).Count(i => Math.Abs(seen.Dots[i * 4] - 128) > 20) / (double)(side * side);
        }

        var (small, big) = (Share(200), Share(2000));
        Check("in proportion to the picture", Math.Abs(small - big) < 0.02, $"{small:0.000} and {big:0.000}");

        // A logo: half of it cannot be seen, the other half is red.
        var logo = Make("logo.png", Png(Dots(200, 100, static (x, _) => x < 100 ? (230, 20, 20, 255) : (0, 0, 0, 0), isSeeThrough: true)));
        var marked = See(One(grey, Same, new PictureSteps { Mark = new Mark("", logo, MarkPlace.Middle, 40, 100) }).Output!);
        var (left, right) = (marked.At(0.4, 0.5), marked.At(0.62, 0.5));
        Check("a picture as the mark", left is { Red: > 200, Green: < 60 } && right is { Red: > 110 and < 146 }, $"{left} {right}");

        // A photo of a logo, held sideways.
        var turned = Make("logo turned.jpg", With(Jpeg(Quarters(200, 400, StoredAs[6])), ExifSegment(AllCameraNotes(6))));
        marked = See(One(grey, Same, new PictureSteps { Mark = new Mark("", turned, MarkPlace.Middle, 50, 100) }).Output!);
        Check("a mark that was photographed sideways is upright", marked.At(0.4, 0.45) is { Red: > 180, Green: < 80 } && marked.At(0.6, 0.45) is { Green: > 180, Red: < 80 } && marked.At(0.4, 0.55) is { Blue: > 180 },
            $"{marked.At(0.4, 0.45)} {marked.At(0.6, 0.45)} {marked.At(0.4, 0.55)}");

        var gone = One(grey, Same, new PictureSteps { Mark = new Mark("", Path.Combine(Folder, "not there.png"), MarkPlace.Middle, 50, 100) });
        Check("a mark that is gone is said", !gone.Ok && gone.Output is null, gone.Message);

        foreach (var text in new[] { "गोवा २०२६", "東京", "Привет", "🏖 Beach", new string('W', 100) })
        {
            var seen = See(One(grey, Same, new PictureSteps { Mark = new Mark(text, null, MarkPlace.Middle, 80, 100) }).Output!);
            var columns = Enumerable.Range(0, 900 * 900).Where(i => Math.Abs(seen.Dots[i * 4] - 128) > 20).Select(static i => i % 900).ToArray();
            Check($"text: {text[..Math.Min(12, text.Length)]}", columns.Length > 100 && columns.Min() > 20 && columns.Max() < 880, columns.Length == 0 ? "nothing" : $"{columns.Min()} to {columns.Max()}");
        }

        // The preview is made by the same steps, only smaller.
        var steps = new PictureSteps { Shape = Shape.Square, Resize = new(ResizeBy.Width, 1000), Mark = new Mark("Abc", null, MarkPlace.TopLeft, 40, 100) };
        var source = Make("preview.png", Png(Quarters(2000, 1500)));
        var (shown, plan) = PictureMaker.Preview(source, steps, 500, default);
        Check("the preview says the real size", plan is { Width: 1000, Height: 1000 } && shown is { PixelWidth: 500, PixelHeight: 500, IsFrozen: true }, $"{plan} {shown.PixelWidth}");
        var real = See(One(source, Same, steps).Output!);
        var half = DotsOf(new TransformedBitmap(BitmapSource.Create(1000, 1000, 96, 96, PixelFormats.Bgra32, null, real.Dots, 4000), new ScaleTransform(0.5, 0.5)));
        var apart = Difference(half, DotsOf(shown));
        Check("and looks like what is made", apart < 3, $"{apart:0.00}");
    }
}
