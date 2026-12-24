// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;

namespace Islet.Modules.Preview;

/// <summary>
/// The list of names at the end of a zip file. Nothing is unpacked.
///
/// .NET can read this too, but reads all of it before it says anything. A zip of a hundred
/// kilobytes can hold a million names and a damaged one can claim to, so this reads as many as
/// are shown and stops.
/// </summary>
internal static class ZipList
{
    private const uint Entry = 0x02014b50, End = 0x06054b50, End64 = 0x06064b50, Locator64 = 0x07064b50;

    internal sealed record Item(string Name, long Size, DateTime? Changed, bool IsFolder, bool IsLocked);

    internal static Content Load(Facts facts, CancellationToken stop)
    {
        using var stream = new LetGoStream(facts.Path, stop);
        var (items, count) = Read(stream, Loader.MostRows, stop);

        var files = items.Where(static i => !i.IsFolder).ToList();
        var all = count <= items.Count;
        var unpacked = files.Sum(static i => (decimal)i.Size);

        return new TableContent(
            [Tr("Name"), Tr("Size"), Tr("Changed", "a column of dates")],
            [.. items.Select(static i => new[] { i.Name, i.IsFolder ? "" : Say.Size(i.Size), i.Changed is { } at ? Say.When(at) : "" })],
            [Math.Min(70, items.Select(static i => i.Name.Length).DefaultIfEmpty(10).Max()), 10, 22],
            [false, true, false])
        {
            About = all
                ? Tr($"{Say.Files(files.Count)} inside, {Say.Size((long)Math.Min(unpacked, long.MaxValue))} when unpacked")
                : Tr($"{count:N0} files and folders inside"),
            Note = !all ? Tr($"Only the first {items.Count:N0} are listed.")
                : items.Exists(static i => i.IsLocked) ? Tr("What is in it is locked with a password. The names are not.")
                : "",
        };
    }

    /// <summary>The first names, and how many there are supposed to be.</summary>
    internal static (List<Item> Items, long Count) Read(Stream stream, int most, CancellationToken stop)
    {
        var (at, count) = FindList(stream);
        var items = new List<Item>();
        var head = new byte[46];
        stream.Position = at;

        for (long i = 0; i < count && items.Count < most; i++)
        {
            stop.ThrowIfCancellationRequested();
            if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length || U32(head, 0) != Entry) break;

            int flags = U16(head, 8), nameLength = U16(head, 28), extraLength = U16(head, 30), commentLength = U16(head, 32);
            var tail = new byte[nameLength + extraLength];
            if (stream.ReadAtLeast(tail, tail.Length, throwOnEndOfStream: false) < tail.Length) break;
            stream.Seek(commentLength, SeekOrigin.Current);

            // Bit 11 says the name is UTF-8. Without it, it is what MS-DOS used.
            var name = ((flags & 0x800) != 0 ? Encoding.UTF8 : TextFile.Dos).GetString(tail, 0, nameLength).Replace('\\', '/');
            long size = U32(head, 24);
            if (size == uint.MaxValue) size = BigSize(tail.AsSpan(nameLength)) ?? size;

            items.Add(new Item(Clean(name), Math.Max(0, size), When(U16(head, 14), U16(head, 12)), name.EndsWith('/'), (flags & 1) != 0));
        }

        if (items.Count == 0 && count > 0) throw new InvalidDataException();
        return (items, Math.Max(count, items.Count));
    }

    /// <summary>A name with a line break or a character that turns the text round could look like another name.</summary>
    internal static string Clean(string name) =>
        string.Concat(name.Select(static c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? '\uFFFD' : c));

    /// <summary>The end of the file says where the list begins. There can be a comment of up to 64 KB after it.</summary>
    private static (long At, long Count) FindList(Stream stream)
    {
        var length = (int)Math.Min(stream.Length, 22 + ushort.MaxValue + 20);
        var tail = new byte[length];
        stream.Position = stream.Length - length;
        stream.ReadExactly(tail);

        for (var i = length - 22; i >= 0; i--)
        {
            if (U32(tail, i) != End) continue;

            long count = U16(tail, i + 10), at = U32(tail, i + 16);
            if ((count == ushort.MaxValue || at == uint.MaxValue) && i >= 20 && U32(tail, i - 20) == Locator64)
            {
                var big = new byte[56];
                stream.Position = Math.Clamp((long)U64(tail, i - 12), 0, stream.Length);
                stream.ReadExactly(big);
                if (U32(big, 0) == End64) (count, at) = ((long)U64(big, 32), (long)U64(big, 48));
            }

            if (at < 0 || count < 0 || at > stream.Length) throw new InvalidDataException();
            return (at, count);
        }

        throw new InvalidDataException();
    }

    private static long? BigSize(ReadOnlySpan<byte> extra)
    {
        while (extra.Length >= 4)
        {
            int id = BinaryPrimitives.ReadUInt16LittleEndian(extra), size = BinaryPrimitives.ReadUInt16LittleEndian(extra[2..]);
            extra = extra[4..];
            if (size > extra.Length) return null;
            if (id == 1 && size >= 8) return BinaryPrimitives.ReadInt64LittleEndian(extra);
            extra = extra[size..];
        }

        return null;
    }

    private static DateTime? When(int date, int time)
    {
        int year = 1980 + (date >> 9), month = (date >> 5) & 15, day = date & 31, hour = time >> 11, minute = (time >> 5) & 63;
        return month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) && hour < 24 && minute < 60
            ? new DateTime(year, month, day, hour, minute, 0)
            : null;
    }

    private static int U16(byte[] from, int at) => BinaryPrimitives.ReadUInt16LittleEndian(from.AsSpan(at));

    private static uint U32(byte[] from, int at) => BinaryPrimitives.ReadUInt32LittleEndian(from.AsSpan(at));

    private static ulong U64(byte[] from, int at) => BinaryPrimitives.ReadUInt64LittleEndian(from.AsSpan(at));
}
