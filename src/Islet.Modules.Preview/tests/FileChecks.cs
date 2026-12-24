// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Preview.Tests;

/// <summary>What is made of each kind of file, whole and damaged.</summary>
internal static partial class Checks
{
    private static void KindChecks()
    {
        Kind Of(string name) => Kinds.Of(new Facts(name) { Name = name });
        Is("a photo", Of("IMG_1.JPG"), Kind.Picture);
        Is("a page of the web is its text", Of("page.html"), Kind.Code);
        Is("and so is a drawing with scripts in it", Of("logo.svg"), Kind.Code);
        Is("a document of Word is a list of what is in it", Of("letter.docx"), Kind.Zip);
        Is("a file called Dockerfile", Of("Dockerfile"), Kind.Code);
        Is("a list of songs is not played", Of("songs.m3u8"), Kind.Other);
        Is("dots and spaces at the end are not part of it, as in Windows", new Facts("x") { Name = "setup.exe. ." }.Ending, ".exe");
        Is("an ending nobody knows", Of("a.qqq"), Kind.Unknown);
        Is("a folder called photos.zip is a folder", Kinds.Of(new Facts("x") { Name = "photos.zip", IsFolder = true }), Kind.Folder);
    }

    private static void EncodingChecks()
    {
        const string text = "naïve – हिन्दी – 東京\r\nsecond line";
        foreach (var (name, encoding) in new (string, Encoding)[]
        {
            ("UTF-8", new UTF8Encoding(false)), ("UTF-8 with a mark", new UTF8Encoding(true)), ("UTF-16", new UnicodeEncoding(false, true)),
            ("UTF-16 the other way round", new UnicodeEncoding(true, true)), ("UTF-32", new UTF32Encoding(false, true)),
        })
            Is(name, TextFile.Read([.. encoding.GetPreamble(), .. encoding.GetBytes(text)]), text);

        Is("UTF-16 without a mark", TextFile.Read(Encoding.Unicode.GetBytes("Plain letters, as Notepad once wrote them.")), "Plain letters, as Notepad once wrote them.");
        Is("what Windows wrote before", TextFile.Read([(byte)'c', (byte)'a', (byte)'f', 0xE9]), "café");
        Is("something with zeros in it is not text", TextFile.Read([1, 0, 0, 0, 5, 0, 0, 0, 9, 9, 9, 9]), null);

        var cut = Encoding.UTF8.GetBytes("ab東")[..^1];
        Is("cut off in the middle of a character, that character goes", TextFile.Read(cut, cut: true), "ab");
        Is("a character that is whole stays", TextFile.Read(Encoding.UTF8.GetBytes("ab東x"), cut: true), "ab東x");
    }

    private static void LinesChecks()
    {
        var text = (TextContent)Load(Make("notes.txt", "one\r\ntwo\n\tthree\r\n"));
        Is("three lines, and not a fourth for the end of the last", text.Lines.Count, 3);
        Is("a tab is four spaces", text.Lines[2].Text, "    three");
        Is("how many is said", text.About, "3 lines");
        Is("one line", Load(Make("one.txt", "only")).About, "1 line");

        var began = Stopwatch.GetTimestamp();
        text = (TextContent)Load(Make("long.txt", new string('x', 1_500_000) + "\nend"));
        Check("a line of a million letters is cut short", text.Lines[0].Text.Length == TextFile.LongestLine + 1 && text.Lines[1].Text == "end", $"{text.Lines[0].Text.Length}");

        var many = new StringBuilder();
        for (var i = 0; i < 400_000; i++) many.Append("line ").Append(i).Append('\n');
        text = (TextContent)Load(Make("many.log", many.ToString()));
        Check("four hundred thousand lines are the first twenty thousand", text.Lines.Count == Loader.MostLines && text.Note == TextFile.OnlyTheBeginning, $"{text.Lines.Count}, {text.Note}");
        Check("and both together take well under a second", Stopwatch.GetElapsedTime(began).TotalSeconds < 1.5, $"{Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");

        using (var huge = new FileStream(Path.Combine(Folder, "huge.log"), FileMode.Create))
        {
            huge.Write("start\n"u8);
            huge.SetLength(6L * 1024 * 1024 * 1024);
        }

        var stream = new LetGoStream(Path.Combine(Folder, "huge.log"), default);
        Check("a file of six gigabytes is not read to the end", stream.Length > 6e9 && NoteOf(Path.Combine(Folder, "huge.log")).Length > 0);
        stream.Dispose();
        File.Delete(Path.Combine(Folder, "huge.log"));

        Check("a file with a name nobody knows, holding text, is text", Load(Make("a.qqq", "hello\n")) is TextContent);
        Check("holding anything else, it is a card", Load(Make("b.qqq", [1, 2, 0, 0, 3, 200, 0, 9])) is CardContent);
        Check("something called .txt that is not text says so", Load(Make("c.txt", [0, 0, 0, 0, 1, 2, 3, 0])) is CardContent { Note.Length: > 0 });
        Is("an empty file says it is", NoteOf(Make("empty.txt", "")), "This file is empty.");
        Check("a page of the web is text, scripts and all", Load(Make("page.html", "<script>alert(1)</script><img src=\"https://example.com/x.png\">")) is TextContent { Lines: [{ Text: "<script>alert(1)</script><img src=\"https://example.com/x.png\">" }] });
    }

    private static void ColourChecks()
    {
        string Of(string ending, params string[] lines)
        {
            var inside = 0;
            var colours = Highlighter.For(ending)!;
            return string.Join("/", lines.Select(l => string.Join(" ", colours.Colour(l, ref inside).Select(s => $"{s.Ink}:{l.Substring(s.Start, s.Length)}"))));
        }

        Is("C#", Of(".cs", "return \"a // b\"; // 12"), "Word:return Text:\"a // b\" Remark:// 12");
        Is("a remark over several lines", Of(".js", "/* one", "two */ let x = 3"), "Remark:/* one/Remark:two */ Word:let Number:3");
        Is("Python", Of(".py", "def f(): # it's"), "Word:def Remark:# it's");
        // Whatever it makes of a line, the colours are inside it, in order, and do not overlap.
        var random = new Random(4);
        const string letters = "ab0 \"'`/*#<>-=!{}()\\\n;:@$%";
        var wrong = 0;
        foreach (var ending in new[] { ".cs", ".py", ".html", ".css", ".json", ".sql", ".ps1", ".bat", ".yml", ".ini", ".lua", ".xml" })
        {
            if (Highlighter.For(ending) is not { } colours) continue;
            var inside = 0;
            for (var n = 0; n < 2000; n++)
            {
                var line = new string([.. Enumerable.Range(0, random.Next(40)).Select(_ => letters[random.Next(letters.Length)])]).Replace("\n", "", StringComparison.Ordinal);
                var at = 0;
                foreach (var span in colours.Colour(line, ref inside))
                {
                    if (span.Start < at || span.Length <= 0 || span.Start + span.Length > line.Length) wrong++;
                    at = span.Start + span.Length;
                }
            }
        }

        Is("nonsense in any language is coloured inside its lines", wrong, 0);
    }

    private static void MarkdownChecks()
    {
        static string Said(IEnumerable<Piece> pieces) => string.Concat(pieces.Select(static p => p.Looks == Looks.None ? p.Text : $"<{p.Looks}>{p.Text}</>"));
        static string One(string text) => Said(Markdown.Read(text)[0].Pieces);

        var blocks = Markdown.Read("# Title\n\nSome *words* and **more**\non two lines.\n\n- one\n  - two\n1. first\n- [x] done\n\n> said\n\n---\n\n```cs\nvar x = 1;\n```\n\n| a | b |\n|---|---|\n| 1 | 2 |\n");
        Is("the parts of a page", string.Join(" ", blocks.Select(static b => b.Kind)), "Heading Paragraph Item Item Item Item Quote Line Code Table");
        Is("words that lean and words that are bold", Said(blocks[1].Pieces), "Some <Italic>words</> and <Bold>more</> on two lines.");
        Is("marks and depth of a list", string.Join(" ", blocks.Where(static b => b.Kind == BlockKind.Item).Select(static b => $"{b.Mark}{b.Level}")), "•0 •1 1.0 ☑0");
        Is("a table", string.Join("/", blocks[^1].Cells.Select(static r => string.Join(",", r))), "a,b/1,2");

        Is("a picture is named and not fetched", One("![cat](https://example.com/cat.png)"), "<Italic>[picture: cat]</>");
        Is("a link is words", One("see [here](https://example.com)."), "see <Link>here</>.");
        Is("where it goes is kept for the person to see", Markdown.Read("[here](https://example.com)")[0].Pieces[0].Address, "https://example.com");
        Is("HTML is only text", One("<script>x</script>"), "<script>x</script>");
        Is("snake_case_names stay as they are", One("a snake_case_name"), "a snake_case_name");
        Is("a star on its own is a star", One("2 * 3"), "2 * 3");
        Is("code is left alone", One("`a*b*c`"), "<Code>a*b*c</>");

        var began = Stopwatch.GetTimestamp();
        Markdown.Read(new string('[', 100_000));
        Markdown.Read(new string('*', 100_000) + "x");
        Markdown.Read(string.Concat(Enumerable.Repeat("[a](", 20_000)));
        Markdown.Read(string.Concat(Enumerable.Repeat("> ", 50_000)));
        Check("a page written to be slow is not", Stopwatch.GetElapsedTime(began).TotalSeconds < 2, $"{Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
    }

    private static void TableChecks()
    {
        var table = (TableContent)Load(Make("a.csv", "name,amount\r\n\"Shah, A\",12.5\r\n\"say \"\"hi\"\"\",3\r\n"));
        Is("the names of the columns", string.Join("|", table.Header), "name|amount");
        Is("commas and quotation marks inside quotation marks", string.Join("|", table.Rows.Select(static r => r[0])), "Shah, A|say \"hi\"");
        Is("numbers go to the right", string.Join(" ", table.Numbers), "False True");
        Is("how large it is", table.About, "2 rows, 2 columns");

        Is("semicolons", ((TableContent)Load(Make("b.csv", "a;b\n1,5;2,5\n"))).Header.Count, 2);
        Is("tabs", ((TableContent)Load(Make("c.tsv", "a\tb\n1\t2,3\n"))).Rows[0][1], "2,3");
        Is("without names the columns are A, B", string.Join("", ((TableContent)Load(Make("d.csv", "1,2\n3,4\n"))).Header), "AB");
        Is("a line that is too short is filled up", ((TableContent)Load(Make("e.csv", "a,b,c\n1\n"))).Rows[0].Length, 3);

        var long1 = (TableContent)Load(Make("f.csv", "n,m\n" + string.Concat(Enumerable.Range(0, 9000).Select(static i => $"{i},x\n"))));
        Check("nine thousand rows are the first five thousand", long1.Rows.Count == Loader.MostRows && long1.Note.Length > 0, $"{long1.Rows.Count}");
        Check("a quotation mark that never closes", Load(Make("g.csv", "a,\"b\n" + new string('x', 500_000))) is TableContent);
        Is("two hundred columns are the first sixty", ((TableContent)Load(Make("h.csv", string.Join(",", Enumerable.Range(0, 200)) + "\n"))).Header.Count, 60);
    }

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }

        return bytes.ToArray();
    }

    private static void ZipChecks()
    {
        var bytes = Zip(("photos/", ""), ("photos/a.jpg", new string('a', 3000)), ("हिन्दी.txt", "hello"));
        var zip = (TableContent)Load(Make("a.zip", bytes));
        Is("the names inside", string.Join("|", zip.Rows.Select(static r => r[0])), "photos/|photos/a.jpg|हिन्दी.txt");
        Is("how much there is", zip.About, "2 files inside, 2.93 KB when unpacked");
        Check("nothing was unpacked", !Directory.Exists(Path.Combine(Folder, "photos")));

        Is("a name that turns the text round is shown for what it is", ZipList.Clean("gpj\u202Eexe.a\n"), "gpj\uFFFDexe.a\uFFFD");
        Check("one with a comment after it", Load(Make("comment.zip", WithComment(bytes))) is TableContent { Rows.Count: 3 });
        Check("one that is empty", Load(Make("none.zip", Zip())) is TableContent { Rows.Count: 0 });

        var many = (TableContent)Load(Make("many.zip", Zip([.. Enumerable.Range(0, 7000).Select(static i => ($"{i}.txt", ""))])));
        Check("seven thousand names are the first five thousand", many.Rows.Count == Loader.MostRows && many.About.Contains("7,000", StringComparison.Ordinal), many.About);

        // Says it has sixty thousand names and has three.
        var lying = (byte[])bytes.Clone();
        lying[^12] = lying[^14] = 0x60;
        lying[^11] = lying[^13] = 0xEA;
        Check("one that claims more than it holds is what it holds", Load(Make("lying.zip", lying)) is TableContent { Rows.Count: 3 });
        Check("half of one says that it is damaged", Load(Make("half.zip", bytes[..(bytes.Length / 2)])) is CardContent { Note.Length: > 0 });

        static byte[] WithComment(byte[] zip)
        {
            var longer = zip.Concat(Encoding.ASCII.GetBytes("a comment")).ToArray();
            longer[zip.Length - 2] = 9;
            return longer;
        }
    }

    private static void FolderChecks()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Folder, "folder")).FullName;
        Make(@"folder\b.txt", "12345");
        Make(@"folder\A.txt", "1");
        Make(@"folder\sub\deep.txt", "1234");
        File.SetAttributes(Make(@"folder\desktop.ini", "x"), FileAttributes.Hidden | FileAttributes.System);
        Link(Path.Combine(folder, "sub", "round"), folder);

        var content = (TableContent)Load(folder);
        Is("folders first, then by name, and nothing hidden", string.Join("|", content.Rows.Select(static r => r[0])), @"sub\|A.txt|b.txt");
        Is("sizes", string.Join("|", content.Rows.Select(static r => r[1])), "|1 byte|5 bytes");

        var said = "";
        content.Later!(text => said = text, default);
        Is("everything below is added up, and a link that goes round in a circle is not followed", said, "4 files in 2 folders, 11 bytes");
        FolderList.Count(folder, text => said = text, default, most: 3);
        Check("a count that stops early says so", said.StartsWith("More than", StringComparison.Ordinal), said);

        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Check("it can be called off", Throws<OperationCanceledException>(() => FolderList.Count(folder, _ => { }, stopped.Token)));
        Is("an empty folder says that it is", Load(Directory.CreateDirectory(Path.Combine(Folder, "nothing")).FullName).About, "This folder is empty.");
        Check("the whole of a drive is not counted", Load(Path.GetPathRoot(Folder)!) is { Later: null, About.Length: > 0 });
        Directory.Delete(Path.Combine(folder, "sub", "round"));
    }

    /// <summary>A junction, which anybody may make. It is what folders are usually linked with.</summary>
    private static void Link(string from, string to)
    {
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{from}\" \"{to}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.WaitForExit();
    }

    private static bool Throws<T>(Action what) where T : Exception
    {
        try { what(); }
        catch (T) { return true; }

        return false;
    }

    private static byte[] Encoded(BitmapEncoder encoder, int width, int height, int way = 0)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                // Red on the left half and blue on the right, so that a turn can be seen.
                var at = ((y * width) + x) * 4;
                pixels[at + (x < width / 2 ? 2 : 0)] = 255;
                pixels[at + 3] = 255;
            }

        BitmapMetadata? about = null;
        if (way > 0)
        {
            about = new BitmapMetadata("jpg");
            about.SetQuery("/app1/ifd/{ushort=274}", (ushort)way);
        }

        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4), null, about, null));
        var bytes = new MemoryStream();
        encoder.Save(bytes);
        return bytes.ToArray();
    }

    private static void PictureChecks()
    {
        var png = (PictureContent)Load(Make("a.png", Encoded(new PngBitmapEncoder(), 40, 20)));
        Is("a picture", (png.About, png.Picture.PixelWidth, png.Picture.IsFrozen), ("40 × 20 pixels", 40, true));

        var big = (PictureContent)Loader.Load(Disk.FactsOf(Make("big.jpg", Encoded(new JpegBitmapEncoder(), 3000, 1500))), 600, default);
        Is("a large one is shrunk while it is read, and its true size said", (big.About, big.Picture.PixelWidth, big.Picture.PixelHeight), ("3000 × 1500 pixels", 600, 300));

        var turned = (PictureContent)Load(Make("phone.jpg", Encoded(new JpegBitmapEncoder(), 40, 20, way: 6)));
        Is("one taken with the phone upright stands upright", (turned.About, turned.Picture.PixelWidth, turned.Picture.PixelHeight), ("20 × 40 pixels", 20, 40));
        var pixel = new byte[4];
        new FormatConvertedBitmap(turned.Picture, PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(10, 5, 1, 1), pixel, 4, 0);
        Check("with its left side up", pixel[2] > 200 && pixel[0] < 60, string.Join(" ", pixel));

        // A header alone, saying a hundred thousand by a hundred thousand.
        var bomb = Encoded(new BmpBitmapEncoder(), 8, 8);
        BitConverter.TryWriteBytes(bomb.AsSpan(18), 100_000);
        BitConverter.TryWriteBytes(bomb.AsSpan(22), 100_000);
        var began = Stopwatch.GetTimestamp();
        var note = NoteOf(Make("bomb.bmp", bomb));
        Check("one that says it is enormous is not drawn", note.Length > 0 && Stopwatch.GetElapsedTime(began).TotalSeconds < 1, note);

        Check("one that is not a picture says why", NoteOf(Make("fake.png", "this is text")).Contains("damaged", StringComparison.Ordinal), NoteOf(Make("fake.png", "this is text")));
        note = NoteOf(Make("fake.heic", "this is text"));
        Check("one of a kind Windows may lack says what to do", note.Contains("Microsoft Store", StringComparison.Ordinal) || note.Contains("damaged", StringComparison.Ordinal), note);
    }

    /// <summary>The least that is a PDF: so many pages, each with a word on it.</summary>
    private static byte[] Pdf(int pages)
    {
        var text = new StringBuilder("%PDF-1.4\n");
        var places = new List<int>();
        Put("<< /Type /Catalog /Pages 2 0 R >>");
        Put($"<< /Type /Pages /Count {pages} /Kids [{string.Join(" ", Enumerable.Range(0, pages).Select(static i => $"{4 + (i * 2)} 0 R"))}] >>");
        Put("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (var i = 0; i < pages; i++)
        {
            Put($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {5 + (i * 2)} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            var draw = $"BT /F1 48 Tf 72 700 Td (Page {i + 1}) Tj ET";
            Put($"<< /Length {draw.Length} >>\nstream\n{draw}\nendstream");
        }

        var table = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"xref\n0 {places.Count + 1}\n0000000000 65535 f \n");
        foreach (var place in places) text.Append(CultureInfo.InvariantCulture, $"{place:0000000000} 00000 n \n");
        text.Append(CultureInfo.InvariantCulture, $"trailer << /Size {places.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF");
        return Encoding.ASCII.GetBytes(text.ToString());

        void Put(string what)
        {
            places.Add(text.Length);
            text.Append(CultureInfo.InvariantCulture, $"{places.Count} 0 obj\n{what}\nendobj\n");
        }
    }

    private static void PdfChecks()
    {
        var path = Make("a.pdf", Pdf(3));
        var pdf = (PdfContent)Load(path);
        Is("how many pages", pdf.About, "3 pages");
        Check("the shape of one", Math.Abs(pdf.Pages.Shape - (842.0 / 595)) < 0.01, $"{pdf.Pages.Shape}");

        var page = pdf.Pages.DrawAsync(1, 600, default).GetAwaiter().GetResult()!;
        var pixels = new byte[page.PixelWidth * page.PixelHeight * 4];
        new FormatConvertedBitmap(page, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, page.PixelWidth * 4, 0);
        Check("a page is drawn, with something on it", page.PixelWidth == 600 && page.IsFrozen && pixels.Where(static (_, i) => i % 4 == 1).Any(static g => g < 80), $"{page.PixelWidth}");
        Check("a page that is not there is not an accident", pdf.Pages.DrawAsync(99, 600, default).GetAwaiter().GetResult() is null);

        File.Move(path, path + ".moved");
        Check("the file can be renamed while its pages are on screen", File.Exists(path + ".moved"));
        pdf.Pages.Dispose();
        Check("one that is damaged says so", NoteOf(Make("bad.pdf", "%PDF-1.4 and nothing more")).Contains("damaged", StringComparison.Ordinal), NoteOf(Make("bad.pdf", "%PDF-1.4 and nothing more")));
    }

    /// <summary>A second of nothing at all.</summary>
    private static byte[] Wav()
    {
        var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write("RIFF"u8);
        writer.Write(36 + 16000);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(16000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(16000);
        writer.Write(new byte[16000]);
        writer.Flush();
        return bytes.ToArray();
    }

    private static void MediaChecks()
    {
        Check("a recording", Load(Make("a.wav", Wav())) is MediaContent { HasPicture: false });
        foreach (var (name, text) in new[]
        {
            ("list.mp3", "#EXTM3U\nhttps://example.com/live"), ("list.wma", "<asx version=\"3\"><entry><ref href=\"http://example.com\"/></entry></asx>"),
            ("list.mp4", "[playlist]\nFile1=http://example.com"), ("list.asf", "[Reference]\nRef1=http://example.com/x"), ("bare.mp3", "https://example.com/live.mp3"), ("spaced.mp3", "\uFEFF  \n#EXTM3U"),
        })
            Check($"{name}, which holds addresses, is not played", Load(Make(name, text)) is CardContent { Note.Length: > 0 });
    }

    private static void CardChecks()
    {
        var card = (CardContent)Load(Environment.ProcessPath!);
        Check("a program says what it is", card.Details.Any(static d => d.Label == "Product"), string.Join(", ", card.Details));
        var path = Make("setup.exe", "x");
        File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/private?token=1\r\n");
        card = (CardContent)Load(path);
        Check("a file from the internet says so", card.Details.Contains(("Where from", "The internet")), string.Join(", ", card.Details));
        Check("and not from where", !card.Details.Any(static d => d.Value.Contains("example", StringComparison.Ordinal)));

        var facts = Disk.FactsOf(path);
        Check("every file has a kind and a picture", facts.TypeName.Length > 0 && Disk.IconOf(facts) is { IsFrozen: true }, facts.TypeName);
        Check("a file that is not there", Throws<FileNotFoundException>(() => Disk.FactsOf(path + "x")));

        var dotted = @"\\?\" + Path.Combine(Folder, "note.txt.");
        File.WriteAllText(dotted, "with a dot");
        Make("note.txt", "without");
        Check("of two files that differ by a dot at the end, the right one", Load(Path.Combine(Folder, "note.txt.")) is TextContent { Lines: [{ Text: "with a dot" }] });
        File.Delete(dotted);
    }

    private static void OnlineOnlyChecks()
    {
        // The mark for "somewhere else", which anybody may put on a file. The other two only a
        // program that keeps files online can set, so those are tried as numbers.
        var path = Make("cloud.txt", "secret");
        File.SetAttributes(path, FileAttributes.Offline);
        var facts = Disk.FactsOf(path);
        Check("a file that is only online is known by its marks", facts.OnlineOnly);
        Check("and is a card, with none of what is in it", Load(path) is CardContent { Note: var note } && note.Contains("only online", StringComparison.Ordinal));
        Check("nothing reads it, whoever asks", Throws<OnlineOnlyException>(() => Disk.OpenToRead(path).Dispose()));
        Check("the two marks of OneDrive count", Disk.IsOnlineOnly((FileAttributes)0x00400000) && Disk.IsOnlineOnly((FileAttributes)0x00040000));
        Check("a file that is kept here as well does not", !Disk.IsOnlineOnly(FileAttributes.Archive | (FileAttributes)0x00080000 | FileAttributes.ReparsePoint));
        Is("opening it asks first, because it downloads", new Opener().Question(facts), "Opening this downloads it first. Open it?");

        // Gone online after it was looked at, halfway through reading.
        path = Make("going.txt", new string('x', 900_000));
        using var stream = new LetGoStream(path, default);
        _ = stream.ReadByte();
        File.SetAttributes(path, FileAttributes.Offline);
        stream.Position = 600_000;
        Check("one that goes online while it is read is let go", Throws<IOException>(() => stream.ReadByte()));
        File.SetAttributes(path, FileAttributes.Normal);
    }

    private static void LetGoChecks()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Folder, "held")).FullName;
        var path = Make(@"held\a.txt", new string('x', 900_000));
        using (var stream = new LetGoStream(path, default))
        {
            _ = stream.ReadByte();
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            Check("between two pieces nobody holds the file: another program can have it all to itself", true);
            Directory.Move(folder, folder + "2");
            Check("the folder it is in can be renamed", Directory.Exists(folder + "2"));
            Directory.Move(folder + "2", folder);

            stream.Position = 899_000;
            Is("and it goes on reading", stream.Read(new byte[5000], 0, 5000), 1000);
            File.AppendAllText(path, "more");
            stream.Position = 300_000;
            Check("a file saved over meanwhile is not read half and half", Throws<IOException>(() => stream.ReadByte()));
        }

        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Is("one that another program keeps to itself says so", NoteOf(path), "Another program is using it and does not let anybody else read it.");

        using var stop = new CancellationTokenSource();
        using var stopped = new LetGoStream(path, stop.Token);
        stop.Cancel();
        Check("told to stop, the next piece never comes", Throws<OperationCanceledException>(() => stopped.ReadByte()));
        Check("and a load that is called off is not a damaged file", Throws<OperationCanceledException>(() => Load(path, stop.Token)));
    }

    /// <summary>Every kind of file, cut off and scribbled on. None may throw, or take long.</summary>
    private static void DamagedChecks()
    {
        var random = new Random(11);
        var whole = new (string Name, byte[] Bytes)[]
        {
            ("x.png", Encoded(new PngBitmapEncoder(), 64, 64)), ("x.jpg", Encoded(new JpegBitmapEncoder(), 64, 64, way: 6)), ("x.gif", Encoded(new GifBitmapEncoder(), 64, 64)),
            ("x.tif", Encoded(new TiffBitmapEncoder(), 64, 64)), ("x.pdf", Pdf(2)), ("x.zip", Zip(("a.txt", "hello"), ("b/c.txt", "there"))),
            ("x.csv", "a,b\n\"1\",2\n"u8.ToArray()), ("x.md", "# a\n\n- b **c** [d](e)\n\n|a|b|\n|-|-|\n|1|2|"u8.ToArray()), ("x.cs", "class A { /* \" */ string s = \"\\\"\"; }"u8.ToArray()), ("x.wav", Wav()),
        };

        foreach (var (name, bytes) in whole)
        {
            var slowest = TimeSpan.Zero;
            var good = Load(Make("whole-" + name, bytes));
            (good as PdfContent)?.Pages.Dispose();
            var wrong = good is CardContent ? "even the whole one is not shown: " + good.Note : null;
            for (var n = 0; n < 60 && wrong is null; n++)
            {
                var damaged = (byte[])bytes.Clone();
                if (n % 3 == 0) damaged = damaged[..random.Next(1, damaged.Length)];
                for (var i = random.Next(1, 12); i > 0; i--) damaged[random.Next(damaged.Length)] = (byte)random.Next(256);

                var path = Make("damaged-" + name, damaged);
                var began = Stopwatch.GetTimestamp();
                try
                {
                    var content = Load(path);
                    if (content is PdfContent pdf)
                    {
                        _ = pdf.Pages.DrawAsync(0, 200, default).GetAwaiter().GetResult();
                        pdf.Pages.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    wrong = ex.ToString();
                }

                if (Stopwatch.GetElapsedTime(began) is var took && took > slowest) slowest = took;
            }

            Check($"sixty damaged ones like {name}", wrong is null && slowest.TotalSeconds < 3, wrong ?? $"slowest {slowest.TotalSeconds:0.0} s");
        }
    }
}
