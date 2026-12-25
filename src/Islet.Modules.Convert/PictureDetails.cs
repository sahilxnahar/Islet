// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

internal enum DetailKind { Place, Date, Camera, Person, Words, Program, SmallCopy, Behind, Other }

/// <param name="Value">As the file has it. Empty when there is nothing to quote, only the fact that it is there.</param>
internal sealed record Detail(DetailKind Kind, string Value);

/// <summary>What a picture says besides the picture.</summary>
internal sealed class PictureDetails
{
    /// <summary>Notes longer than this are read no further. They are found all the same.</summary>
    private const int LongestNote = 1 << 20;

    private const int LongestQuote = 80;

    private readonly List<Detail> _found = [];

    internal IReadOnlyList<Detail> Found => _found;

    /// <summary>1 to 8, as the camera wrote it. 1 when it did not.</summary>
    internal int Orientation { get; private set; } = 1;

    /// <summary>
    /// The camera said "Adobe RGB" in its notes and put no profile in the file. Those notes are
    /// then the only thing that says what the colours are.
    /// </summary>
    internal bool IsAdobeRgbByNote { get; private set; }

    /// <summary>As the camera wrote it, with no time zone and none added.</summary>
    internal DateTime? Taken { get; private set; }

    /// <summary>Whether the file goes on to its end.</summary>
    internal bool IsWhole { get; private set; } = true;

    internal IEnumerable<DetailKind> Kinds => _found.Select(static d => d.Kind).Distinct().Order();

    internal static PictureDetails Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Read(file);
    }

    internal static PictureDetails Read(Stream file)
    {
        var details = new PictureDetails();
        var parts = PictureParts.Read(file);
        details.IsWhole = parts.IsWhole;

        if (parts.Kind == FileKind.Tiff) details.Tiff(file, isFile: true);
        if (parts.Kind == FileKind.Unknown) details.AskWindows(file);

        foreach (var part in parts.Parts)
        {
            switch (part.Kind)
            {
                case PartKind.Exif: details.Tiff(new MemoryStream(Body(file, part)), isFile: false); break;
                case PartKind.Xmp: details.Xmp(XmpText(parts.Kind, part, Body(file, part))); break;
                case PartKind.Iptc: details.Photoshop(Body(file, part)); break;
                case PartKind.Words: details.Words(parts.Kind, part, Body(file, part)); break;
                case PartKind.Time: details.Add(DetailKind.Date, PngTime(Body(file, part))); break;
                case PartKind.Behind when !IsPadding(file, part): details.Add(DetailKind.Behind, ""); break;
                case PartKind.Other: details.Add(DetailKind.Other, ""); break;
                default: break;
            }
        }

        return details;
    }

    private static byte[] Body(Stream file, Part part) => PictureParts.Take(file, part.Body, (int)Math.Min(LongestNote, part.BodyLength));

    /// <summary>Some cameras fill the file up with nothing.</summary>
    private static bool IsPadding(Stream file, Part part) => part.Length <= LongestNote && !Body(file, part).AsSpan().ContainsAnyExcept((byte)0);

    private void Add(DetailKind kind, string value)
    {
        value = Tidy(value);
        if (value.Length > LongestQuote) value = value[..(LongestQuote - 1)] + "…";
        var detail = new Detail(kind, value);
        if (!_found.Contains(detail)) _found.Add(detail);
    }

    private static string Tidy(string value)
    {
        var tidy = new StringBuilder(value.Length);
        foreach (var letter in value) tidy.Append(char.IsControl(letter) ? ' ' : letter);
        return tidy.ToString().Trim();
    }

    // ---- the camera's notes, which are a small TIFF file; a TIFF file is one itself ----

    private void Tiff(Stream file, bool isFile)
    {
        var tiff = new TiffReader(file);
        if (!tiff.IsTiff) return;

        var next = Directory(tiff, tiff.First);

        // In the notes of a photo, the second list describes a small copy of it. In a TIFF file
        // it is the next page.
        if (!isFile && next != 0 && tiff.Entries(next).Any(static e => e.Tag is 0x0201 or 0x0111)) Add(DetailKind.SmallCopy, "");
    }

    private long Directory(TiffReader tiff, long at)
    {
        var (make, model) = ("", "");
        foreach (var entry in tiff.Entries(at).ToArray())
        {
            switch (entry.Tag)
            {
                case 0x0112: Orientation = tiff.Number(entry) is >= 1 and <= 8 and var number ? (int)number : 1; break;
                case 0x010F: make = Tidy(tiff.Text(entry)); break;
                case 0x0110: model = Tidy(tiff.Text(entry)); break;
                case 0x0132: AddDate(tiff.Text(entry), isTaken: false); break;
                case 0x0131 or 0x013C: Quote(DetailKind.Program, tiff.Text(entry)); break;
                case 0x013B or 0x8298: Quote(DetailKind.Person, tiff.Text(entry)); break;
                case 0x010E or 0x010D or 0x011D: Quote(DetailKind.Words, tiff.Text(entry)); break;
                case 0x9C9D: Quote(DetailKind.Person, Encoding.Unicode.GetString(tiff.Bytes(entry))); break;
                case 0x9C9B or 0x9C9C or 0x9C9E or 0x9C9F: Quote(DetailKind.Words, Encoding.Unicode.GetString(tiff.Bytes(entry))); break;
                case 0x02BC: Xmp(Encoding.UTF8.GetString(tiff.Bytes(entry))); break;
                case 0x83BB: Iptc(tiff.Bytes(entry)); break;
                case 0x8649: Photoshop(tiff.Bytes(entry)); break;
                case 0x8769: CameraNotes(tiff, tiff.Number(entry)); break;
                case 0x8825: Place(tiff, tiff.Number(entry)); break;
                default: break;
            }
        }

        // Many write the maker into the model as well: "Canon" and "Canon EOS R6".
        var camera = model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}".Trim();
        if (camera.Length > 0) Add(DetailKind.Camera, camera);
        return tiff.NextAfter(at);
    }

    private void CameraNotes(TiffReader tiff, long at)
    {
        foreach (var entry in tiff.Entries(at).ToArray())
        {
            switch (entry.Tag)
            {
                case 0x9003: AddDate(tiff.Text(entry), isTaken: true); break;
                case 0x9004: AddDate(tiff.Text(entry), isTaken: false); break;
                case 0x9010 or 0x9011 or 0x9012: Quote(DetailKind.Date, tiff.Text(entry)); break;
                case 0x927C: Add(DetailKind.Other, ""); break;
                case 0x9286: Quote(DetailKind.Words, Comment(tiff.Bytes(entry))); break;
                case 0xA420: Add(DetailKind.Other, ""); break;
                case 0xA430: Quote(DetailKind.Person, tiff.Text(entry)); break;
                case 0xA431 or 0xA433 or 0xA434 or 0xA435: Quote(DetailKind.Camera, tiff.Text(entry)); break;
                case 0xA005:
                    var colours = tiff.Entries(tiff.Number(entry)).FirstOrDefault(static e => e.Tag == 1);
                    IsAdobeRgbByNote = colours.Tag == 1 && tiff.Text(colours).StartsWith("R03", StringComparison.Ordinal);
                    break;
                default: break;
            }
        }
    }

    private void Place(TiffReader tiff, long at)
    {
        var entries = tiff.Entries(at).ToArray();
        double? Degrees(int tag, int sideTag)
        {
            var value = entries.FirstOrDefault(e => e.Tag == tag);
            if (value.Tag != tag || value.Count < 3) return null;
            var (degrees, minutes, seconds) = (tiff.Fraction(value, 0), tiff.Fraction(value, 1), tiff.Fraction(value, 2));
            var side = entries.FirstOrDefault(e => e.Tag == sideTag);
            var sign = side.Tag == sideTag && tiff.Text(side) is ['S' or 'W', ..] ? -1 : 1;
            return sign * (degrees + (minutes / 60) + (seconds / 3600));
        }

        if (Degrees(2, 1) is { } north && Degrees(4, 3) is { } east)
        {
            // A camera that never found out where it was writes nothing over nothing.
            if (double.IsFinite(north) && double.IsFinite(east))
                Add(DetailKind.Place, string.Create(CultureInfo.InvariantCulture, $"{north:0.00000}, {east:0.00000}"));
        }
        else if (entries.Any(static e => e.Tag is not 0 and not 0x1D)) Add(DetailKind.Place, "");

        if (entries.FirstOrDefault(static e => e.Tag == 0x1D) is { Tag: 0x1D } date) Quote(DetailKind.Date, tiff.Text(date).Replace(':', '-'));
    }

    private void Quote(DetailKind kind, string value)
    {
        if (Tidy(value).Length > 0) Add(kind, value);
    }

    private void AddDate(string text, bool isTaken)
    {
        text = Tidy(text);

        // "0000:00:00 00:00:00" and "    :  :     :  :  " are how a camera without a clock says so.
        if (!text.Any(static c => c is >= '1' and <= '9')) return;

        if (DateTime.TryParseExact(text, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
        {
            if (isTaken || Taken is null) Taken = when;
            text = when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        Add(DetailKind.Date, text);
    }

    private static string Comment(byte[] bytes)
    {
        // The first eight say what the rest is written in.
        if (bytes.Length <= 8) return "";
        return Encoding.ASCII.GetString(bytes, 0, 7) == "UNICODE" ? Encoding.Unicode.GetString(bytes, 8, bytes.Length - 8) : Encoding.UTF8.GetString(bytes, 8, bytes.Length - 8);
    }

    // ---- notes from editing programs ----

    private static string XmpText(FileKind kind, Part part, byte[] body)
    {
        // A PNG has the name in front, then five odd bytes, and may have squeezed the rest.
        if (kind != FileKind.Png || part.Name is null) return Encoding.UTF8.GetString(body);
        return PngText(part, body) ?? "";
    }

    private void Xmp(string text)
    {
        var before = _found.Count;

        foreach (var (kind, names) in XmpNames)
        {
            foreach (var name in names)
            {
                if (XmpValue(text, name) is { } value) Add(kind, value);
            }
        }

        // Empty wrappers are common, and an empty wrapper tells nobody anything. Anything else is
        // worth a line even when nothing in it is known here.
        if (_found.Count == before && (text.Contains("rdf:Description", StringComparison.Ordinal) || text.Length == 0)) Add(DetailKind.Other, "");
    }

    private static readonly (DetailKind, string[])[] XmpNames =
    [
        (DetailKind.Place, ["exif:GPSLatitude", "exif:GPSLongitude", "photoshop:City", "photoshop:State", "photoshop:Country", "Iptc4xmpCore:Location", "Iptc4xmpExt:LocationCreated"]),
        (DetailKind.Date, ["exif:DateTimeOriginal", "photoshop:DateCreated", "xmp:CreateDate", "xmp:ModifyDate", "xmp:MetadataDate"]),
        (DetailKind.Camera, ["tiff:Make", "tiff:Model", "aux:Lens", "aux:SerialNumber", "exifEX:BodySerialNumber"]),
        (DetailKind.Person, ["dc:creator", "dc:rights", "xmpRights:Owner", "Iptc4xmpExt:PersonInImage", "mwg-rs:Name", "MPReg:PersonDisplayName", "photoshop:AuthorsPosition"]),
        (DetailKind.Words, ["dc:title", "dc:description", "dc:subject", "photoshop:Headline", "Iptc4xmpCore:AltTextAccessibility"]),
        (DetailKind.Program, ["xmp:CreatorTool"]),
        (DetailKind.Other, ["xmpMM:DocumentID", "xmpMM:History", "GCamera:MicroVideo", "GCamera:MotionPhoto"]),
    ];

    /// <summary>
    /// Written either as an attribute or as an element, perhaps with a list inside. Read as text:
    /// a parser would refuse the many that are slightly broken, and say that nothing is there.
    /// </summary>
    private static string? XmpValue(string text, string name)
    {
        var at = text.IndexOf(name, StringComparison.Ordinal);
        if (at < 1) return null;

        var after = at + name.Length;
        if (after + 1 < text.Length && text[after] == '=' && text[after + 1] is '"' or '\'')
        {
            var end = text.IndexOf(text[after + 1], after + 2);
            return end < 0 ? "" : text[(after + 2)..end];
        }

        if (text[at - 1] != '<') return null;
        var close = text.IndexOf("</" + name, after, StringComparison.Ordinal);
        var open = text.IndexOf('>', after);
        if (close < 0 || open < 0 || open > close) return "";

        var inside = new StringBuilder();
        var isTag = false;
        foreach (var letter in text.AsSpan(open + 1, Math.Min(close - open - 1, 2000)))
        {
            if (letter == '<') isTag = true;
            else if (letter == '>') isTag = false;
            else if (!isTag) inside.Append(char.IsWhiteSpace(letter) ? ' ' : letter);
        }

        return string.Join(' ', inside.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private void Photoshop(byte[] bytes)
    {
        // Pieces that begin with 8BIM; number 0x0404 is the one newspapers use.
        var at = 0;
        var known = false;
        while (at + 12 <= bytes.Length && bytes.AsSpan(at, 4).SequenceEqual("8BIM"u8))
        {
            var number = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at + 4));
            var name = bytes[at + 6] + 1;
            at += 6 + name + (name & 1);
            if (at + 4 > bytes.Length) break;
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at));
            at += 4;
            if (length > bytes.Length - at) break;

            if (number == 0x0404) known |= Iptc(bytes.AsSpan(at, (int)length).ToArray());
            if (number is 0x0409 or 0x040C) Add(DetailKind.SmallCopy, "");
            at += (int)(length + (length & 1));
        }

        if (!known) Add(DetailKind.Other, "");
    }

    private bool Iptc(byte[] bytes)
    {
        var before = _found.Count;
        for (var at = 0; at + 5 <= bytes.Length && bytes[at] == 0x1C;)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at + 3));
            if (at + 5 + length > bytes.Length) break;
            var text = Encoding.UTF8.GetString(bytes, at + 5, length);

            if (bytes[at + 1] == 2)
            {
                var kind = bytes[at + 2] switch
                {
                    55 or 60 or 62 or 63 => DetailKind.Date,
                    80 or 85 or 110 or 115 or 116 or 122 => DetailKind.Person,
                    90 or 92 or 95 or 100 or 101 => DetailKind.Place,
                    5 or 25 or 105 or 120 => DetailKind.Words,
                    65 => DetailKind.Program,
                    _ => (DetailKind?)null,
                };
                if (kind is { } which) Quote(which, text);
            }

            at += 5 + length;
        }

        return _found.Count > before;
    }

    // ---- words written straight into the file ----

    private void Words(FileKind kind, Part part, byte[] body)
    {
        if (kind != FileKind.Png)
        {
            // A long comment in a GIF has a length byte every 255 letters. For a quotation of
            // eighty letters that does not matter.
            Add(DetailKind.Words, Encoding.UTF8.GetString(body));
            return;
        }

        var text = PngText(part, body) ?? "";
        var which = part.Name switch
        {
            "Author" or "Copyright" or "Artist" => DetailKind.Person,
            "Software" => DetailKind.Program,
            "Creation Time" or "date:create" or "date:modify" or "date:timestamp" => DetailKind.Date,
            "Source" or "Model" or "Make" => DetailKind.Camera,
            not null when part.Name.StartsWith("Raw profile type", StringComparison.Ordinal) => DetailKind.Other,
            _ => DetailKind.Words,
        };
        Add(which, which == DetailKind.Other ? "" : text);
    }

    private static string? PngText(Part part, byte[] body)
    {
        var start = (part.Name?.Length ?? 0) + 1;

        // The last four bytes are the check sum.
        var end = body.Length - (body.Length < LongestNote ? 4 : 0);
        if (start >= end) return null;

        // Three ways to write it down: tEXt has the text, zTXt a method and squeezed text, and
        // iTXt two flags and two more names in front. Which one, the first bytes give away.
        if (body[start] == 0 && start + 2 < end && body[start + 1] == 0x78) return Unsqueeze(body, start + 1, end);
        if (body[start] is 0 or 1 && start + 2 < end)
        {
            var isSqueezed = body[start] == 1;
            var at = start + 2;
            for (var names = 0; names < 2 && at < end; at++) if (body[at] == 0) names++;
            if (at >= end) return "";
            return isSqueezed ? Unsqueeze(body, at, end) : Encoding.UTF8.GetString(body, at, end - at);
        }

        return Encoding.Latin1.GetString(body, start, end - start);
    }

    private static string Unsqueeze(byte[] body, int from, int to)
    {
        try
        {
            using var squeezed = new ZLibStream(new MemoryStream(body, from, to - from), CompressionMode.Decompress);

            // Not all of it, whatever it says: a few bytes can be made to swell into gigabytes.
            var text = new byte[1 << 16];
            var read = squeezed.ReadAtLeast(text, text.Length, throwOnEndOfStream: false);
            return Encoding.UTF8.GetString(text, 0, read);
        }
        catch (InvalidDataException)
        {
            return "";
        }
    }

    private static string PngTime(byte[] body) => body.Length < 7
        ? ""
        : string.Create(CultureInfo.InvariantCulture, $"{BinaryPrimitives.ReadUInt16BigEndian(body):0000}-{body[2]:00}-{body[3]:00} {body[4]:00}:{body[5]:00}");

    // ---- every other kind: HEIC, camera raw and JPEG XR, which Windows can read ----

    private static readonly (DetailKind Kind, string Name)[] WindowsNames =
    [
        (DetailKind.Camera, "System.Photo.CameraManufacturer"),
        (DetailKind.Camera, "System.Photo.CameraModel"), (DetailKind.Camera, "System.Photo.LensModel"), (DetailKind.Camera, "System.Photo.CameraSerialNumber"),
        (DetailKind.Date, "System.Photo.DateTaken"), (DetailKind.Person, "System.Author"), (DetailKind.Person, "System.Copyright"),
        (DetailKind.Words, "System.Title"), (DetailKind.Words, "System.Comment"), (DetailKind.Words, "System.Keywords"), (DetailKind.Program, "System.ApplicationName"),
    ];

    private void AskWindows(Stream file)
    {
        file.Position = 0;
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None).Frames[0];
        if (frame.Metadata is not BitmapMetadata notes) return;

        // The place is three fractions and a letter each way. One that makes no sense is still said to be
        // there, unless it is nothing over nothing, from a camera that never found out where it was.
        // Not translated: these are parts of the names Windows has for them.
        var (north, east) = (Degrees("Latitude", 'S'), Degrees("Longitude", 'W'));
        if (north is { } n && east is { } e)
        {
            if (double.IsFinite(n) && double.IsFinite(e)) Add(DetailKind.Place, string.Create(CultureInfo.InvariantCulture, $"{n:0.00000}, {e:0.00000}"));
        }
        else if (Ask(notes, "System.GPS.LatitudeNumerator") is not null || Ask(notes, "System.GPS.LongitudeNumerator") is not null)
        {
            Add(DetailKind.Place, "");
        }

        double? Degrees(string way, char below)
        {
            // System.GPS.Latitude itself, which would be the sum, is there for JPEG and not for HEIC.
            if (Ask(notes, $"System.GPS.{way}Numerator") is not uint[] { Length: 3 } over || Ask(notes, $"System.GPS.{way}Denominator") is not uint[] { Length: 3 } under) return null;
            var degrees = ((double)over[0] / under[0]) + ((double)over[1] / under[1] / 60) + ((double)over[2] / under[2] / 3600);
            return Ask(notes, $"System.GPS.{way}Ref") is string { Length: > 0 } side && char.ToUpperInvariant(side[0]) == below ? -degrees : degrees;
        }

        foreach (var (kind, name) in WindowsNames)
        {
            switch (Ask(notes, name))
            {
                case null: break;
                case string[] several: Quote(kind, string.Join(", ", several)); break;
                case System.Runtime.InteropServices.ComTypes.FILETIME time:
                    var when = DateTime.FromFileTime(((long)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime);
                    Taken ??= when;
                    Add(kind, when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                    break;
                case string text: Quote(kind, text); break;
                case var other: Add(kind, other.ToString() ?? ""); break;
            }
        }
    }

    private static object? Ask(BitmapMetadata notes, string name)
    {
        try
        {
            return notes.GetQuery(name);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException or IOException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
