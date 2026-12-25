// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.Text;

namespace Islet.Modules.Convert;

/// <param name="Tag">The number that says what it is. 0 for none.</param>
/// <param name="Type">2 is text, 3 and 4 are whole numbers, 5 and 10 are fractions.</param>
/// <param name="Where">Where the value is, or the entry itself when it fits in there.</param>
internal readonly record struct TiffEntry(ushort Tag, ushort Type, long Count, long Where);

/// <summary>
/// Lists of numbered values, which is how a TIFF file and the notes of every camera are written.
/// The offsets come from the file and are only ever used to read, through a check of the length.
/// </summary>
internal sealed class TiffReader
{
    /// <summary>More entries or longer text than this is a broken file and not a talkative camera.</summary>
    private const int MostEntries = 1000, LongestValue = 1 << 20;

    private readonly Stream _file;

    internal TiffReader(Stream file)
    {
        _file = file;
        var head = PictureParts.Take(file, 0, 8);
        if (head.Length < 8) return;

        IsBigEndian = head[0] == 'M';
        IsTiff = head[0] == head[1] && head[0] is (byte)'I' or (byte)'M' && Short(head, 2) == 42;
        First = Long(head, 4);
    }

    internal bool IsTiff { get; }

    internal bool IsBigEndian { get; }

    internal long First { get; }

    internal IEnumerable<TiffEntry> Entries(long at)
    {
        if (at <= 0 || PictureParts.Take(_file, at, 2) is not { Length: 2 } many) yield break;

        var count = Math.Min(MostEntries, (int)Short(many, 0));
        var bytes = PictureParts.Take(_file, at + 2, count * 12);
        for (var i = 0; (i + 1) * 12 <= bytes.Length; i++)
        {
            var (type, number) = (Short(bytes, (i * 12) + 2), Long(bytes, (i * 12) + 4));
            var where = number * Size(type) <= 4 ? at + 2 + (i * 12) + 8 : Long(bytes, (i * 12) + 8);
            yield return new TiffEntry(Short(bytes, i * 12), type, number, where);
        }
    }

    /// <summary>Where the list after this one is, or 0.</summary>
    internal long NextAfter(long at) => PictureParts.Take(_file, PlaceOfNext(at), 4) is { Length: 4 } next ? Long(next, 0) : 0;

    /// <summary>Where that is written, or less than nothing.</summary>
    internal long PlaceOfNext(long at) =>
        at > 0 && PictureParts.Take(_file, at, 2) is { Length: 2 } many ? at + 2 + (Short(many, 0) * 12) : -1;

    internal byte[] Bytes(TiffEntry entry) => PictureParts.Take(_file, entry.Where, (int)Math.Min(LongestValue, entry.Count * Size(entry.Type)));

    internal string Text(TiffEntry entry)
    {
        var bytes = Bytes(entry);
        var end = Array.IndexOf(bytes, (byte)0);
        return Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end);
    }

    internal long Number(TiffEntry entry)
    {
        var bytes = Bytes(entry with { Count = 1 });
        return entry.Type switch
        {
            3 when bytes.Length >= 2 => Short(bytes, 0),
            4 or 13 when bytes.Length >= 4 => Long(bytes, 0),
            1 when bytes.Length >= 1 => bytes[0],
            _ => 0,
        };
    }

    internal double Fraction(TiffEntry entry, int which)
    {
        if (entry.Type is not (5 or 10)) return double.NaN;
        var bytes = PictureParts.Take(_file, entry.Where + (which * 8L), 8);
        return bytes.Length < 8 ? double.NaN : (double)Long(bytes, 0) / Long(bytes, 4);
    }

    private static int Size(ushort type) => type switch { 3 or 8 => 2, 4 or 9 or 11 or 13 => 4, 5 or 10 or 12 => 8, _ => 1 };

    private ushort Short(byte[] bytes, int at) =>
        IsBigEndian ? BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at)) : BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));

    private uint Long(byte[] bytes, int at) =>
        IsBigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at)) : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
}
