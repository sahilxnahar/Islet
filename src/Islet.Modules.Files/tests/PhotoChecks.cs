// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Islet.Modules.Files.Tests.Checks;

namespace Islet.Modules.Files.Tests;

/// <summary>
/// Dates out of photos. The JPEG and TIFF are written by Windows' own encoder, so they do
/// not share a mistake with the reader; the others are put together here byte by byte.
/// </summary>
internal static class PhotoChecks
{
    private static readonly DateTime Taken = new(2019, 7, 4, 23, 58, 1);

    internal static void Run()
    {
        Section("The date a photo was taken");
        Eq("JPEG from Windows' encoder", Taken, Read(FromWindows(new JpegBitmapEncoder(), "jpg", "/app1/ifd/exif/{ushort=36867}")));
        Eq("TIFF from Windows' encoder", Taken, Read(FromWindows(new TiffBitmapEncoder(), "tiff", "/ifd/exif/{ushort=36867}")));
        Eq("a JPEG without one", null, Read(FromWindows(new JpegBitmapEncoder(), "jpg", null)));

        foreach (var little in new[] { true, false })
        {
            var tiff = Tiff(little);
            var order = little ? "little" : "big";
            Eq($"bare, {order}-endian", Taken, Read(tiff));
            Eq($"PNG, {order}-endian", Taken, Read(Png(tiff)));
            Eq($"WebP, {order}-endian", Taken, Read(WebP(tiff)));
            Eq($"WebP with the JPEG header, {order}-endian", Taken, Read(WebP([.. "Exif\0\0"u8, .. tiff])));
            Eq($"HEIC, {order}-endian", Taken, Read(Heic(tiff)));
        }

        Section("Damaged photos");
        var samples = new[] { Tiff(true), Tiff(false), Png(Tiff(true)), WebP(Tiff(true)), Heic(Tiff(false)),
            FromWindows(new JpegBitmapEncoder(), "jpg", "/app1/ifd/exif/{ushort=36867}") };
        var tries = 0;
        var random = new Random(1);
        string? threw = null;
        foreach (var sample in samples)
        {
            for (var cut = 0; cut < sample.Length; cut += Math.Max(1, sample.Length / 200)) Try(sample[..cut]);
            for (var i = 0; i < 3000; i++)
            {
                var broken = (byte[])sample.Clone();
                for (var j = random.Next(1, 6); j > 0; j--) broken[random.Next(broken.Length)] = (byte)random.Next(256);
                Try(broken);
            }
        }

        void Try(byte[] bytes)
        {
            tries++;
            try { Read(bytes); }
            catch (Exception ex) { threw ??= $"{ex.GetType().Name}: {ex.Message}"; }
        }

        Ok($"{tries:n0} cut short or with bytes changed, none of them threw", threw is null, threw);
        Eq("0000:00:00 is not a date", null, Read(Tiff(true, "0000:00:00 00:00:00")));
        Eq("an empty file", null, Read([]));
    }

    private static DateTime? Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return PhotoDate.Read(stream);
    }

    private static byte[] FromWindows(BitmapEncoder encoder, string kind, string? query)
    {
        var picture = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgr24, null, new byte[8 * 8 * 3], 24);
        var metadata = new BitmapMetadata(kind);
        if (query is not null) metadata.SetQuery(query, Taken.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
        encoder.Frames.Add(BitmapFrame.Create(picture, null, query is null ? null : metadata, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>A header, one directory pointing at the Exif one, and that one pointing at the text.</summary>
    private static byte[] Tiff(bool little, string text = "2019:07:04 23:58:01")
    {
        var bytes = new List<byte>(little ? "II"u8.ToArray() : "MM"u8.ToArray());
        void Short(ushort value) { var b = new byte[2]; if (little) BinaryPrimitives.WriteUInt16LittleEndian(b, value); else BinaryPrimitives.WriteUInt16BigEndian(b, value); bytes.AddRange(b); }
        void Long(uint value) { var b = new byte[4]; if (little) BinaryPrimitives.WriteUInt32LittleEndian(b, value); else BinaryPrimitives.WriteUInt32BigEndian(b, value); bytes.AddRange(b); }

        Short(42); Long(8);
        Short(1); Short(0x8769); Short(4); Long(1); Long(26); Long(0);
        Short(1); Short(0x9003); Short(2); Long(20); Long(44); Long(0);
        bytes.AddRange(Encoding.ASCII.GetBytes(text + "\0"));
        return [.. bytes];
    }

    private static byte[] Big(uint value) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, value); return b; }

    private static byte[] Little(uint value) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, value); return b; }

    private static byte[] Png(byte[] tiff)
    {
        static byte[] Chunk(string kind, byte[] data) => [.. Big((uint)data.Length), .. Encoding.ASCII.GetBytes(kind), .. data, 0, 0, 0, 0];
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Chunk("IHDR", new byte[13]), .. Chunk("eXIf", tiff), .. Chunk("IEND", [])];
    }

    private static byte[] WebP(byte[] exif)
    {
        static byte[] Chunk(string kind, byte[] data) => [.. Encoding.ASCII.GetBytes(kind), .. Little((uint)data.Length), .. data, .. new byte[data.Length & 1]];
        byte[] body = [.. "WEBP"u8, .. Chunk("VP8X", new byte[10]), .. Chunk("ODD ", new byte[3]), .. Chunk("EXIF", exif)];
        return [.. "RIFF"u8, .. Little((uint)body.Length), .. body];
    }

    private static byte[] Box(string kind, byte[] data) => [.. Big((uint)data.Length + 8), .. Encoding.ASCII.GetBytes(kind), .. data];

    /// <summary>The shape an iPhone writes: a picture item, an Exif item, and where each is.</summary>
    private static byte[] Heic(byte[] tiff)
    {
        byte[] Item(byte id, string kind) => Box("infe", [2, 0, 0, 0, 0, id, 0, 0, .. Encoding.ASCII.GetBytes(kind), 0]);
        byte[] exif = [0, 0, 0, 6, .. "Exif\0\0"u8, .. tiff];
        var type = Box("ftyp", [.. "heic"u8, 0, 0, 0, 0, .. "mif1heic"u8]);

        byte[] Meta(uint at) => Box("meta", [0, 0, 0, 0,
            .. Box("hdlr", new byte[24]),
            .. Box("iinf", [0, 0, 0, 0, 0, 2, .. Item(1, "hvc1"), .. Item(2, "Exif")]),
            .. Box("iloc", [1, 0, 0, 0, 0x44, 0x00, 0, 2,
                0, 1, 0, 0, 0, 0, 0, 1, .. Big(9999), .. Big(10),
                0, 2, 0, 0, 0, 0, 0, 1, .. Big(at), .. Big((uint)exif.Length)])]);

        var start = (uint)(type.Length + Meta(0).Length + 8);
        return [.. type, .. Meta(start), .. Box("mdat", exif)];
    }
}
