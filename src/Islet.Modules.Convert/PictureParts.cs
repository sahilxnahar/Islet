// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.Text;

namespace Islet.Modules.Convert;

/// <summary>What a part of a picture file is.</summary>
internal enum PartKind
{
    /// <summary>The picture, or something needed to show it as it should look.</summary>
    Picture,
    Profile,
    Exif,
    Xmp,
    Iptc,
    Words,
    Time,

    /// <summary>Something after the end: the film in a moving photo, or a second picture.</summary>
    Behind,
    Other,
}

/// <param name="Start">Where the part begins, with whatever says how long it is.</param>
/// <param name="Length">All of it.</param>
/// <param name="Body">Where what it says begins.</param>
/// <param name="Name">What a PNG calls a text.</param>
/// <param name="Instead">What to write in its place in a copy without private details.</param>
internal sealed record Part(PartKind Kind, long Start, long Length, long Body = 0, string? Name = null, byte[]? Instead = null)
{
    internal long BodyLength => Start + Length - Body;
}

internal enum FileKind { Unknown, Jpeg, Png, WebP, Gif, Tiff }

/// <summary>
/// A picture file as the row of parts it is made of, without looking at the picture itself.
///
/// Knowing the parts is what makes it possible to take the private ones out and leave every dot
/// of the picture as it was: nothing is decoded and nothing is squeezed a second time.
///
/// Every file here is somebody else's bytes. A length is checked against the file before it is
/// used, and anything that does not add up makes the file not <see cref="IsWhole"/>.
/// </summary>
internal sealed class PictureParts
{
    private PictureParts(FileKind kind, List<Part> parts, bool isWhole) => (Kind, Parts, IsWhole) = (kind, parts, isWhole);

    internal FileKind Kind { get; }

    internal IReadOnlyList<Part> Parts { get; }

    /// <summary>Whether the file goes on to its proper end. A download that broke off does not.</summary>
    internal bool IsWhole { get; }

    internal static PictureParts Read(Stream file)
    {
        var head = Take(file, 0, 16);
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return Jpeg(file);
        if (head.AsSpan().StartsWith<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return Png(file);
        if (Text(head, 0, 4) == "RIFF" && Text(head, 8, 4) == "WEBP") return WebP(file);
        if (Text(head, 0, 6) is "GIF87a" or "GIF89a") return Gif(file);
        if (Text(head, 0, 4) is "II*\0" or "MM\0*") return new(FileKind.Tiff, [], true);
        return new(FileKind.Unknown, [], true);
    }

    // ---- JPEG: markers, each with its length, and the picture between them ----

    private static PictureParts Jpeg(Stream file)
    {
        var parts = new List<Part> { new(PartKind.Picture, 0, 2) };
        long at = 2;

        while (true)
        {
            var marker = Take(file, at, 4);
            if (marker.Length < 2 || marker[0] != 0xFF) return new(FileKind.Jpeg, parts, false);

            // Padding before a marker, which the format allows.
            if (marker[1] == 0xFF)
            {
                at++;
                continue;
            }

            if (marker[1] == 0xD9)
            {
                parts.Add(new(PartKind.Picture, at, 2));
                at += 2;
                if (at < file.Length) parts.Add(new(PartKind.Behind, at, file.Length - at, at));
                return new(FileKind.Jpeg, parts, true);
            }

            if (marker.Length < 4) return new(FileKind.Jpeg, parts, false);
            var length = 2L + BinaryPrimitives.ReadUInt16BigEndian(marker.AsSpan(2));
            if (length < 4 || at + length > file.Length) return new(FileKind.Jpeg, parts, false);

            parts.Add(JpegPart(file, marker[1], at, length));
            at += length;

            // After "start of scan" comes the picture itself, which has no length: it goes on to
            // the next marker that is not part of it.
            if (marker[1] != 0xDA) continue;
            var end = EndOfScan(file, at);
            if (end > at) parts.Add(new(PartKind.Picture, at, end - at));
            at = end;
        }
    }

    private static Part JpegPart(Stream file, byte marker, long at, long length)
    {
        var body = at + 4;
        if (marker == 0xFE) return new(PartKind.Words, at, length, body);
        if (marker is < 0xE0 or > 0xEF) return new(PartKind.Picture, at, length, body);

        var name = Text(Take(file, body, (int)Math.Min(32, length - 4)), 0, 32);
        switch (marker)
        {
            case 0xE0 when name.StartsWith("JFIF\0", StringComparison.Ordinal):
                // Sixteen bytes, and after them room for a small copy of the picture, which is the
                // picture before anybody cropped it.
                var small = length > 18 ? Take(file, at, 18) : null;
                if (small is { Length: 18 }) (small[2], small[3], small[16], small[17]) = (0, 16, 0, 0);
                return new(PartKind.Picture, at, length, body, Instead: small);
            case 0xE1 when name.StartsWith("Exif\0\0", StringComparison.Ordinal): return new(PartKind.Exif, at, length, body + 6);
            case 0xE1 when name.StartsWith("http://ns.adobe.com/xap/1.0/\0", StringComparison.Ordinal): return new(PartKind.Xmp, at, length, body + 29);
            case 0xE2 when name.StartsWith("ICC_PROFILE\0", StringComparison.Ordinal): return new(PartKind.Profile, at, length, body + 14);
            case 0xED when name.StartsWith("Photoshop 3.0\0", StringComparison.Ordinal): return new(PartKind.Iptc, at, length, body + 14);

            // Says how the colours are stored. Without it they come out wrong.
            case 0xEE when name.StartsWith("Adobe", StringComparison.Ordinal): return new(PartKind.Picture, at, length, body);
            default: return new(PartKind.Other, at, length, body);
        }
    }

    private static long EndOfScan(Stream file, long at)
    {
        var buffer = new byte[1 << 16];
        file.Position = at;

        // The last byte of the block before, in case a marker is cut in two.
        var before = (byte)0;
        while (true)
        {
            var read = file.Read(buffer);
            if (read == 0) return file.Length;

            if (before == 0xFF && IsMarker(buffer[0])) return at - 1;
            for (var i = 0; i < read - 1; i++)
            {
                var next = buffer.AsSpan(i, read - 1 - i).IndexOf((byte)0xFF);
                if (next < 0) break;
                i += next;
                if (IsMarker(buffer[i + 1])) return at + i;
            }

            before = buffer[read - 1];
            at += read;
        }

        // FF 00 is a dot that happens to be FF, FF D0 to D7 are milestones inside the picture.
        static bool IsMarker(byte second) => second is not 0 and not 0xFF and not (>= 0xD0 and <= 0xD7);
    }

    // ---- PNG: named pieces ----

    private static PictureParts Png(Stream file)
    {
        var parts = new List<Part> { new(PartKind.Picture, 0, 8) };
        long at = 8;
        while (Take(file, at, 8) is { Length: 8 } head)
        {
            var length = 12L + BinaryPrimitives.ReadUInt32BigEndian(head);
            if (at + length > file.Length) break;

            var name = Text(head, 4, 4);
            parts.Add(PngPart(file, name, at, length));
            at += length;
            if (name != "IEND") continue;

            if (at < file.Length) parts.Add(new(PartKind.Behind, at, file.Length - at, at));
            return new(FileKind.Png, parts, true);
        }

        return new(FileKind.Png, parts, false);
    }

    private static Part PngPart(Stream file, string name, long at, long length)
    {
        switch (name)
        {
            case "iCCP": return new(PartKind.Profile, at, length, at + 8);
            case "eXIf": return new(PartKind.Exif, at, length, at + 8);
            case "tIME": return new(PartKind.Time, at, length, at + 8);
            case "tEXt" or "zTXt" or "iTXt":
                var words = Take(file, at + 8, (int)Math.Min(80, length - 12));
                var end = Array.IndexOf(words, (byte)0);
                var called = Encoding.Latin1.GetString(words, 0, end < 0 ? words.Length : end);
                return new(called == "XML:com.adobe.xmp" ? PartKind.Xmp : PartKind.Words, at, length, at + 8, called);
            case "IHDR" or "PLTE" or "IDAT" or "IEND" or "tRNS" or "cHRM" or "gAMA" or "sBIT" or "sRGB" or "cICP" or "mDCV" or "cLLI"
                or "bKGD" or "hIST" or "pHYs" or "sPLT" or "acTL" or "fcTL" or "fdAT":
                return new(PartKind.Picture, at, length);
            default: return new(PartKind.Other, at, length, at + 8);
        }
    }

    // ---- WebP: named pieces in a frame that knows its own size ----

    private static PictureParts WebP(Stream file)
    {
        var parts = new List<Part> { new(PartKind.Picture, 0, 12) };
        long at = 12;
        while (Take(file, at, 8) is { Length: 8 } head)
        {
            long body = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            var length = 8 + body + (body & 1);

            // The odd byte at the very end is left off by some programs.
            if (at + 8 + body > file.Length) return new(FileKind.WebP, parts, false);
            length = Math.Min(length, file.Length - at);

            switch (Text(head, 0, 4))
            {
                case "VP8X":
                    // A list of what else is in the file. In a copy without them, neither is it.
                    var flags = Take(file, at, (int)length);
                    if (flags.Length > 8) flags[8] &= unchecked((byte)~0x0C);
                    parts.Add(new(PartKind.Picture, at, length, at + 8, "VP8X", flags));
                    break;
                case "ICCP": parts.Add(new(PartKind.Profile, at, length, at + 8)); break;
                case "EXIF": parts.Add(new(PartKind.Exif, at, length, at + 8 + (Text(Take(file, at + 8, 6), 0, 6) == "Exif\0\0" ? 6 : 0))); break;
                case "XMP ": parts.Add(new(PartKind.Xmp, at, length, at + 8)); break;
                case "VP8 " or "VP8L" or "ALPH" or "ANIM" or "ANMF": parts.Add(new(PartKind.Picture, at, length, at + 8)); break;
                default: parts.Add(new(PartKind.Other, at, length, at + 8)); break;
            }

            at += length;
        }

        return new(FileKind.WebP, parts, at == file.Length && parts.Count > 1);
    }

    // ---- GIF: blocks, each a row of short pieces ----

    private static PictureParts Gif(Stream file)
    {
        var parts = new List<Part>();
        var head = Take(file, 0, 13);
        if (head.Length < 13) return new(FileKind.Gif, parts, false);

        long at = 13 + Palette(head[10]);
        parts.Add(new(PartKind.Picture, 0, at));

        while (Take(file, at, 14) is { Length: > 0 } block)
        {
            long end;
            switch (block[0])
            {
                case 0x3B:
                    parts.Add(new(PartKind.Picture, at, 1));
                    if (at + 1 < file.Length) parts.Add(new(PartKind.Behind, at + 1, file.Length - at - 1, at + 1));
                    return new(FileKind.Gif, parts, true);

                case 0x2C when block.Length >= 10:
                    end = AfterPieces(file, at + 10 + Palette(block[9]) + 1);
                    if (end < 0) return new(FileKind.Gif, parts, false);
                    parts.Add(new(PartKind.Picture, at, end - at));
                    break;

                case 0x21 when block.Length >= 3:
                    end = AfterPieces(file, at + 2);
                    if (end < 0) return new(FileKind.Gif, parts, false);
                    var kind = block[1] switch
                    {
                        0xFE => PartKind.Words,
                        0xFF => Text(block, 3, 11) switch
                        {
                            // How often it repeats, and its colours.
                            "NETSCAPE2.0" or "ANIMEXTS1.0" or "ICCRGBG1012" => PartKind.Picture,
                            "XMP DataXMP" => PartKind.Xmp,
                            _ => PartKind.Other,
                        },
                        _ => PartKind.Picture,
                    };
                    parts.Add(new(kind, at, end - at, kind == PartKind.Xmp ? at + 14 : at + 3));
                    break;

                default: return new(FileKind.Gif, parts, false);
            }

            at = end;
        }

        return new(FileKind.Gif, parts, false);

        static int Palette(byte flags) => (flags & 0x80) == 0 ? 0 : 3 << ((flags & 7) + 1);
    }

    private static long AfterPieces(Stream file, long at)
    {
        while (at < file.Length)
        {
            file.Position = at;
            var length = file.ReadByte();
            at += 1 + length;
            if (length == 0) return at;
        }

        return -1;
    }

    // ---- reading ----

    /// <summary>So many bytes from there, or as many as there are.</summary>
    internal static byte[] Take(Stream file, long at, int count)
    {
        if (at < 0 || at >= file.Length || count <= 0) return [];
        var bytes = new byte[(int)Math.Min(count, file.Length - at)];
        file.Position = at;
        file.ReadExactly(bytes);
        return bytes;
    }

    private static string Text(byte[] bytes, int at, int count) =>
        at >= bytes.Length ? string.Empty : Encoding.Latin1.GetString(bytes, at, Math.Min(count, bytes.Length - at));
}
