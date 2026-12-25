// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert.Tests;

internal static partial class Checks
{
    // ---- private details ----

    private static void DetailChecks()
    {
        var path = Make("details.jpg", FullJpeg(6));
        var found = PictureDetails.Read(path);
        string Of(DetailKind kind) => string.Join(" | ", found.Found.Where(d => d.Kind == kind).Select(static d => d.Value));

        Check("the place is shown", Of(DetailKind.Place).Contains("19.07603, 72.87777", StringComparison.Ordinal), Of(DetailKind.Place));
        Check("the city from two kinds of notes", Of(DetailKind.Place).Contains("Town", StringComparison.Ordinal) && Of(DetailKind.Place).Contains("City", StringComparison.Ordinal), Of(DetailKind.Place));
        Check("the date", Of(DetailKind.Date).Contains("2024-03-05 14:25", StringComparison.Ordinal), Of(DetailKind.Date));
        Check("the camera and its number", Of(DetailKind.Camera) == "SERIAL-99887 | Pretend Phone 7" || Of(DetailKind.Camera) == "Pretend Phone 7 | SERIAL-99887", Of(DetailKind.Camera));
        Check("people", Of(DetailKind.Person) is var people && people.Contains("Artist", StringComparison.Ordinal) && people.Contains("Owner", StringComparison.Ordinal) && people.Contains("Byline", StringComparison.Ordinal) && people.Contains("Writer", StringComparison.Ordinal), Of(DetailKind.Person));
        Check("words, program, small copy, film and the unknown",
            new[] { DetailKind.Words, DetailKind.Program, DetailKind.SmallCopy, DetailKind.Behind, DetailKind.Other }.All(found.Kinds.Contains), string.Join(", ", found.Kinds));

        // Three ways out: the same file without them, a new JPEG, and another format.
        foreach (var (what, target, steps) in new[]
        {
            ("the same picture", Same, new PictureSteps { RemoveDetails = true }),
            ("resized", Same, new PictureSteps { RemoveDetails = true, Resize = new(ResizeBy.Width, 100) }),
            ("as a new JPEG", To(Formats.Jpeg), new PictureSteps { RemoveDetails = true }),
            ("as a PNG", To(Formats.Png), new PictureSteps { RemoveDetails = true }),
            ("as a TIFF", To(Formats.Tiff), new PictureSteps { RemoveDetails = true }),
        })
        {
            var made = One(path, target, steps);
            Check($"{what}: made", made.Ok, made.Message);
            if (!made.Ok) continue;
            Check($"{what}: nothing private is in the file", !Holds(made.Output!, Secret) && !Holds(made.Output!, "Pretend") && !Holds(made.Output!, "2024:03:05") && !Holds(made.Output!, "SERIAL") && !Holds(made.Output!, "ftyp"));
            Check($"{what}: what went is said", made.Message.Contains("removed: place, dates, camera, names of people, words, program", StringComparison.Ordinal), made.Message);
            Check($"{what}: the colour profile stays", HasProfile(See(made.Output!)));
        }

        var clean = One(path, Same, new PictureSteps { RemoveDetails = true });
        Is("the right way up stays", PictureDetails.Read(clean.Output!).Orientation, 6);
        Check("and not a dot of the picture has changed", Difference(See(path).Dots, See(clean.Output!).Dots) == 0);

        // Notes that Windows itself chokes on.
        var odd = Make("odd notes.jpg", FullJpeg(6, isBroken: true));
        foreach (var target in new[] { Same, To(Formats.Jpeg), To(Formats.Png) })
        {
            var washed = One(odd, target, new PictureSteps { RemoveDetails = true });
            Check($"broken notes, {(target.KeepsFormat ? "same as now" : target.Name)}: the same", washed.Ok && !Holds(washed.Output!, Secret) && HasProfile(See(washed.Output!)), washed.Message);
        }

        // Asked independently, of Windows itself.
        using (var file = File.OpenRead(clean.Output!))
        {
            var notes = (BitmapMetadata)BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].Metadata;
            Check("Windows finds nothing either",
                notes.GetQuery("System.GPS.Latitude") is null && notes.DateTaken is null && notes.CameraModel is null && notes.CameraManufacturer is null && notes.Author is null);
            Is("but does find which way up", notes.GetQuery("System.Photo.Orientation") as ushort?, (ushort)6);
        }

        var nothing = Make("no details.jpg", Jpeg(Quarters(100, 80)));
        var same = One(nothing, Same, new PictureSteps { RemoveDetails = true });
        Check("a picture that says nothing: that is said", same.Ok && same.Message.Contains("no private details", StringComparison.Ordinal), same.Message);

        // Adobe RGB is sometimes only a word in the notes. Without it the colours are wrong.
        var adobe = Make("adobe.jpg", With(Jpeg(Quarters(200, 100)), ExifSegment(DetailRemover.Notes(6, true)!), Segment(0xFE, Latin(Secret))));
        foreach (var steps in new[] { new PictureSteps { RemoveDetails = true }, new PictureSteps { RemoveDetails = true, Resize = new(ResizeBy.Width, 50) }, new PictureSteps { Resize = new(ResizeBy.Width, 50) } })
            Check("Adobe RGB is still said", PictureDetails.Read(One(adobe, Same, steps).Output!).IsAdobeRgbByNote);
        Check("the notes it writes itself are read back", PictureDetails.Read(new MemoryStream(With(Jpeg(Quarters(20, 20)), ExifSegment(DetailRemover.Notes(8, true)!)))) is { Orientation: 8, IsAdobeRgbByNote: true, Found.Count: 0 });

        Check("a clock that was never set is no date",
            PictureDetails.Read(new MemoryStream(With(Jpeg(Quarters(20, 20)), ExifSegment(CameraNotes(new ExifList().Text(0x0132, "0000:00:00 00:00:00")))))).Found.Count == 0);

        // Notes that point at themselves, past the end, or claim to be endless.
        var broken = AllCameraNotes();
        var chance = new Random(5);
        var began = Stopwatch.GetTimestamp();
        var threw = 0;
        for (var i = 0; i < 400; i++)
        {
            var bytes = (byte[])broken.Clone();
            for (var n = 0; n < 6; n++) bytes[chance.Next(4, Math.Min(400, bytes.Length))] = (byte)chance.Next(256);
            try
            {
                PictureDetails.Read(new MemoryStream(With(Jpeg(Quarters(8, 8)), ExifSegment(bytes))));
            }
            catch (Exception)
            {
                threw++;
            }
        }

        Check("400 broken notes are read without a fault", threw == 0 && Stopwatch.GetElapsedTime(began).TotalSeconds < 20, $"{threw} threw, {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
    }

    private static void OtherKindsDetailChecks()
    {
        // PNG: every way it can hold words, camera notes that turn it, and a time.
        var png = Make("details.png", WithPieces(Png(Quarters(240, 320, StoredAs[6])),
            PngPiece("iCCP", [.. Latin("Swapped\0"), 0, .. Squeezed(SwappedProfile)]),
            PngPiece("eXIf", AllCameraNotes(6)),
            PngPiece("tEXt", Latin("Author\0Drawn by " + Secret)),
            PngPiece("zTXt", [.. Latin("Comment\0"), 0, .. Squeezed(Latin("Squeezed " + Secret))]),
            PngPiece("iTXt", [.. Latin("Title\0"), 0, 0, .. Latin("en\0\0"), .. Encoding.UTF8.GetBytes("Title " + Secret)]),
            PngPiece("iTXt", [.. Latin("XML:com.adobe.xmp\0"), 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(XmpNotes)]),
            PngPiece("tIME", [0x07, 0xE8, 3, 5, 14, 25, 36]),
            PngPiece("prVt", Latin(Secret))));

        var found = PictureDetails.Read(png);
        var said = string.Join(" | ", found.Found.Select(static d => $"{d.Kind}={d.Value}"));
        Check("PNG: all of it is found", new[] { "Drawn by", "Squeezed", "Title " + Secret, "Town", "Writer", "2024-03-05 14:25", "19.07603", "Other=" }.All(s => said.Contains(s, StringComparison.Ordinal)), said);

        var turned = See(One(png, To(Formats.Bmp)).Output!);
        // Its profile swaps red and green, and a BMP has no room for one.
        Check("PNG: turned by its notes", turned is { Width: 320, Height: 240, Corners: "GRBY" }, $"{turned.Width}x{turned.Height} {turned.Corners}");

        var clean = One(png, Same, new PictureSteps { RemoveDetails = true });
        Check("PNG: nothing private is in the file", clean.Ok && !Holds(clean.Output!, Secret) && !Holds(clean.Output!, "zTXt") && !Holds(clean.Output!, "Pretend"), clean.Message);
        Check("PNG: profile and picture stay", HasProfile(See(clean.Output!)) && Difference(See(png).Dots, See(clean.Output!).Dots) == 0 && PictureDetails.Read(clean.Output!).Orientation == 6);

        // GIF: a comment and an animation that has to go on moving.
        var gif = Encoded(new GifBitmapEncoder(), Quarters(80, 60), Quarters(80, 60, "YBGR"), Plain(80, 60, 90));
        byte[] comment = [0x21, 0xFE, (byte)Latin(Secret).Length, .. Latin(Secret), 0];
        var moving = Make("details.gif", [.. gif[..^1], .. comment, gif[^1]]);
        Check("GIF: the comment is found", PictureDetails.Read(moving).Found.Any(static d => d.Value.Contains(Secret, StringComparison.Ordinal)));
        var still = One(moving, Same, new PictureSteps { RemoveDetails = true });
        Check("GIF: it goes, and all three frames stay", still.Ok && !Holds(still.Output!, Secret) && See(still.Output!).Frames == 3, still.Message);

        // TIFF is one with its notes, so it is saved again, which loses nothing in a TIFF.
        var notes = new BitmapMetadata("tiff");
        notes.SetQuery("/ifd/{ushort=315}", "Artist " + Secret);
        notes.SetQuery("/ifd/{ushort=271}", "Pretend");
        var encoder = new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw };
        encoder.Frames.Add(BitmapFrame.Create(Photo(200, 150), null, notes, null));
        using (var to = new MemoryStream())
        {
            encoder.Save(to);
            var tiff = Make("details.tif", to.ToArray());
            Check("TIFF: found", PictureDetails.Read(tiff).Kinds.SequenceEqual([DetailKind.Camera, DetailKind.Person]), string.Join(", ", PictureDetails.Read(tiff).Found));
            var bare = One(tiff, Same, new PictureSteps { RemoveDetails = true });
            Check("TIFF: gone, and nothing lost", bare.Ok && !Holds(bare.Output!, Secret) && Difference(See(tiff).Dots, See(bare.Output!).Dots) == 0, bare.Message);
        }

        // WebP: the smallest there is, one dot, with notes put round it.
        if (!Formats.Images.Any(static f => f.ContainerFormat == Formats.WebP && f.CanDecode))
        {
            Console.WriteLine("        WebP cannot be read on this computer; not tried.");
            return;
        }

        var webp = System.Convert.FromBase64String("UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA==");
        static byte[] Piece(string name, byte[] body) => [.. Latin(name), .. BitConverter.GetBytes(body.Length), .. body, .. new byte[body.Length & 1]];
        byte[] inside = [.. Latin("WEBP"), .. Piece("VP8X", [0x0C, 0, 0, 0, 0, 0, 0, 0, 0, 0]), .. webp[12..], .. Piece("EXIF", AllCameraNotes(6)), .. Piece("XMP ", Encoding.UTF8.GetBytes(XmpNotes))];
        var noted = Make("details.webp", [.. Latin("RIFF"), .. BitConverter.GetBytes(inside.Length), .. inside]);
        found = PictureDetails.Read(noted);
        Check("WebP: found", found.Kinds.Contains(DetailKind.Place) && found.Kinds.Contains(DetailKind.Person) && found.Orientation == 6, string.Join(", ", found.Found));
        var washed = One(noted, Same, new PictureSteps { RemoveDetails = true });
        Check("WebP: gone, still a WebP, still turned", washed.Ok && !Holds(washed.Output!, Secret) && !Holds(washed.Output!, "Pretend") && See(washed.Output!).Container == Formats.WebP && PictureDetails.Read(washed.Output!).Orientation == 6, washed.Message);
        var bytes = File.ReadAllBytes(washed.Output!);
        Is("WebP: it knows its new size", BitConverter.ToInt32(bytes, 4), bytes.Length - 8);

        var other = One(noted, Same, new PictureSteps { Turn = Turn.Right });
        Check("WebP cannot be written, so a new one is another kind, and that is said", other.Ok && See(other.Output!).Container != Formats.WebP && other.Message.Contains("saved as", StringComparison.Ordinal), other.Message);
    }

    // ---- colours ----

    private static void ProfileChecks()
    {
        // The file says red; its profile says that this red is green.
        var path = Make("profile.jpg", With(Jpeg(Dots(120, 80, static (_, _) => (230, 20, 20, 255))), ProfileSegment()));
        var wanted = SeeInColour(path).At(0.5, 0.5);
        Check("the test profile swaps red and green", wanted is { Green: > 200, Red: < 80 }, $"{wanted}");

        static bool Near((int Red, int Green, int Blue, int Alpha) one, (int Red, int Green, int Blue, int Alpha) other) =>
            Math.Abs(one.Red - other.Red) < 12 && Math.Abs(one.Green - other.Green) < 12 && Math.Abs(one.Blue - other.Blue) < 12;

        foreach (var format in Formats.Writable)
        {
            var made = One(path, To(format.ContainerFormat));
            if (!made.Ok)
            {
                Check($"{format.Name}", false, made.Message);
                continue;
            }

            var seen = SeeInColour(made.Output!);
            Check($"{format.Name}: looks the same, {(seen.Profile is null ? "converted" : "with its profile")}", Near(seen.At(0.5, 0.5), wanted), $"{seen.At(0.5, 0.5)}, wanted {wanted}");
        }

        foreach (var (what, steps) in new[]
        {
            ("resized", new PictureSteps { Resize = new(ResizeBy.Width, 60) }), ("turned", new PictureSteps { Turn = Turn.Right }),
            ("under a size", new PictureSteps { MostBytes = 2_000 }), ("without details", new PictureSteps { RemoveDetails = true }),
        })
        {
            var seen = SeeInColour(One(path, Same, steps).Output!);
            Check($"{what}: looks the same", Near(seen.At(0.5, 0.5), wanted), $"{seen.At(0.5, 0.5)}");
        }

        // A red mark has to be red on this photo too, whose own red would be shown green.
        var logo = Make("red.png", Png(Dots(50, 50, static (_, _) => (230, 20, 20, 255))));
        var marked = SeeInColour(One(path, Same, new PictureSteps { Mark = new Mark("", logo, MarkPlace.Middle, 50, 100) }).Output!).At(0.5, 0.5);
        Check("a mark keeps its own colours", marked is { Red: > 190, Green: < 80 }, $"{marked}");

        var (shown, _) = PictureMaker.Preview(path, new PictureSteps { Turn = Turn.Right }, 100, default);
        var dot = DotsOf(shown)[..4];
        Check("the preview is in colours the page can show", dot[1] > 200 && dot[2] < 80, string.Join(' ', dot));

        var broken = Make("broken profile.jpg", With(Jpeg(Quarters(100, 80)), Segment(0xE2, Latin("ICC_PROFILE\0"), [1, 1], new byte[300])));
        var anyway = One(broken, To(Formats.Bmp));
        Check("a broken profile does not stop it", anyway.Ok && See(anyway.Output!).Corners == "RGBY", anyway.Message);
    }

    private static void PrintColourChecks()
    {
        // Four inks. No ink at all is white, and all of the first is a blue-green.
        var dots = new byte[200 * 100 * 4];
        for (var i = 0; i < dots.Length; i += 4) if (i / 4 % 200 < 100) dots[i] = 255;
        var inks = BitmapSource.Create(200, 100, 96, 96, PixelFormats.Cmyk32, null, dots, 200 * 4);

        foreach (var (name, bytes) in new[] { ("inks.jpg", Jpeg(inks)), ("inks.tif", Encoded(new TiffBitmapEncoder(), inks)) })
        {
            var path = Make(name, bytes);
            foreach (var (target, steps) in new[]
            {
                (To(Formats.Png), PictureSteps.Nothing), (To(Formats.Jpeg), new PictureSteps { Resize = new(ResizeBy.Width, 100) }),
                (Same, new PictureSteps { Mark = new Mark("Abc", null, MarkPlace.TopRight, 20, 50), RemoveDetails = true }),
            })
            {
                var made = One(path, target, steps);
                if (!made.Ok)
                {
                    Check($"{name} to {target.Name}", false, made.Message);
                    continue;
                }

                var seen = See(made.Output!);
                var (ink, paper) = (seen.At(0.25, 0.7), seen.At(0.75, 0.7));
                Check($"{name} to {(target.KeepsFormat ? "the same" : target.Name)}: ordinary colours",
                    seen.Format != PixelFormats.Cmyk32 && ink.Red < 90 && ink.Blue > 150 && paper is { Red: > 235, Green: > 235, Blue: > 235 }, $"{seen.Format} {ink} {paper}");
            }
        }

        var copy = One(Path.Combine(Folder, "inks.jpg"), Same);
        Is("left alone, it stays as it is", Hash(copy.Output!), Hash(Path.Combine(Folder, "inks.jpg")));
    }

    private static void SeeThroughChecks()
    {
        // Half solid red, a quarter half see-through, a quarter nothing, with black hidden under it.
        var path = Make("clear.png", Png(Dots(400, 200, static (x, y) => x < 200 ? (230, 20, 20, 255) : y < 100 ? (230, 20, 20, 128) : (0, 0, 0, 0), isSeeThrough: true)));

        var png = See(One(path, To(Formats.Png), new PictureSteps { Resize = new(ResizeBy.Width, 100), Turn = Turn.Half }).Output!);
        Check("stays see-through as a PNG", png.At(0.75, 0.5) is { Red: > 200, Alpha: 255 } && png.At(0.25, 0.75).Alpha is > 118 and < 138 && png.At(0.25, 0.25).Alpha == 0, $"{png.At(0.25, 0.75)} {png.At(0.25, 0.25)}");

        var edge = Enumerable.Range(0, 100).Select(x => png.At(x / 100.0, 0.25)).Where(static d => d.Alpha is > 20 and < 250).ToArray();
        Check("no dark seam along the edge", edge.All(static d => d.Red > 200), string.Join(' ', edge));

        var jpeg = See(One(path, To(Formats.Jpeg)).Output!);
        Check("on white as a JPEG, not on black", jpeg.At(0.75, 0.75) is { Red: > 245, Green: > 245, Blue: > 245 } && jpeg.At(0.75, 0.25) is { Red: > 220, Green: > 110 and < 160 }, $"{jpeg.At(0.75, 0.75)} {jpeg.At(0.75, 0.25)}");

        var marked = See(One(path, Same, new PictureSteps { Mark = new Mark("Abc", null, MarkPlace.BottomRight, 40, 100) }).Output!);
        var solid = Enumerable.Range(0, marked.Width * marked.Height).Count(i => i % 400 > 210 && i / 400 > 105 && marked.Dots[(i * 4) + 3] > 200);
        Check("a mark can be seen where nothing else is", solid > 100, $"{solid}");

        // Eight bits with a table of colours, one of which cannot be seen.
        var table = new BitmapPalette([Colors.Red, Colors.Lime, Color.FromArgb(0, 0, 0, 0)]);
        var letters = new byte[90 * 30];
        for (var i = 0; i < letters.Length; i++) letters[i] = (byte)(i % 90 / 30);
        var small = Make("table.png", Png(BitmapSource.Create(90, 30, 96, 96, PixelFormats.Indexed8, table, letters, 90)));
        var made = See(One(small, Same, new PictureSteps { Resize = new(ResizeBy.Width, 45) }).Output!);
        Check("a table of colours", made.At(0.15, 0.5) is { Red: > 240, Alpha: 255 } && made.At(0.5, 0.5) is { Green: > 240 } && made.At(0.85, 0.5).Alpha == 0, $"{made.At(0.15, 0.5)} {made.At(0.5, 0.5)} {made.At(0.85, 0.5)}");
    }

    // ---- awkward ones ----

    private static void HugeChecks()
    {
        // 300 million dots: more than a gigabyte if it were ever in memory whole.
        var path = MakeHuge("huge.png", 20000, 15000);
        var before = PeakOf(() =>
        {
            var made = One(path, To(Formats.Jpeg), new PictureSteps { Resize = new(ResizeBy.LongestSide, 1000), Turn = Turn.Right });
            var seen = made.Ok ? See(made.Output!) : null;
            Check("300 million dots, made small", seen is { Width: 750, Height: 1000 } && seen.At(0.5, 0.5).Red > 240 && seen.At(0.004, 0.5).Red < 60, made.Message);
        });
        Check("without reading it into memory", before < 200, $"{before:0} MB more");

        var whole = One(path, To(Formats.Bmp), new PictureSteps { Turn = Turn.Right, Mark = new Mark("Abc", null, MarkPlace.Middle, 20, 50) });
        Check("what will not go into memory is refused in words", whole.Ok || whole.Message is { Length: > 0 and < 120 }, whole.Message);
        if (whole.Output is not null) File.Delete(whole.Output);
        Console.WriteLine($"        (marked and turned whole: {(whole.Ok ? "done" : whole.Message)})");
    }

    private static void AnimatedChecks()
    {
        var gif = Make("moving.gif", Encoded(new GifBitmapEncoder(), Quarters(80, 60), Quarters(80, 60, "YBGR"), Plain(80, 60, 90)));
        var copy = One(gif, Same);
        Is("an animation that is left alone stays one", Hash(copy.Output!), Hash(gif));

        var made = One(gif, To(Formats.Png));
        Check("the first frame, and that is said", made.Ok && See(made.Output!) is { Frames: 1, Corners: "RGBY" } && made.Message.Contains("first frame of 3", StringComparison.Ordinal), made.Message);

        var smaller = One(gif, Same, new PictureSteps { Resize = new(ResizeBy.Width, 40) });
        Check("the same when it is resized", smaller.Ok && See(smaller.Output!) is { Width: 40, Height: 30, Corners: "RGBY" } && smaller.Message.Contains("first frame of 3", StringComparison.Ordinal), smaller.Message);

        var pages = Make("pages.tif", Encoded(new TiffBitmapEncoder(), Quarters(80, 60), Plain(80, 60, 90)));
        var one = One(pages, To(Formats.Png));
        Check("a TIFF with two pages: the first, and that is said", one.Ok && See(one.Output!).Corners == "RGBY" && one.Message.Contains("first frame of 2", StringComparison.Ordinal), one.Message);
    }

    private static void DamagedChecks()
    {
        var good = Jpeg(Photo(800, 600), 90);
        var png = Png(Photo(300, 200));
        var spoiled = (byte[])png.Clone();
        for (var i = png.Length / 2; i < (png.Length / 2) + 400; i++) spoiled[i] ^= 0x5A;

        foreach (var (name, bytes, mayWork) in new (string, byte[], bool)[]
        {
            ("empty.jpg", [], false), ("words.jpg", Encoding.UTF8.GetBytes("This is not a picture."), false), ("noise.png", [.. Enumerable.Range(0, 5000).Select(static i => (byte)(i * 7919 >> 3))], false),
            ("head only.jpg", good[..200], false), ("head only.png", png[..33], false), ("half.jpg", good[..(good.Length / 2)], true), ("half.png", png[..(png.Length / 2)], true),
            ("spoiled.png", spoiled, true), ("wrong name.png", good, true),
        })
        {
            var path = Make(name, bytes);
            foreach (var (target, steps) in new[] { (To(Formats.Png), PictureSteps.Nothing), (Same, new PictureSteps { RemoveDetails = true }), (OnePdf, PictureSteps.Nothing) })
            {
                var folder = Out();
                var made = One(path, target, steps, into: folder);
                var where = target.KeepsFormat ? "cleaned" : "to " + target.Name;
                if (made.Ok)
                {
                    // A few wrong bytes in the middle of a file are not noticed by Windows, nor here.
                    var isSaid = name is "wrong name.png" or "spoiled.png" || made.Message.Contains("breaks off", StringComparison.Ordinal);
                    Check($"{name}, {where}: used, and what is wrong is said", mayWork && isSaid, made.Message);
                }
                else
                {
                    Check($"{name}, {where}: refused in words, nothing left", FilesIn(folder).Length == 0 && made.Message is { Length: > 10 } && !made.Message.Contains("0x", StringComparison.Ordinal) && !made.Message.Contains("Exception", StringComparison.Ordinal),
                        $"{made.Message} / {string.Join(", ", FilesIn(folder))}");
                }

                Console.WriteLine($"          {made.Message}");
            }
        }
    }

    /// <summary>
    /// The same HEIC with a note that it is to be shown a quarter to the left, put in by hand because
    /// Windows never writes one. Null when the file is not laid out as Windows lays it out today.
    /// </summary>
    private static byte[]? TurnedHeic(byte[] heic)
    {
        const int Turn = 9;
        const int Link = 1;
        int At(string box) => heic.AsSpan().IndexOf(Latin(box)) - 4;
        int Size(int at) => BinaryPrimitives.ReadInt32BigEndian(heic.AsSpan(at));
        var (meta, properties, container, links, free) = (At("meta"), At("iprp"), At("ipco"), At("ipma"), At("free"));

        // One picture with three facts about it, and spare room after them, so that nothing else moves.
        if (meta < 0 || container < 0 || free < links || links != container + Size(container) || Size(free) < 8 + Turn + Link
            || BinaryPrimitives.ReadInt32BigEndian(heic.AsSpan(links + 12)) != 1 || heic[links + 18] != 3 || Size(links) != 22)
        {
            return null;
        }

        var made = new List<byte>();
        made.AddRange(heic.AsSpan(0, links));
        made.AddRange([0, 0, 0, Turn, .. Latin("irot"), 1]);
        made.AddRange(heic.AsSpan(links, 22));
        made.Add(0x84);    // The fourth fact, and it may not be passed over.
        made.AddRange(heic.AsSpan(links + 22, free + 8 - links - 22));
        made.AddRange(heic.AsSpan(free + 8 + Turn + Link));

        var bytes = made.ToArray();
        void Resize(int at, int size) => BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(at), size);
        Resize(meta, Size(meta) + Turn + Link);
        Resize(properties, Size(properties) + Turn + Link);
        Resize(container, Size(container) + Turn);
        Resize(links + Turn, 23);
        bytes[links + Turn + 18] = 4;
        Resize(free + Turn + Link, Size(free) - Turn - Link);
        return bytes;
    }

    private static readonly string[] OnEveryPhone = ["19.07603", "2024-03-05 14:25", "Pretend"];

    /// <summary>A HEIC from <see cref="TurnedHeic"/> with its notes exchanged for these, at the end of the file.</summary>
    private static byte[] NotedHeic(byte[] heic, byte[] notes)
    {
        byte[] item = [0, 0, 0, 6, .. Latin("Exif\0\0"), .. notes];
        byte[] made = [.. heic, .. item];
        var places = heic.AsSpan().IndexOf(Latin("iloc")) - 4;
        var last = places + BinaryPrimitives.ReadInt32BigEndian(made.AsSpan(places));
        BinaryPrimitives.WriteInt32BigEndian(made.AsSpan(last - 8), heic.Length);
        BinaryPrimitives.WriteInt32BigEndian(made.AsSpan(last - 4), item.Length);
        var data = heic.AsSpan().IndexOf(Latin("mdat")) - 4;
        BinaryPrimitives.WriteInt32BigEndian(made.AsSpan(data), made.Length - data);
        return made;
    }

    private static void HeicChecks()
    {
        var heic = Formats.Images.FirstOrDefault(static f => f.ContainerFormat == Formats.Heic);
        if (heic is not { CanEncode: true, CanDecode: true })
        {
            Console.WriteLine($"        HEIC: read {heic?.CanDecode == true}, write {heic?.CanEncode == true}. Not tried on this computer.");
            return;
        }

        var made = One(Make("for heic.png", Png(Quarters(320, 240))), To(Formats.Heic));
        if (!made.Ok)
        {
            // The container can be written while the codec for what goes in it is not installed.
            Console.WriteLine($"        HEIC could not be written: {made.Message}. Not tried further.");
            return;
        }

        var back = One(made.Output!, To(Formats.Jpeg), new PictureSteps { Turn = Turn.Right });
        var seen = See(back.Output!);
        Check("HEIC and back, turned once", seen is { Width: 240, Height: 320, Corners: "BRYG" }, $"{seen.Width}x{seen.Height} {seen.Corners}");
        var clean = One(made.Output!, Same, new PictureSteps { RemoveDetails = true });
        Check("HEIC without details", clean.Ok, clean.Message);

        // A phone does not turn the dots of a HEIC, it writes beside them how to turn them.
        if (TurnedHeic(File.ReadAllBytes(One(Make("for turned heic.png", Png(Quarters(320, 240))), To(Formats.Heic)).Output!)) is not { } turned)
        {
            Console.WriteLine("        HEIC with a turn in it: Windows here lays the file out in a way this check does not know. Not tried.");
        }
        else
        {
            var phone = Make("turned by the phone.heic", turned);
            var upright = See(One(phone, To(Formats.Png)).Output!);
            Check("HEIC turned by the phone comes out upright, once", upright is { Width: 240, Height: 320, Corners: "GYRB" }, $"{upright.Width}x{upright.Height} {upright.Corners}");

            // A phone writes the turn in its notes as well, beside the place. It still counts once.
            var full = Make("a phone's own.heic", NotedHeic(turned, AllCameraNotes(8)));
            var said = string.Join(" | ", PictureDetails.Read(full).Found.Select(static d => $"{d.Kind}={d.Value}"));
            Check("HEIC: place, date and camera are found", OnEveryPhone.All(s => said.Contains(s, StringComparison.Ordinal)), said);
            var seenFull = See(One(full, To(Formats.Png)).Output!);
            Check("HEIC turned in both places is turned once", seenFull.Corners == "GYRB", seenFull.Corners);

            foreach (var target in new[] { Same, To(Formats.Jpeg), To(Formats.Heic) })
            {
                var bare = One(full, target, new PictureSteps { RemoveDetails = true });
                Check($"HEIC to {(target.KeepsFormat ? "the same" : target.Name)}: nothing private is in the file", bare.Ok && !Holds(bare.Output!, Secret) && !Holds(bare.Output!, "Pretend") && See(bare.Output!).Corners == "GYRB", bare.Message);
            }
        }

        var less = One(made.Output!, Same, new PictureSteps { MostBytes = 100_000 });
        Check("HEIC under a size", less.Ok, less.Message);
    }

    private static void FileNameChecks()
    {
        var bytes = Jpeg(Quarters(60, 40));
        foreach (var name in new[] { "गोवा की छुट्टी.jpg", "東京タワー 🗼.jpg", "Москва — ночь.jpg", "a.b.c.jpg", "[number] [date].jpg", "100% & more; #1 'x'.jpg", "UPPER.JPG" })
        {
            var made = One(Make(name, bytes), To(Formats.Png));
            Check(name, made.Ok && Path.GetFileName(made.Output) == Path.GetFileNameWithoutExtension(name) + ".png" && See(made.Output!).Corners == "RGBY", made.Message + made.Output);
        }

        // As long as Windows allows. The number for a second one has to fit as well.
        var longName = string.Concat(Enumerable.Repeat("photo🏖", 40))[..250];
        var source = Make(longName + ".jpg", bytes);
        var into = Out();
        var (first, second) = (One(source, To(Formats.JpegXr), into: into), One(source, To(Formats.JpegXr), into: into));
        Check("a name of 254 letters, twice", first.Ok && second.Ok && first.Output != second.Output && File.Exists(first.Output) && File.Exists(second.Output), $"{first.Message} {second.Message}");

        var deep = Path.Combine(Folder, string.Join('\\', Enumerable.Repeat("a rather long folder name", 12)));
        var far = One(Make("near.jpg", bytes), To(Formats.Png), into: deep);
        Check("a path of more than 260 letters", far.Ok && far.Output!.Length > 260 && File.Exists(far.Output), far.Message);

        // A folder that may be looked into and not written to.
        var shut = new DirectoryInfo(Out());
        shut.Create();
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        var rules = shut.GetAccessControl();
        rules.AddAccessRule(rule);
        shut.SetAccessControl(rules);
        var refused = One(source, To(Formats.Png), into: shut.FullName);
        rules.RemoveAccessRule(rule);
        shut.SetAccessControl(rules);
        Check("a folder that may not be written to", !refused.Ok && refused.Message == "no permission to write there" && FilesIn(shut.FullName).Length == 0, refused.Message);
    }

    // ---- memory ----

    /// <summary>Everything this program held at the worst moment, in megabytes.</summary>
    private static double _peak;

    /// <summary>Megabytes more than before, at the worst moment.</summary>
    private static double PeakOf(Action work)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var me = Process.GetCurrentProcess();
        me.Refresh();
        var (start, most) = (me.PrivateMemorySize64, 0L);
        using var done = new ManualResetEventSlim();
        var watch = new Thread(() =>
        {
            using var it = Process.GetCurrentProcess();
            do
            {
                it.Refresh();
                most = Math.Max(most, it.PrivateMemorySize64);
            }
            while (!done.Wait(5));
        }) { IsBackground = true };
        watch.Start();
        work();
        done.Set();
        watch.Join();
        _peak = most / 1e6;
        return (most - start) / 1e6;
    }

    /// <summary>A shorter batch than the one by hand: does the second half need more than the first?</summary>
    private static void MemoryChecks()
    {
        var photos = Enumerable.Range(1, 3).Select(static i => Make($"batch {i}.jpg", Jpeg(Photo(3000, 2000, i), 85))).ToArray();
        var steps = new PictureSteps { Resize = new(ResizeBy.LongestSide, 1600), Mark = new Mark("© Asha", null, MarkPlace.BottomRight, 30, 70), RemoveDetails = true };
        double Batch(int count) => PeakOf(() =>
        {
            var told = new Told();
            var files = Enumerable.Range(0, count).Select(i => photos[i % photos.Length]).ToArray();
            ConvertJob.RunAsync(files, Same, new ConvertOptions(85, Out()) { Steps = steps }, told, default).GetAwaiter().GetResult();
            Check($"{count} photos of 6 million dots", told.All.Count == count && told.All.All(static o => o.Ok), told.All.FirstOrDefault(static o => !o.Ok)?.Message);
        });

        var (few, many) = (Batch(6), Batch(24));
        Console.WriteLine($"        {few:0} MB more for 6, {many:0} MB more for 24");
        Check("four times as many need no more memory", many < Math.Max(150, few * 1.6), $"{few:0} and {many:0} MB");
    }

    /// <summary>By hand. Photos of 2 to 12 million dots, some of them turned, as from a phone.</summary>
    private static int MeasureMemory(int count)
    {
        var sizes = new[] { (4000, 3000), (3000, 2000), (4032, 3024), (1920, 1080), (3264, 2448), (4000, 2250) };
        var photos = sizes.Select(static (s, i) => Make($"photo {i}.jpg", With(Jpeg(Photo(s.Item1, s.Item2, i + 1), 88), ExifSegment(AllCameraNotes(i % 2 == 0 ? 6 : 1))))).ToArray();
        var files = Enumerable.Range(0, count).Select(i => photos[i % photos.Length]).ToArray();
        Console.WriteLine($"{count} photos, {photos.Sum(static p => new FileInfo(p).Length) / 1e6 / photos.Length:0.0} MB each on average");

        foreach (var (what, target, steps) in new[]
        {
            ("resize to 1920, watermark, no details", Same, new PictureSteps { Resize = new(ResizeBy.LongestSide, 1920), Mark = new Mark("© Asha", null, MarkPlace.BottomRight, 30, 70), RemoveDetails = true }),
            ("under 500 KB, square", Same, new PictureSteps { MostBytes = 500_000, Shape = Shape.Square }),
            ("details only", Same, new PictureSteps { RemoveDetails = true }),
            ("one PDF", OnePdf, PictureSteps.Nothing),
            ("one PDF, resized", OnePdf, new PictureSteps { Resize = new(ResizeBy.LongestSide, 1600) }),
        })
        {
            var into = Out();
            var told = new Told();
            var marks = new List<double>();
            var began = Stopwatch.GetTimestamp();
            var peak = PeakOf(() =>
            {
                using var me = Process.GetCurrentProcess();
                var watched = new Told(_ =>
                {
                    if (told.All.Count % Math.Max(1, count / 4) != 0) return;
                    me.Refresh();
                    marks.Add(me.PrivateMemorySize64 / 1e6);
                });
                var both = new Told(o =>
                {
                    told.Report(o);
                    ((IProgress<ConvertOutcome>)watched).Report(o);
                });
                ConvertJob.RunAsync(files, target, new ConvertOptions(85, into) { Steps = steps }, both, default).GetAwaiter().GetResult();
            });
            var seconds = Stopwatch.GetElapsedTime(began).TotalSeconds;
            Console.WriteLine($"{what}: {told.All.Count(static o => o.Ok)} of {count} done in {seconds:0} s ({seconds * 1000 / count:0} ms each); " +
                $"at most {_peak:0} MB, {peak:0} MB more than before; in use after each quarter: {string.Join(", ", marks.Select(static m => $"{m:0}"))} MB");
            Directory.Delete(into, recursive: true);
        }

        using var all = Process.GetCurrentProcess();
        Console.WriteLine($"Largest working set of the whole process: {all.PeakWorkingSet64 / 1e6:0} MB");
        return 0;
    }
}
