// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>
/// The camera's own notes, for a new file in the same format, brought up to date with what was done
/// to the picture: it is upright now, it may have another size, and the small copy inside still
/// shows what was cropped away.
///
/// Between JPEGs the notes are carried over as they are and changed in place. Windows can write
/// them too, but it gives up on notes that are slightly broken, will not take out the small copy,
/// and moves things that the makers of cameras expect to find where they put them.
/// </summary>
internal sealed partial class KeptNotes
{
    /// <summary>A piece of a JPEG says how long it is in two bytes.</summary>
    private const int LongestPiece = 65533;

    /// <summary>Whole pieces, to go in behind the first one of the new JPEG.</summary>
    internal byte[]? Pieces { get; private init; }

    /// <summary>For a TIFF, which is one with its notes.</summary>
    internal BitmapMetadata? ForWindows { get; private init; }

    /// <summary>Null when there are none, or when the new format has no place for them.</summary>
    internal static KeptNotes? For(Picture picture, ImageFormat format, int width, int height, bool withoutDetails)
    {
        if (format.ContainerFormat == Formats.Jpeg && withoutDetails)
        {
            // What the colours are is nothing private, and some cameras say it only there.
            return picture.Details.IsAdobeRgbByNote && picture.Profile is null && DetailRemover.Notes(1, true) is { } colours
                ? new KeptNotes { Pieces = Piece(0xE1, "Exif\0\0", colours) }
                : null;
        }

        if (withoutDetails || picture.Container != format.ContainerFormat) return null;
        if (format.ContainerFormat == Formats.Jpeg && picture.Parts is { Kind: FileKind.Jpeg } parts) return new KeptNotes { Pieces = FromJpeg(picture.File, parts, width, height) };
        return format.ContainerFormat == Formats.Tiff && FromTiff(picture, width, height) is { } notes ? new KeptNotes { ForWindows = notes } : null;
    }

    private static byte[] FromJpeg(Stream file, PictureParts parts, int width, int height)
    {
        using var kept = new MemoryStream();
        foreach (var part in parts.Parts)
        {
            if (part.Kind is not (PartKind.Exif or PartKind.Xmp or PartKind.Iptc or PartKind.Words)) continue;

            var body = PictureParts.Take(file, part.Body, (int)part.BodyLength);
            switch (part.Kind)
            {
                case PartKind.Exif:
                    Update(body, width, height);
                    kept.Write(Piece(0xE1, "Exif\0\0", body));
                    break;
                case PartKind.Xmp:
                    var text = Encoding.UTF8.GetString(body);

                    // Small copies again, written out as letters. Rare, and not worth more than this.
                    if (!text.Contains("xmpGImg:image", StringComparison.Ordinal))
                        kept.Write(Piece(0xE1, "http://ns.adobe.com/xap/1.0/\0", Encoding.UTF8.GetBytes(WhichWayUp().Replace(text, "${1}1"))));
                    break;
                case PartKind.Iptc: kept.Write(Piece(0xED, "Photoshop 3.0\0", WithoutSmallCopy(body))); break;
                default: kept.Write(Piece(0xFE, "", body)); break;
            }
        }

        return kept.ToArray();
    }

    [GeneratedRegex("(tiff:Orientation(?:=[\"']|>))[1-8]")]
    private static partial Regex WhichWayUp();

    private static byte[] Piece(byte marker, string name, byte[] body)
    {
        var length = 2 + name.Length + body.Length;
        return length > LongestPiece ? [] : [0xFF, marker, (byte)(length >> 8), (byte)length, .. Encoding.ASCII.GetBytes(name), .. body];
    }

    /// <summary>Only numbers are changed, and always where they stand, so that nothing moves.</summary>
    private static void Update(byte[] notes, int width, int height)
    {
        var tiff = new TiffReader(new MemoryStream(notes));
        if (!tiff.IsTiff) return;

        foreach (var entry in tiff.Entries(tiff.First).ToArray())
        {
            if (entry.Tag == 0x0112) Put(entry, 1);
            if (entry.Tag != 0x8769) continue;

            foreach (var inner in tiff.Entries(tiff.Number(entry)).ToArray())
            {
                if (inner.Tag == 0xA002) Put(inner, width);
                if (inner.Tag == 0xA003) Put(inner, height);
            }
        }

        // The small copy: its dots, the list that says where they are, and the way to that list.
        var second = tiff.NextAfter(tiff.First);
        if (second == 0) return;

        var list = tiff.Entries(second).ToArray();
        foreach (var (whereTag, longTag) in new[] { (0x0201, 0x0202), (0x0111, 0x0117) })
        {
            var (where, length) = (list.FirstOrDefault(e => e.Tag == whereTag), list.FirstOrDefault(e => e.Tag == longTag));
            if (where.Count == 1 && length.Count == 1) Clear(tiff.Number(where), tiff.Number(length));
        }

        Clear(second, 2 + (list.Length * 12L) + 4);
        Clear(tiff.PlaceOfNext(tiff.First), 4);

        void Clear(long from, long length)
        {
            if (from <= 0 || from >= notes.Length || length <= 0) return;
            Array.Clear(notes, (int)from, (int)Math.Min(length, notes.Length - from));
        }

        void Put(TiffEntry entry, int value)
        {
            var size = entry.Type switch { 3 => 2, 4 => 4, _ => 0 };
            if (size == 0 || entry.Count != 1 || entry.Where + size > notes.Length) return;

            var at = notes.AsSpan((int)entry.Where, size);
            if (size == 2 && tiff.IsBigEndian) BinaryPrimitives.WriteUInt16BigEndian(at, (ushort)Math.Min(value, ushort.MaxValue));
            else if (size == 2) BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)Math.Min(value, ushort.MaxValue));
            else if (tiff.IsBigEndian) BinaryPrimitives.WriteInt32BigEndian(at, value);
            else BinaryPrimitives.WriteInt32LittleEndian(at, value);
        }
    }

    /// <summary>The same list without the two numbers under which Photoshop keeps a small copy.</summary>
    private static byte[] WithoutSmallCopy(byte[] bytes)
    {
        using var kept = new MemoryStream();
        for (var at = 0; at + 12 <= bytes.Length && bytes.AsSpan(at, 4).SequenceEqual("8BIM"u8);)
        {
            var number = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at + 4));
            var name = bytes[at + 6] + 1;
            var size = at + 6 + name + (name & 1);
            if (size + 4 > bytes.Length) break;

            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(size));
            var next = size + 4L + length + (length & 1);
            if (size + 4L + length > bytes.Length) break;

            var end = (int)Math.Min(next, bytes.Length);
            if (number is not (0x0409 or 0x040C)) kept.Write(bytes, at, end - at);
            at = end;
        }

        return kept.ToArray();
    }

    private static BitmapMetadata? FromTiff(Picture picture, int width, int height)
    {
        try
        {
            if (picture.Frame?.Metadata is not BitmapMetadata original) return null;

            var notes = original.Clone();
            foreach (var (where, value) in new (string, object)[]
            {
                ("/ifd/{ushort=274}", (ushort)1), ("/ifd/exif/{ushort=40962}", (uint)width), ("/ifd/exif/{ushort=40963}", (uint)height),
            })
            {
                if (notes.ContainsQuery(where)) notes.SetQuery(where, value);
            }

            return notes;
        }
        catch (Exception ex) when (ex is IOException or FormatException or ArgumentException or NotSupportedException or InvalidOperationException or COMException)
        {
            // Losing the notes is a far smaller loss than losing the picture.
            Core.Log.Write($"convert: metadata not copied ({ex.GetType().Name})");
            return null;
        }
    }
}
