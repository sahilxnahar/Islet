// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert.Tests;

/// <summary>Pictures to try things on. Put together here byte by byte where Windows would tidy them up.</summary>
internal static partial class Checks
{
    // ---- dots ----

    private static BitmapSource Dots(int width, int height, Func<int, int, (int Red, int Green, int Blue, int Alpha)> at, bool isSeeThrough = false)
    {
        var step = isSeeThrough ? 4 : 3;
        var dots = new byte[width * height * step];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (red, green, blue, alpha) = at(x, y);
                var i = ((y * width) + x) * step;
                (dots[i], dots[i + 1], dots[i + 2]) = ((byte)blue, (byte)green, (byte)red);
                if (isSeeThrough) dots[i + 3] = (byte)alpha;
            }
        }

        var picture = BitmapSource.Create(width, height, 96, 96, isSeeThrough ? PixelFormats.Bgra32 : PixelFormats.Bgr24, null, dots, width * step);
        picture.Freeze();
        return picture;
    }

    /// <summary>A quarter each of four colours, so that a wrong turn shows: RGBY is upright.</summary>
    private static BitmapSource Quarters(int width, int height, string colours = "RGBY") => Dots(width, height, (x, y) =>
        colours[(y * 2 / height * 2) + (x * 2 / width)] switch
        {
            'R' => (230, 20, 20, 255),
            'G' => (20, 230, 20, 255),
            'B' => (20, 20, 230, 255),
            _ => (230, 230, 20, 255),
        });

    /// <summary>Something like a photo: smooth, with fine grain that is hard to squeeze.</summary>
    private static BitmapSource Photo(int width, int height, int seed = 1)
    {
        var chance = new Random(seed);
        return Dots(width, height, (x, y) =>
        {
            var grain = chance.Next(-14, 15);
            var light = 128 + (70 * Math.Sin((x + (seed * 40)) * 9.0 / width)) + (45 * Math.Cos(y * 13.0 / height));
            return (Byte(light + grain), Byte((light * 0.8) + 20 + grain), Byte(230 - (light * 0.7) + grain), 255);
        });

        static int Byte(double value) => (int)Math.Clamp(value, 0, 255);
    }

    private static BitmapSource Plain(int width, int height, byte tone) => Dots(width, height, (_, _) => (tone, tone, tone, 255));

    // ---- files ----

    private static byte[] Encoded(BitmapEncoder encoder, params BitmapSource[] pictures) => Encoded(encoder, null, pictures);

    private static byte[] Encoded(BitmapEncoder encoder, ColorContext? profile, params BitmapSource[] pictures)
    {
        foreach (var picture in pictures)
            encoder.Frames.Add(BitmapFrame.Create(picture, null, null, profile is null ? null : new ReadOnlyCollection<ColorContext>([profile])));
        using var to = new MemoryStream();
        encoder.Save(to);
        return to.ToArray();
    }

    private static byte[] Jpeg(BitmapSource picture, int quality = 92) => Encoded(new JpegBitmapEncoder { QualityLevel = quality }, picture);

    private static byte[] Png(BitmapSource picture) => Encoded(new PngBitmapEncoder(), picture);

    private static string Make(string name, byte[] bytes)
    {
        var path = Path.Combine(Folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // ---- what a camera and other programs put into a file ----

    private const string Secret = "SECRETNAME";

    private sealed class ExifList
    {
        internal List<(int Tag, int Type, int Count, byte[] Value)> Entries { get; } = [];

        internal ExifList Text(int tag, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text + "\0");
            Entries.Add((tag, 2, bytes.Length, bytes));
            return this;
        }

        internal ExifList Short(int tag, int value)
        {
            Entries.Add((tag, 3, 1, [(byte)value, (byte)(value >> 8)]));
            return this;
        }

        internal ExifList Fractions(int tag, params int[] pairs)
        {
            var bytes = new byte[pairs.Length * 4];
            for (var i = 0; i < pairs.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), pairs[i]);
            Entries.Add((tag, 5, pairs.Length / 2, bytes));
            return this;
        }
    }

    /// <summary>A camera's notes, "little end first" as phones write them.</summary>
    private static byte[] CameraNotes(ExifList main, ExifList? camera = null, ExifList? place = null, byte[]? small = null)
    {
        var bytes = new List<byte>();
        bytes.AddRange("II*\0"u8);
        bytes.AddRange([8, 0, 0, 0]);

        void Number(int value) => bytes.AddRange(BitConverter.GetBytes(value));

        // A list, then whatever did not fit in it. Returns where the pointers in it are.
        Dictionary<int, int> List(ExifList list, params int[] pointers)
        {
            var all = list.Entries.Concat(pointers.Select(static p => (Tag: p, Type: 4, Count: 1, Value: new byte[4]))).OrderBy(static e => e.Tag).ToArray();
            var found = new Dictionary<int, int>();
            bytes.AddRange([(byte)all.Length, 0]);
            var room = bytes.Count + (all.Length * 12) + 4;
            var over = new List<byte>();
            foreach (var (tag, type, count, value) in all)
            {
                bytes.AddRange([(byte)tag, (byte)(tag >> 8), (byte)type, 0]);
                Number(count);
                if (pointers.Contains(tag)) found[tag] = bytes.Count;
                if (value.Length <= 4)
                {
                    bytes.AddRange(value);
                    bytes.AddRange(new byte[4 - value.Length]);
                }
                else
                {
                    Number(room + over.Count);
                    over.AddRange(value);
                    if ((over.Count & 1) == 1) over.Add(0);
                }
            }

            found[-1] = bytes.Count;
            Number(0);
            bytes.AddRange(over);
            return found;
        }

        void Point(int from)
        {
            var here = BitConverter.GetBytes(bytes.Count);
            for (var i = 0; i < 4; i++) bytes[from + i] = here[i];
        }

        List<int> wanted = [];
        if (camera is not null) wanted.Add(0x8769);
        if (place is not null) wanted.Add(0x8825);
        var places = List(main, [.. wanted]);
        if (camera is not null)
        {
            Point(places[0x8769]);
            List(camera);
        }

        if (place is not null)
        {
            Point(places[0x8825]);
            List(place);
        }

        if (small is not null)
        {
            Point(places[-1]);
            var second = List(new ExifList().Short(0x0103, 6), 0x0201, 0x0202);
            Point(second[0x0201]);
            var length = BitConverter.GetBytes(small.Length);
            for (var i = 0; i < 4; i++) bytes[second[0x0202] + i] = length[i];
            bytes.AddRange(small);
        }

        return [.. bytes];
    }

    /// <summary>Everything a phone would say, and a few things only editing programs do.</summary>
    private static byte[] AllCameraNotes(int orientation = 1, bool isAdobeRgb = false)
    {
        var camera = new ExifList().Text(0x9003, "2024:03:05 14:25:36").Text(0xA430, "Owner " + Secret).Text(0xA431, "SERIAL-99887");
        return CameraNotes(
            new ExifList().Text(0x010F, "Pretend").Text(0x0110, "Pretend Phone 7").Short(0x0112, orientation).Text(0x0131, "Editor " + Secret).Text(0x013B, "Artist " + Secret),
            camera,
            new ExifList().Text(1, "N").Fractions(2, 19, 1, 4, 1, 3372, 100).Text(3, "E").Fractions(4, 72, 1, 52, 1, 3996, 100),
            Jpeg(Quarters(40, 30)));
    }

    private const string XmpNotes =
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\" " +
        "xmlns:photoshop=\"http://ns.adobe.com/photoshop/1.0/\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" " +
        "photoshop:City=\"Town " + Secret + "\" xmp:CreatorTool=\"Tool\"><dc:creator><rdf:Seq><rdf:li>Writer " + Secret + "</rdf:li></rdf:Seq></dc:creator></rdf:Description></rdf:RDF></x:xmpmeta>";

    /// <summary>The same as some programs write it: nobody says what the names in it mean.</summary>
    private static readonly string BrokenXmpNotes = System.Text.RegularExpressions.Regex.Replace(XmpNotes, " xmlns:(rdf|photoshop|xmp|dc)=\"[^\"]*\"", "");

    private static byte[] Segment(byte marker, params byte[][] body)
    {
        var length = body.Sum(static b => b.Length) + 2;
        return [0xFF, marker, (byte)(length >> 8), (byte)length, .. body.SelectMany(static b => b)];
    }

    private static byte[] Latin(string text) => Encoding.Latin1.GetBytes(text);

    /// <summary>Puts pieces into a JPEG, after its first one.</summary>
    private static byte[] With(byte[] jpeg, params byte[][] segments)
    {
        var after = jpeg[3] == 0xE0 ? 4 + ((jpeg[4] << 8) | jpeg[5]) : 2;
        return [.. jpeg[..after], .. segments.SelectMany(static s => s), .. jpeg[after..]];
    }

    private static byte[] ExifSegment(byte[] notes) => Segment(0xE1, Latin("Exif\0\0"), notes);

    private static byte[] NewspaperNotes()
    {
        byte[] Record(byte number, string text) => [0x1C, 2, number, 0, (byte)text.Length, .. Latin(text)];
        byte[] records = [.. Record(80, "Byline " + Secret), .. Record(90, "City " + Secret)];
        return [.. Latin("8BIM"), 4, 4, 0, 0, 0, 0, 0, (byte)records.Length, .. records];
    }

    private static byte[] FullJpeg(int orientation = 1, bool isBroken = false) =>
    [
        .. With(Jpeg(Quarters(320, 240)),
            ExifSegment(AllCameraNotes(orientation)),
            Segment(0xE1, Latin("http://ns.adobe.com/xap/1.0/\0"), Encoding.UTF8.GetBytes(isBroken ? BrokenXmpNotes : XmpNotes)),
            Segment(0xED, Latin("Photoshop 3.0\0"), NewspaperNotes()),
            ProfileSegment(),
            Segment(0xFE, Latin("Comment " + Secret)),
            Segment(0xE7, Latin("Unknown " + Secret))),

        // A phone's "live" photo keeps its film after the end of the picture.
        .. Latin("....ftypmp4 film " + Secret),
    ];

    private static byte[] PngPiece(string name, byte[] body)
    {
        byte[] named = [.. Latin(name), .. body];
        var (length, sum) = (new byte[4], new byte[4]);
        BinaryPrimitives.WriteInt32BigEndian(length, body.Length);
        BinaryPrimitives.WriteUInt32BigEndian(sum, Sum(named));
        return [.. length, .. named, .. sum];
    }

    private static uint Sum(byte[] bytes)
    {
        var sum = uint.MaxValue;
        foreach (var one in bytes)
        {
            sum ^= one;
            for (var i = 0; i < 8; i++) sum = (sum & 1) == 1 ? (sum >> 1) ^ 0xEDB88320 : sum >> 1;
        }

        return ~sum;
    }

    /// <summary>Puts pieces into a PNG, right after the one that says how big it is.</summary>
    private static byte[] WithPieces(byte[] png, params byte[][] pieces) => [.. png[..33], .. pieces.SelectMany(static p => p), .. png[33..]];

    private static byte[] Squeezed(byte[] bytes)
    {
        using var to = new MemoryStream();
        using (var squeeze = new ZLibStream(to, CompressionLevel.Fastest, leaveOpen: true)) squeeze.Write(bytes);
        return to.ToArray();
    }

    // ---- a colour profile that nobody can mistake for the ordinary one: red and green are swapped ----

    private static byte[]? _swapped;

    private static byte[] SwappedProfile
    {
        get
        {
            return _swapped ??= Build();

            static byte[] Build()
            {
                static byte[] Long(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
                static byte[] Place(double x, double y, double z) =>
                    [.. Latin("XYZ "), 0, 0, 0, 0, .. Long((int)Math.Round(x * 65536)), .. Long((int)Math.Round(y * 65536)), .. Long((int)Math.Round(z * 65536))];

                byte[] curve = [.. Latin("curv"), 0, 0, 0, 0, 0, 0, 0, 1, 2, 0x33, 0, 0];
                byte[] title = [.. Latin("desc"), 0, 0, 0, 0, 0, 0, 0, 8, .. Latin("Swapped\0"), .. new byte[79]];
                byte[] right = [.. Latin("text"), 0, 0, 0, 0, .. Latin("None\0"), 0, 0, 0];

                (string Name, byte[] Body)[] tags =
                [
                    ("desc", [.. title, .. new byte[(4 - (title.Length % 4)) % 4]]), ("cprt", right), ("wtpt", Place(0.9642, 1, 0.8249)),
                    ("rXYZ", Place(0.38515, 0.71687, 0.09708)), ("gXYZ", Place(0.43607, 0.22249, 0.01392)), ("bXYZ", Place(0.14307, 0.06061, 0.7141)),
                    ("rTRC", curve), ("gTRC", curve), ("bTRC", curve),
                ];

                var head = new List<byte>(Long(tags.Length));
                var bodies = new List<byte>();
                var at = 128 + 4 + (tags.Length * 12);
                foreach (var (name, body) in tags)
                {
                    head.AddRange([.. Latin(name), .. Long(at + bodies.Count), .. Long(body.Length)]);
                    bodies.AddRange(body);
                }

                byte[] front =
                [
                    .. Long(at + bodies.Count), 0, 0, 0, 0, 2, 0x10, 0, 0, .. Latin("mntrRGB XYZ "), 7, 0xE8, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0,
                    .. Latin("acsp"), .. new byte[28], .. Long((int)Math.Round(0.9642 * 65536)), .. Long(65536), .. Long((int)Math.Round(0.8249 * 65536)),
                ];
                return [.. front, .. new byte[128 - front.Length], .. head, .. bodies];
            }
        }
    }

    private static byte[] ProfileSegment() => Segment(0xE2, Latin("ICC_PROFILE\0"), [1, 1], SwappedProfile);

    private static bool HasProfile(Seen seen)
    {
        if (seen.Profile is null) return false;
        using var from = seen.Profile.OpenProfileStream();
        using var bytes = new MemoryStream();
        from.CopyTo(bytes);
        return bytes.ToArray().AsSpan().SequenceEqual(SwappedProfile);
    }

    /// <summary>A grey PNG of any size, a few rows at a time: all white but for a black frame of a hundredth.</summary>
    private static string MakeHuge(string name, int width, int height)
    {
        var path = Path.Combine(Folder, name);
        var row = new byte[1 + width];
        var frame = width / 100;
        using var squeezed = new MemoryStream();
        using (var squeeze = new ZLibStream(squeezed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                Array.Fill(row, (byte)(y < frame || y >= height - frame ? 0 : 255), 1, width);
                Array.Fill(row, (byte)0, 1, frame);
                Array.Fill(row, (byte)0, 1 + width - frame, frame);
                squeeze.Write(row);
            }
        }

        var size = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(size, width);
        BinaryPrimitives.WriteInt32BigEndian(size.AsSpan(4), height);
        size[8] = 8;
        File.WriteAllBytes(path, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. PngPiece("IHDR", size), .. PngPiece("IDAT", squeezed.ToArray()), .. PngPiece("IEND", [])]);
        return path;
    }
}
