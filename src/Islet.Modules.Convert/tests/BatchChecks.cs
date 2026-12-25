// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;

namespace Islet.Modules.Convert.Tests;

internal static partial class Checks
{
    // ---- one PDF ----

    /// <summary>Opened by Windows itself. Sizes are in points.</summary>
    private static (int Width, int Height)[] PagesOf(string path) => Task.Run(async () =>
    {
        using var file = File.OpenRead(path);
        var pdf = await PdfDocument.LoadFromStreamAsync(file.AsRandomAccessStream());
        var sizes = new (int, int)[pdf.PageCount];
        for (var i = 0u; i < pdf.PageCount; i++)
        {
            using var page = pdf.GetPage(i);
            sizes[i] = ((int)Math.Round(page.Size.Width * 0.75), (int)Math.Round(page.Size.Height * 0.75));
        }

        return sizes;
    }).GetAwaiter().GetResult();

    private static Seen PageOf(string path, int index)
    {
        using var pdf = PdfSource.Open(path, default);
        var page = pdf.Draw(index, 72);
        return new(page.PixelWidth, page.PixelHeight, DotsOf(page), page.Format, default, null, 1);
    }

    private static (string? Path, List<ConvertOutcome> Told) Join(string[] files, PdfOptions options, PictureSteps? steps = null, string? into = null)
    {
        var told = new Told();
        var path = ConvertJob.RunAsync(files, OnePdf, new ConvertOptions(85, into ?? Out()) { Steps = steps ?? PictureSteps.Nothing, Pdf = options }, told, default).GetAwaiter().GetResult();
        return (path, told.All);
    }

    private static void PdfChecks()
    {
        var files = new[]
        {
            Make("one.jpg", Jpeg(Quarters(1600, 1200))), Make("two.png", Png(Quarters(900, 1200, "YBGR"))), Make("three.jpg", FullJpeg()),
        };

        var (path, told) = Join(files, new PdfOptions(FileName: "Holiday"));
        Check("three pictures, one file", path is not null && Path.GetFileName(path) == "Holiday.pdf" && told.Count == 3 && told.All(static o => o.Ok), string.Join("; ", told.Select(static o => o.Message)));
        Is("each says which page it is", told[1].Message, "900 x 1200 — page 2");
        var pages = PagesOf(path!);
        Is("A4, lying or standing like the picture", string.Join(' ', pages), "(842, 595) (595, 842) (842, 595)");
        Is("in the order of the list", string.Concat(PageOf(path!, 0).Corners, " ", PageOf(path!, 1).Corners), "RGBY YBGR");
        Check("without the private details of any", !Holds(path!, Secret) && !Holds(path!, "Pretend") && !Holds(path!, "ftyp"));
        Check("the photo is in there as it was", File.ReadAllBytes(path!).AsSpan().IndexOf(ScanOf(File.ReadAllBytes(files[0]))) > 0);

        pages = PagesOf(Join(files, new PdfOptions(PaperSize.Letter, 36)).Path!);
        Is("US Letter", string.Join(' ', pages), "(792, 612) (612, 792) (792, 612)");

        // The page of the picture's own size, at the dots to an inch every program assumes.
        var like = PagesOf(Join(files, new PdfOptions(PaperSize.LikeThePicture)).Path!);
        Check("like the picture: the same shape", like.Length == 3 && Math.Abs(((double)like[0].Width / like[0].Height) - (4.0 / 3)) < 0.02 && like[1].Height > like[1].Width, string.Join(' ', like));

        // Margins: white all round, the picture whole within.
        var black = Make("black.jpg", Jpeg(Plain(800, 300, 0)));
        var page = PageOf(Join([black], new PdfOptions(PaperSize.A4, 56.7)).Path!, 0);
        var dark = Enumerable.Range(0, page.Width * page.Height).Where(i => page.Dots[i * 4] < 100).ToArray();
        var (left, right) = (dark.Min(i => i % page.Width), page.Width - 1 - dark.Max(i => i % page.Width));
        var (top, bottom) = (dark.Min(i => i / page.Width), page.Height - 1 - dark.Max(i => i / page.Width));
        Check("the margin is there, and the picture in the middle", left is >= 55 and <= 58 && right is >= 55 and <= 58 && Math.Abs(top - bottom) <= 2 && top > 100, $"{left} {right} {top} {bottom}");

        // The same name again.
        var into = Out();
        var (first, second) = (Join(files, new PdfOptions(FileName: "A: B?"), into: into).Path!, Join(files, new PdfOptions(FileName: "A: B?"), into: into).Path!);
        Check("a name that is taken, with signs that are not allowed", Path.GetFileName(first) == "A- B-.pdf" && Path.GetFileName(second) == "A- B- (1).pdf", $"{first} {second}");
        Is("no name given: the first picture's", Path.GetFileName(Join(files, new PdfOptions()).Path!), "one.pdf");

        // One that is no picture, and one that is a PDF already.
        var mixed = Join([files[0], Make("not a picture.jpg", Latin("no")), first, files[1]], new PdfOptions());
        Check("a bad one is left out and says why", mixed.Path is not null && PagesOf(mixed.Path).Length == 2 && mixed.Told.Select(static o => o.Ok).SequenceEqual([true, false, false, true]) && mixed.Told[3].Message.Contains("page 2", StringComparison.Ordinal),
            string.Join("; ", mixed.Told.Select(static o => o.Message)));
        into = Out();
        Check("none that can be used: no file", Join([Path.Combine(Folder, "not a picture.jpg")], new PdfOptions(), into: into).Path is null && FilesIn(into).Length == 0);
    }

    /// <summary>The picture itself in a JPEG: some of what comes after its last list.</summary>
    private static byte[] ScanOf(byte[] jpeg)
    {
        var at = jpeg.AsSpan().LastIndexOf<byte>([0xFF, 0xDA]);
        return jpeg[at..Math.Min(jpeg.Length, at + 400)];
    }

    private static void PdfPictureChecks()
    {
        // Every number a camera can write, as it is and with a turn on top.
        for (var number = 1; number <= 8; number++)
        {
            var (width, height) = number >= 5 ? (240, 320) : (320, 240);
            var file = Make($"pdf turned {number}.jpg", With(Jpeg(Quarters(width, height, StoredAs[number])), ExifSegment(AllCameraNotes(number))));
            var seen = PageOf(Join([file], new PdfOptions(PaperSize.LikeThePicture)).Path!, 0);
            Check($"camera's number {number} is upright", seen.Corners == "RGBY" && seen.Width > seen.Height, $"{seen.Width}x{seen.Height} {seen.Corners}");
            seen = PageOf(Join([file], new PdfOptions(PaperSize.LikeThePicture), new PictureSteps { Turn = Turn.Right }).Path!, 0);
            Check($"and turned to the right", seen.Corners == "BRYG" && seen.Width < seen.Height, $"{seen.Width}x{seen.Height} {seen.Corners}");
        }

        var profiled = Make("pdf profile.jpg", With(Jpeg(Dots(120, 80, static (_, _) => (230, 20, 20, 255))), ProfileSegment()));
        foreach (var steps in new[] { PictureSteps.Nothing, new PictureSteps { Resize = new(ResizeBy.Width, 60) } })
        {
            var path = Join([profiled], new PdfOptions(PaperSize.LikeThePicture), steps).Path!;
            Check("a colour profile goes along", Holds(path, "ICCBased") && Holds(path, "/N 3"));

            // Whether whoever shows it uses it is up to them; Windows does.
            var dot = PageOf(path, 0).At(0.5, 0.5);
            Check("and is used", dot is { Green: > 180, Red: < 100 }, $"{dot}");
        }

        var clear = Make("pdf clear.png", Png(Dots(200, 200, static (x, _) => x < 100 ? (230, 20, 20, 255) : (0, 0, 0, 0), isSeeThrough: true)));
        var shown = PageOf(Join([clear], new PdfOptions(PaperSize.LikeThePicture)).Path!, 0);
        Check("what can be seen through is on white", shown.At(0.25, 0.5) is { Red: > 200, Green: < 50 } && shown.At(0.75, 0.5) is { Red: > 250, Green: > 250 }, $"{shown.At(0.75, 0.5)}");

        var grey = Make("pdf grey.jpg", Jpeg(new FormatConvertedBitmap(Photo(200, 100), PixelFormats.Gray8, null, 0)));
        shown = PageOf(Join([grey], new PdfOptions(PaperSize.LikeThePicture)).Path!, 0);
        Check("a grey photo", shown.At(0.5, 0.5) is var tone && Math.Abs(tone.Red - tone.Blue) < 6 && Math.Abs(tone.Red - See(grey).At(0.5, 0.5).Red) < 40, $"{shown.At(0.5, 0.5)} {See(grey).At(0.5, 0.5)}");

        var inks = new byte[100 * 100 * 4];
        for (var i = 0; i < inks.Length; i += 4) inks[i] = 255;
        var ink = Make("pdf inks.jpg", Jpeg(BitmapSource.Create(100, 100, 96, 96, PixelFormats.Cmyk32, null, inks, 400)));
        shown = PageOf(Join([ink], new PdfOptions(PaperSize.LikeThePicture)).Path!, 0);
        Check("printing colours", shown.At(0.5, 0.5) is { Red: < 90, Blue: > 150 }, $"{shown.At(0.5, 0.5)}");

        // A screenshot must not get the smudges of a JPEG, and must stay small.
        var screen = Make("pdf screen.png", Png(Dots(1200, 800, static (x, y) => (x / 7 % 3 == 0 && y / 11 % 2 == 0) ? (20, 20, 20, 255) : (250, 250, 250, 255))));
        var joined = Join([screen], new PdfOptions()).Path!;
        Check("a screenshot loses nothing and stays small", Holds(joined, "FlateDecode") && !Holds(joined, "DCTDecode") && new FileInfo(joined).Length < 60_000, $"{new FileInfo(joined).Length}");
        joined = Join([Make("pdf photo.png", Png(Photo(1200, 800)))], new PdfOptions()).Path!;
        Check("a photo kept as a PNG goes in as a JPEG", Holds(joined, "DCTDecode"), $"{new FileInfo(joined).Length}");

        var steps2 = new PictureSteps { Shape = Shape.Square, Resize = new(ResizeBy.Width, 200), Mark = new Mark("Abc", null, MarkPlace.Middle, 50, 100) };
        var marked = PageOf(Join([Make("pdf plain.png", Png(Plain(900, 600, 128)))], new PdfOptions(PaperSize.LikeThePicture), steps2).Path!, 0);
        var tones = Enumerable.Range(0, marked.Width * marked.Height).Select(i => (int)marked.Dots[i * 4]).ToArray();
        Check("the other steps work here too", marked.Width == marked.Height && tones.Max() - tones.Min() > 90, $"{marked.Width}x{marked.Height} {tones.Min()} {tones.Max()}");
    }

    // ---- pages of a PDF ----

    private static void PagesChecks()
    {
        var pdf = Join([.. Enumerable.Range(1, 11).Select(static i => Make($"sheet {i}.png", Png(Quarters(1000, 700, i == 2 ? "YBGR" : "RGBY"))))], new PdfOptions(FileName: "Report")).Path!;

        foreach (var (sharp, width) in new[] { (96, 1123), (150, 1754), (300, 3508) })
        {
            var into = Out();
            var told = new Told();
            ConvertJob.RunAsync([pdf], To(Formats.Png), new ConvertOptions(90, into) { Pdf = new PdfOptions(DotsPerInch: sharp) }, told, default).GetAwaiter().GetResult();
            var files = FilesIn(into);
            Check($"eleven pages at {sharp} dots an inch", told.All is [{ Ok: true }] && files.Length == 11 && files[0] == "Report-01.png" && files[10] == "Report-11.png", $"{told.All[0].Message} {string.Join(", ", files)}");
            var seen = See(Path.Combine(into, "Report-02.png"));
            Check("of the right size, in the right order", Math.Abs(seen.Width - width) <= 1 && seen.Corners == "YBGR", $"{seen.Width}x{seen.Height} {seen.Corners}");
        }

        var changed = Out();
        One(pdf, To(Formats.Jpeg), new PictureSteps { Shape = Shape.Square, Resize = new(ResizeBy.Width, 100), MostBytes = 20_000 }, into: changed);
        Check("pages go through the same steps", See(Path.Combine(changed, "Report-01.jpg")) is { Width: 100, Height: 100 } && new FileInfo(Path.Combine(changed, "Report-01.jpg")).Length <= 20_000);

        foreach (var (name, bytes) in new[] { ("bad.pdf", Latin("%PDF-1.7 nothing")), ("cut.pdf", File.ReadAllBytes(pdf)[..300]), ("empty.pdf", []) })
        {
            var into = Out();
            var made = One(Make(name, bytes), To(Formats.Png), into: into);
            Check($"{name} is refused in words", !made.Ok && FilesIn(into).Length == 0 && !made.Message.Contains("0x", StringComparison.Ordinal), made.Message);
        }
    }

    // ---- a batch ----

    private static void BatchChecks()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Folder, "originals")).FullName;
        string[] files =
        [
            Make("originals/a.jpg", FullJpeg(6)), Make("originals/b.png", Png(Quarters(320, 240))), Make("originals/broken.jpg", Latin("nothing")),
            Make("originals/c.jpg", Jpeg(Quarters(640, 480))), Path.Combine(folder, "gone.jpg"), Make("originals/d.bmp", Encoded(new BmpBitmapEncoder(), Quarters(320, 240))),
        ];
        var there = files.Where(File.Exists).ToArray();
        var before = there.Select(static f => (Hash(f), File.GetLastWriteTimeUtc(f))).ToArray();
        var names = FilesIn(folder);

        // Beside the originals and with their own names, which is where one could be overwritten.
        var steps = new PictureSteps { Resize = new(ResizeBy.LongestSide, 100), RemoveDetails = true, Mark = new Mark("Abc", null, MarkPlace.Top, 30, 60) };
        var told = new Told();
        ConvertJob.RunAsync(files, Same, new ConvertOptions(90, null) { Steps = steps }, told, default).GetAwaiter().GetResult();
        Check("two bad ones do not stop the others", told.All.Select(static o => o.Ok).SequenceEqual([true, true, false, true, false, true]), string.Join("; ", told.All.Select(static o => o.Message)));
        Check("and each says why", told.All[2].Message.Length > 10 && told.All[4].Message == "the file is no longer there", $"{told.All[2].Message} / {told.All[4].Message}");
        Check("the originals have not changed", there.Select(static f => (Hash(f), File.GetLastWriteTimeUtc(f))).SequenceEqual(before));
        Is("the new ones have new names", string.Join(", ", FilesIn(folder).Except(names)), "a (1).jpg, b (1).png, c (1).jpg, d (1).bmp");

        var renamed = Out();
        told = new Told();
        ConvertJob.RunAsync(there, To(Formats.Jpeg), new ConvertOptions(90, renamed) { Names = "Goa [number] [date]" }, told, default).GetAwaiter().GetResult();
        var today = File.GetLastWriteTime(files[1]).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Is("named by a pattern, by the date in the photo or of the file", string.Join(", ", FilesIn(renamed)), $"Goa 01 2024-03-05.jpg, Goa 02 {today}.jpg, Goa 04 {today}.jpg, Goa 05 {today}.jpg");

        var alike = Out();
        ConvertJob.RunAsync([files[0], files[1], files[3]], To(Formats.Jpeg), new ConvertOptions(90, alike) { Names = "Goa" }, new Told(), default).GetAwaiter().GetResult();
        Is("one name for all still gives three files", string.Join(", ", FilesIn(alike)), "Goa (1).jpg, Goa (2).jpg, Goa.jpg");

        // Somebody else has it open for writing.
        using (new FileStream(files[1], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var held = One(files[1], To(Formats.Jpeg));
            Check("a file another program holds", !held.Ok && held.Message.Length > 10, held.Message);
        }

        // Everything at once, one decode and one encode: compared with the steps one after the other.
        var photo = Make("quality.png", Png(Photo(1600, 1200)));
        var both = new PictureSteps { Shape = Shape.Square, Resize = new(ResizeBy.Width, 600) };
        var ideal = See(One(photo, To(Formats.Png), both).Output!).Dots;
        var together = Difference(See(One(photo, To(Formats.Jpeg), both, 75).Output!).Dots, ideal);
        var first = One(photo, To(Formats.Jpeg), new PictureSteps { Shape = Shape.Square }, 75).Output!;
        var apart = Difference(See(One(first, To(Formats.Jpeg), new PictureSteps { Resize = new(ResizeBy.Width, 600) }, 75).Output!).Dots, ideal);
        Check("steps together lose less than one after the other", together < apart, $"{together:0.000} and {apart:0.000}");

        // Where nothing can be written.
        var blocked = Make("a file, not a folder", [1]);
        var no = One(files[3], To(Formats.Png), into: Path.Combine(blocked, "in it"));
        Check("a folder that cannot be made is said", !no.Ok && no.Message.Length > 10, no.Message);
    }

    private static void StopChecks()
    {
        var photo = Make("stop.jpg", Jpeg(Photo(2400, 1800), 95));
        var files = Enumerable.Repeat(photo, 12).ToArray();

        foreach (var (what, target, steps) in new[]
        {
            ("pictures", To(Formats.Png), new PictureSteps { Mark = new Mark("Abc", null, MarkPlace.Middle, 30, 50) }),
            ("under a size", Same, new PictureSteps { MostBytes = 200_000 }), ("one PDF", OnePdf, new PictureSteps { Resize = new(ResizeBy.Width, 1500) }),
        })
        {
            // After the third, and at some moment in the middle of the next.
            foreach (var wait in new[] { 0, 60, 150 })
            {
                var into = Out();
                using var stop = new CancellationTokenSource();
                var told = new Told();
                var watched = new Told(o =>
                {
                    told.Report(o);
                    if (told.All.Count != 3) return;
                    if (wait == 0) stop.Cancel();
                    else stop.CancelAfter(wait);
                });

                var stopped = false;
                try
                {
                    ConvertJob.RunAsync(files, target, new ConvertOptions(90, into) { Steps = steps }, watched, stop.Token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    stopped = true;
                }

                var left = FilesIn(into);
                var whole = left.All(f => f.EndsWith(".pdf", StringComparison.Ordinal) ? PagesOf(Path.Combine(into, f)).Length == 12 : See(Path.Combine(into, f)).Width > 0);
                Check($"{what}, stopped {wait} ms after the third: only whole files", stopped && whole && !left.Any(static f => f.Contains('~', StringComparison.Ordinal)) && left.Length == (target.Joins ? 0 : told.All.Count),
                    $"stopped {stopped}, told {told.All.Count}, left {string.Join(", ", left)}");
            }
        }
    }

    // ---- film ----

    private static void FilmChecks()
    {
        if (MediaConversion.FfmpegPath is not { } ffmpeg)
        {
            Console.WriteLine("        no ffmpeg on this computer; not tried.");
            return;
        }

        string Ask(params string[] what)
        {
            var start = new ProcessStartInfo(ffmpeg) { RedirectStandardError = true, CreateNoWindow = true, UseShellExecute = false };
            foreach (var one in what) start.ArgumentList.Add(one);
            using var process = Process.Start(start)!;
            var said = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return said;
        }

        var film = Path.Combine(Folder, "film.mkv");
        Ask("-v", "error", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=10:duration=1", "-f", "lavfi", "-i", "sine=duration=1", "-shortest", film);
        if (!File.Exists(film))
        {
            Console.WriteLine("        this ffmpeg cannot make a test film; not tried.");
            return;
        }

        ConvertTarget Media(string name)
        {
            var format = MediaConversion.Formats.First(f => f.Name == name);
            return new ConvertTarget(format.Name, format.Extension, format.HasQuality, Media: format);
        }

        ConvertOutcome Made(string name, int width, int height, string names = "[name]")
        {
            var told = new Told();
            ConvertJob.RunAsync([film], Media(name), new ConvertOptions(60, Out(), width, height) { Names = names }, told, default).GetAwaiter().GetResult();
            return told.All.Single();
        }

        var made = Made("MP4", 0, 0);
        Check("a film", made.Ok && Ask("-i", made.Output!).Contains("320x240", StringComparison.Ordinal), made.Message);
        made = Made("MP4", 100, 100, "Film [number]");
        var said = made.Ok ? Ask("-i", made.Output!) : made.Message;
        Check("limited both ways it keeps its shape", (said.Contains("100x74", StringComparison.Ordinal) || said.Contains("100x76", StringComparison.Ordinal)) && Path.GetFileName(made.Output) == "Film 01.mp4", said);
        made = Made("MP4", 640, 0);
        Check("and is not made bigger", made.Ok && Ask("-i", made.Output!).Contains("320x240", StringComparison.Ordinal), made.Message);
        made = Made("MP3", 0, 0);
        Check("only the sound", made.Ok && Ask("-i", made.Output!).Contains("Audio: mp3", StringComparison.Ordinal), made.Message);

        var told = new Told();
        ConvertJob.RunAsync([Make("no film.mkv", Latin("nothing")), film], Media("MP4"), new ConvertOptions(60, Out()), told, default).GetAwaiter().GetResult();
        Check("a bad one does not stop the next", told.All is [{ Ok: false, Message.Length: > 5 }, { Ok: true }], string.Join("; ", told.All.Select(static o => o.Message)));
    }
}
