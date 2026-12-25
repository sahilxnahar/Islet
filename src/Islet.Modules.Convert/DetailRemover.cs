// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.IO.Compression;

namespace Islet.Modules.Convert;

/// <summary>
/// A copy of a picture file without the private parts, and with every dot as it was: the picture
/// is not decoded and saved again, which would cost a little of it each time.
///
/// What stays is a list of what is known to be needed. Anything nobody here has heard of goes,
/// because the next phone will invent a new place to write down where it was.
/// </summary>
internal static class DetailRemover
{
    /// <summary>Whether the file is of a kind whose parts can be told apart, and goes on to its end.</summary>
    internal static bool Can(PictureParts parts) =>
        parts is { IsWhole: true, Kind: FileKind.Jpeg or FileKind.Png or FileKind.WebP or FileKind.Gif };

    /// <param name="from">The original, which is only read.</param>
    /// <param name="to">The copy.</param>
    /// <param name="parts">What the original is made of.</param>
    /// <param name="details">What it says: which way up it belongs has to be said again.</param>
    /// <param name="keepProfile">False for a PDF, which keeps the profile beside the picture.</param>
    internal static void Copy(Stream from, Stream to, PictureParts parts, PictureDetails details, bool keepProfile = true)
    {
        var notes = Notes(details.Orientation, details.IsAdobeRgbByNote);
        var isWebP = parts.Kind == FileKind.WebP;
        var written = 0L;
        var start = to.Position;

        for (var i = 0; i < parts.Parts.Count; i++)
        {
            var part = parts.Parts[i];

            if (part.Kind == PartKind.Picture || (part.Kind == PartKind.Profile && keepProfile))
            {
                if (part.Instead is { } instead)
                {
                    if (isWebP && notes is not null) instead[8] |= 0x08;
                    to.Write(instead);
                    written += instead.Length;
                }
                else
                {
                    CopyPart(from, to, part);
                    written += part.Length;
                }
            }

            // Right after the first part of a JPEG or a PNG, where everybody looks for it.
            var isPlace = parts.Kind switch
            {
                FileKind.Jpeg => i == (parts.Parts.Count > 1 && IsJfif(from, parts.Parts[1]) ? 1 : 0),
                FileKind.Png => i == 1,
                _ => false,
            };
            if (notes is not null && isPlace) written += Write(to, parts.Kind, notes);
        }

        if (!isWebP) return;

        // Only the longer kind of WebP has a place for notes, and only that kind had them.
        if (notes is not null && parts.Parts.Any(static p => p.Name == "VP8X")) written += Write(to, FileKind.WebP, notes);

        // The frame says how long the whole is.
        var length = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(length, (uint)(written - 8));
        var end = to.Position;
        to.Position = start + 4;
        to.Write(length);
        to.Position = end;
    }

    private static bool IsJfif(Stream from, Part part) => PictureParts.Take(from, part.Start, 2) is [0xFF, 0xE0];

    private static void CopyPart(Stream from, Stream to, Part part)
    {
        from.Position = part.Start;
        var buffer = new byte[(int)Math.Min(1 << 16, part.Length)];
        for (var left = part.Length; left > 0;)
        {
            var read = from.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (read == 0) throw new EndOfStreamException();
            to.Write(buffer, 0, read);
            left -= read;
        }
    }

    /// <summary>
    /// The camera's notes with nothing in them but which way up the picture belongs and, for a
    /// camera set to Adobe RGB, what the colours are. Null when neither needs saying.
    /// </summary>
    internal static byte[]? Notes(int orientation, bool isAdobeRgb)
    {
        if (orientation is < 2 or > 8 && !isAdobeRgb) return null;

        var bytes = new List<byte>();
        void Short(int value) => bytes.AddRange([(byte)(value >> 8), (byte)value]);
        void Long(int value) => bytes.AddRange([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);
        void Entry(int tag, int type, int count, Action value)
        {
            Short(tag);
            Short(type);
            Long(count);
            value();
        }

        bytes.AddRange("MM\0*"u8);
        Long(8);

        var hasTurn = orientation is >= 2 and <= 8;
        Short((hasTurn ? 1 : 0) + (isAdobeRgb ? 1 : 0));
        if (hasTurn) Entry(0x0112, 3, 1, () => { Short(orientation); Short(0); });
        if (isAdobeRgb)
        {
            var next = bytes.Count + 12 + 4;
            Entry(0x8769, 4, 1, () => Long(next));
            Long(0);

            // "Not sRGB", and in a list of its own the three letters that mean Adobe RGB.
            Short(2);
            Entry(0xA001, 3, 1, () => { Short(0xFFFF); Short(0); });
            var last = bytes.Count + 12 + 4;
            Entry(0xA005, 4, 1, () => Long(last));
            Long(0);
            Short(1);
            Entry(0x0001, 2, 4, () => bytes.AddRange("R03\0"u8));
        }

        Long(0);
        return [.. bytes];
    }

    private static long Write(Stream to, FileKind kind, byte[] notes)
    {
        var bytes = new List<byte>();
        var size = new byte[4];
        switch (kind)
        {
            case FileKind.Jpeg:
                BinaryPrimitives.WriteUInt16BigEndian(size, (ushort)(notes.Length + 8));
                bytes.AddRange([0xFF, 0xE1, size[0], size[1]]);
                bytes.AddRange("Exif\0\0"u8);
                bytes.AddRange(notes);
                break;
            case FileKind.Png:
                bytes.AddRange(PngPiece("eXIf"u8, notes));
                break;
            case FileKind.WebP:
                BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)notes.Length);
                bytes.AddRange("EXIF"u8);
                bytes.AddRange(size);
                bytes.AddRange(notes);
                if ((notes.Length & 1) == 1) bytes.Add(0);
                break;
            default: return 0;
        }

        to.Write([.. bytes]);
        return bytes.Count;
    }

    private static byte[] PngPiece(ReadOnlySpan<byte> name, ReadOnlySpan<byte> body)
    {
        var piece = new byte[body.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(piece, body.Length);
        name.CopyTo(piece.AsSpan(4));
        body.CopyTo(piece.AsSpan(8));
        BinaryPrimitives.WriteUInt32BigEndian(piece.AsSpan(body.Length + 8), CheckSum(piece[4..^4]));
        return piece;
    }

    /// <summary>A PNG of one dot with a colour profile in it.</summary>
    internal static byte[] OneDot(byte[] profile)
    {
        static byte[] Squeezed(byte[] bytes)
        {
            using var to = new MemoryStream();
            using (var squeeze = new ZLibStream(to, CompressionLevel.Fastest, leaveOpen: true)) squeeze.Write(bytes);
            return to.ToArray();
        }

        return
        [
            0x89, .. "PNG\r\n"u8, 0x1A, (byte)'\n',
            .. PngPiece("IHDR"u8, [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]),
            .. PngPiece("iCCP"u8, [(byte)'a', 0, 0, .. Squeezed(profile)]),
            .. PngPiece("IDAT"u8, Squeezed([0, 0, 0, 0])),
            .. PngPiece("IEND"u8, []),
        ];
    }

    /// <summary>The one PNG and zip use. .NET has it, in a package this does not justify adding.</summary>
    private static uint CheckSum(byte[] bytes)
    {
        var sum = 0xFFFFFFFFu;
        foreach (var one in bytes)
        {
            sum ^= one;
            for (var i = 0; i < 8; i++) sum = (sum >> 1) ^ (0xEDB88320u & (uint)-(int)(sum & 1));
        }

        return ~sum;
    }
}
