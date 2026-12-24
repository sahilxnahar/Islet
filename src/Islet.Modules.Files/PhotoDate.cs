// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;

namespace Islet.Modules.Files;

/// <summary>
/// The moment a photo was taken, from the photo itself.
///
/// The camera writes it as text with no time zone, and it is given back exactly as
/// written. Windows' own property goes through a time zone, which moves a holiday photo
/// to another day. Reads JPEG, HEIC and AVIF, PNG, WebP, TIFF and the raw formats built
/// on it. Every file here is somebody else's bytes, so every offset is checked against
/// the length before it is used, and anything odd is "no date", never a guess.
/// </summary>
internal static class PhotoDate
{
    private const ushort TagExif = 0x8769;
    private const ushort TagTaken = 0x9003;
    private const ushort TagDigitised = 0x9004;

    /// <summary>Generous for the metadata, and small enough that a wrong length costs nothing.</summary>
    private const int LargestBlock = 1 << 20;

    internal static DateTime? Read(string path)
    {
        try
        {
            using var handle = Disk.OpenToRead(path);
            if (handle.IsInvalid) return null;

            // Reading a file that is only in the cloud would download it.
            if (Disk.FactsOf(handle) is not { } facts || Disk.IsCloudOnly(facts.Attributes)) return null;

            using var stream = new FileStream(handle, FileAccess.Read, 4096);
            return Read(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    internal static DateTime? Read(Stream stream)
    {
        var head = Block(stream, 0, 16);
        if (head.Length < 12) return null;

        if (head[0] == 0xFF && head[1] == 0xD8) return FromJpeg(stream);
        if (IsTiff(head)) return FromTiff(new Window(stream, 0, stream.Length));
        if (head.AsSpan(0, 8).SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return FromPng(stream);
        if (Text(head, 0) == "RIFF" && Text(head, 8) == "WEBP") return FromWebP(stream);
        if (Text(head, 4) == "ftyp") return FromHeif(stream);
        return null;
    }

    // ---- where each format keeps it ----------------------------------------

    private static DateTime? FromJpeg(Stream stream)
    {
        long at = 2;
        while (Block(stream, at, 4) is { Length: 4 } marker)
        {
            if (marker[0] != 0xFF) return null;

            // Padding before a marker, which the format allows.
            if (marker[1] == 0xFF) { at++; continue; }

            // The picture itself starts here; nothing about it comes after.
            if (marker[1] is 0xDA or 0xD9) return null;

            var length = BinaryPrimitives.ReadUInt16BigEndian(marker.AsSpan(2));
            if (length < 2) return null;

            if (marker[1] == 0xE1 && length > 14 && Block(stream, at + 4, 6) is { Length: 6 } name && IsExifHeader(name))
                return FromTiff(new Window(stream, at + 10, length - 8));

            at += 2 + length;
        }

        return null;
    }

    private static DateTime? FromPng(Stream stream)
    {
        long at = 8;
        while (Block(stream, at, 8) is { Length: 8 } head)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(head);
            var kind = Text(head, 4);
            if (kind == "eXIf") return FromTiff(new Window(stream, at + 8, length));
            if (kind == "IEND") return null;
            at += 12L + length;
        }

        return null;
    }

    private static DateTime? FromWebP(Stream stream)
    {
        long at = 12;
        while (Block(stream, at, 8) is { Length: 8 } head)
        {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            if (Text(head, 0) == "EXIF")
            {
                // Some programs put the JPEG header in front of it here as well.
                var skip = IsExifHeader(Block(stream, at + 8, 6)) ? 6 : 0;
                return FromTiff(new Window(stream, at + 8 + skip, length - skip));
            }

            at += 8L + length + (length & 1);
        }

        return null;
    }

    /// <summary>
    /// HEIC and AVIF: a box called "meta" lists the items in the file, "iinf" says which
    /// one is the Exif, and "iloc" says where that one is.
    /// </summary>
    private static DateTime? FromHeif(Stream stream)
    {
        if (Box(stream, 0, stream.Length, "meta") is not { } meta || meta.Length is < 4 or > LargestBlock) return null;

        // The first four bytes are a version, then more boxes.
        var body = Block(stream, meta.Start + 4, (int)meta.Length - 4);
        using var inside = new MemoryStream(body);
        if (Box(inside, 0, body.Length, "iinf") is not { } infos || Box(inside, 0, body.Length, "iloc") is not { } places) return null;

        var item = ExifItem(inside, infos);
        if (item is null || Place(body.AsSpan((int)places.Start, (int)places.Length), item.Value) is not { } place) return null;

        // Four bytes say how far past them the TIFF header is.
        if (Block(stream, place.Start, 4) is not { Length: 4 } skip) return null;
        var past = 4L + BinaryPrimitives.ReadUInt32BigEndian(skip);
        return past >= place.Length ? null : FromTiff(new Window(stream, place.Start + past, place.Length - past));
    }

    private static (long Start, long Length)? Box(Stream stream, long at, long end, string wanted)
    {
        while (at + 8 <= end && Block(stream, at, 16) is { Length: >= 8 } head)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(head), header = 8;
            if (length == 1 && head.Length == 16)
            {
                var wide = BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8));
                if (wide > (ulong)end) return null;
                (length, header) = ((long)wide, 16);
            }
            else if (length == 0)
            {
                length = end - at;
            }

            if (length < header || at + length > end) return null;
            if (Text(head, 4) == wanted) return (at + header, length - header);
            at += length;
        }

        return null;
    }

    private static uint? ExifItem(Stream meta, (long Start, long Length) infos)
    {
        var head = Block(meta, infos.Start, 4);
        if (head.Length < 4) return null;

        long at = infos.Start + 4 + (head[0] == 0 ? 2 : 4), end = infos.Start + infos.Length;
        while (Box(meta, at, end, "infe") is { } entry)
        {
            // Version 2 has a two-byte item number, version 3 a four-byte one.
            var info = Block(meta, entry.Start, 14);
            if (info.Length >= 12 && info[0] == 2 && Text(info, 8) == "Exif") return BinaryPrimitives.ReadUInt16BigEndian(info.AsSpan(4));
            if (info.Length >= 14 && info[0] == 3 && Text(info, 10) == "Exif") return BinaryPrimitives.ReadUInt32BigEndian(info.AsSpan(4));
            at = entry.Start + entry.Length;
        }

        return null;
    }

    private static (long Start, long Length)? Place(ReadOnlySpan<byte> iloc, uint wanted)
    {
        var reader = new Reader(iloc);
        var version = reader.Take(1);
        reader.Take(3);
        var sizes = reader.Take(2);
        int offsetSize = (int)(sizes >> 12) & 15, lengthSize = (int)(sizes >> 8) & 15, baseSize = (int)(sizes >> 4) & 15;
        var indexSize = version is 1 or 2 ? (int)sizes & 15 : 0;
        var count = reader.Take(version < 2 ? 2 : 4);

        for (ulong i = 0; i < count && !reader.Failed; i++)
        {
            var id = reader.Take(version < 2 ? 2 : 4);
            var method = version is 1 or 2 ? reader.Take(2) & 15 : 0;
            reader.Take(2);
            var start = reader.Take(baseSize);
            var extents = reader.Take(2);

            for (ulong e = 0; e < extents && !reader.Failed; e++)
            {
                reader.Take(indexSize);
                var offset = reader.Take(offsetSize);
                var length = reader.Take(lengthSize);

                // Only the simple shape: counted from the start of the file, in one piece.
                if (id != wanted) continue;
                if (reader.Failed || method != 0 || extents != 1 || start > long.MaxValue / 4 || offset > long.MaxValue / 4 || length > int.MaxValue)
                    return null;
                return ((long)(start + offset), (long)length);
            }
        }

        return null;
    }

    // ---- the TIFF block they all hold --------------------------------------

    private static DateTime? FromTiff(Window tiff)
    {
        var head = tiff.Read(0, 8);
        if (head.Length < 8 || !IsTiff(head)) return null;

        var little = head[0] == (byte)'I';
        if (Entry(tiff, Number(head.AsSpan(4), little), TagExif, little) is not { } exif) return null;

        var directory = Number(exif.AsSpan(8), little);
        return Date(tiff, Entry(tiff, directory, TagTaken, little), little)
            ?? Date(tiff, Entry(tiff, directory, TagDigitised, little), little);
    }

    private static byte[]? Entry(Window tiff, uint directory, ushort wanted, bool little)
    {
        var count = tiff.Read(directory, 2);
        if (count.Length < 2) return null;

        var entries = tiff.Read(directory + 2L, 12 * Short(count, little));
        for (var at = 0; at + 12 <= entries.Length; at += 12)
        {
            if (Short(entries.AsSpan(at), little) == wanted) return entries[at..(at + 12)];
        }

        return null;
    }

    private static DateTime? Date(Window tiff, byte[]? entry, bool little)
    {
        // Text, nineteen characters and usually an end mark, so never small enough to sit in the entry.
        if (entry is null || Short(entry.AsSpan(2), little) != 2 || Number(entry.AsSpan(4), little) < 19) return null;

        var text = Encoding.ASCII.GetString(tiff.Read(Number(entry.AsSpan(8), little), 19));
        return DateTime.TryParseExact(text, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var taken)
            && taken.Year > 1
            ? taken : null;
    }

    private static bool IsTiff(ReadOnlySpan<byte> head) =>
        head[..4].SequenceEqual<byte>([(byte)'I', (byte)'I', 42, 0]) || head[..4].SequenceEqual<byte>([(byte)'M', (byte)'M', 0, 42]);

    private static bool IsExifHeader(ReadOnlySpan<byte> name) => name.SequenceEqual("Exif\0\0"u8);

    private static string Text(byte[] bytes, int at) => Encoding.Latin1.GetString(bytes, at, 4);

    private static ushort Short(ReadOnlySpan<byte> bytes, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private static uint Number(ReadOnlySpan<byte> bytes, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);

    /// <summary>As much of what was asked for as the file has.</summary>
    private static byte[] Block(Stream stream, long at, int length)
    {
        if (at < 0 || at >= stream.Length || length <= 0) return [];

        var bytes = new byte[Math.Min(Math.Min(length, LargestBlock), stream.Length - at)];
        stream.Position = at;
        return bytes[..stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)];
    }

    /// <summary>One stretch of the file, which nothing inside it can point out of.</summary>
    private readonly record struct Window(Stream Stream, long Start, long Length)
    {
        internal byte[] Read(long at, int length) =>
            at < 0 || at >= Length ? [] : Block(Stream, Start + at, (int)Math.Min(length, Length - at));
    }

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> _left = bytes;

        internal bool Failed { get; private set; }

        internal ulong Take(int size)
        {
            if (size > 8 || size > _left.Length) Failed = true;
            if (Failed) return 0;

            ulong value = 0;
            foreach (var b in _left[..size]) value = (value << 8) | b;
            _left = _left[size..];
            return value;
        }
    }
}
