// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Numerics;
using System.Text;

namespace Islet.Modules.Capture.Qr;

/// <summary>From a square of dark and light modules to the text in it.</summary>
internal static class QrMatrix
{
    /// <summary>Row, then column; dark is true. Null if it is not a readable code.</summary>
    internal static string? Read(bool[,] dark)
    {
        var size = dark.GetLength(0);
        if (size != dark.GetLength(1) || size < 21 || size > 177 || (size - 17) % 4 != 0) return null;

        return ReadUpright(dark) ?? ReadUpright(Flipped(dark));
    }

    private static string? ReadUpright(bool[,] dark)
    {
        if (ReadFormat(dark) is not { } format) return null;

        var version = (dark.GetLength(0) - 17) / 4;
        var bytes = ReadBytes(dark, version, format.Mask);
        var message = Unpack(bytes, version, format.Level);
        return message is null ? null : ReadMessage(message, version);
    }

    /// <summary>The level (0 to 3 for L, M, Q, H) and the mask. Written twice, and each copy mends itself.</summary>
    private static (int Level, int Mask)? ReadFormat(bool[,] dark)
    {
        var size = dark.GetLength(0);
        int one = 0, two = 0;

        // From the last bit to the first. Around the top left square, stepping over the dotted line.
        for (var i = 0; i < 15; i++)
        {
            var (row, column) = i switch
            {
                < 6 => (i, 8),
                6 => (7, 8),
                7 => (8, 8),
                8 => (8, 7),
                _ => (8, 14 - i),
            };
            if (dark[row, column]) one |= 1 << i;

            (row, column) = i < 8 ? (8, size - 1 - i) : (size - 15 + i, 8);
            if (dark[row, column]) two |= 1 << i;
        }

        var best = 4;
        var found = 0;

        for (var data = 0; data < 32; data++)
        {
            var code = FormatBits(data);
            var off = Math.Min(BitOperations.PopCount((uint)(code ^ one)), BitOperations.PopCount((uint)(code ^ two)));
            if (off >= best) continue;
            best = off;
            found = data;
        }

        if (best > 3) return null;

        // The standard numbers the levels M, L, H, Q.
        return ((found >> 3) switch { 0 => 1, 1 => 0, 2 => 3, _ => 2 }, found & 7);
    }

    internal static int FormatBits(int data)
    {
        var rest = data;
        for (var i = 0; i < 10; i++) rest = (rest << 1) ^ ((rest >> 9) * 0x537);
        return ((data << 10) | rest) ^ 0x5412;
    }

    /// <summary>Two columns at a time from the right, up and then down, stepping over the pattern.</summary>
    private static byte[] ReadBytes(bool[,] dark, int version, int mask)
    {
        var size = dark.GetLength(0);
        var reserved = QrLayout.Reserved(version);
        var bytes = new List<byte>(size * size / 8);
        int current = 0, count = 0;
        var up = true;

        for (var right = size - 1; right > 0; right -= 2)
        {
            if (right == 6) right--;

            for (var step = 0; step < size; step++)
            {
                var row = up ? size - 1 - step : step;

                for (var column = right; column > right - 2; column--)
                {
                    if (reserved[row, column]) continue;

                    current = (current << 1) | (dark[row, column] != QrLayout.IsMasked(mask, row, column) ? 1 : 0);
                    if (++count < 8) continue;

                    bytes.Add((byte)current);
                    current = count = 0;
                }
            }

            up = !up;
        }

        return [.. bytes];
    }

    /// <summary>Puts the blocks back together, which were dealt out like cards, and mends each.</summary>
    private static byte[]? Unpack(byte[] bytes, int version, int level)
    {
        var count = QrLayout.BlockCount(level, version);
        var correction = QrLayout.CorrectionBytes(level, version);
        var shortBlocks = count - (bytes.Length % count);
        var shortData = (bytes.Length / count) - correction;

        var blocks = new byte[count][];
        for (var i = 0; i < count; i++) blocks[i] = new byte[shortData + correction + (i < shortBlocks ? 0 : 1)];

        var at = 0;
        for (var i = 0; i <= shortData; i++)
        {
            for (var b = 0; b < count; b++)
            {
                if (i < blocks[b].Length - correction) blocks[b][i] = bytes[at++];
            }
        }

        for (var i = 0; i < correction; i++)
        {
            foreach (var block in blocks) block[block.Length - correction + i] = bytes[at++];
        }

        var message = new List<byte>(bytes.Length);
        foreach (var block in blocks)
        {
            if (!ReedSolomon.Correct(block, correction)) return null;
            message.AddRange(block.AsSpan(0, block.Length - correction));
        }

        return [.. message];
    }

    private const string Alphanumeric = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    private static string? ReadMessage(byte[] message, int version)
    {
        var bits = new BitReader(message);
        var text = new StringBuilder();
        var pending = new List<byte>();
        var encoding = 0;

        // How many digits the length takes, by the size of the code.
        var band = version < 10 ? 0 : version < 27 ? 1 : 2;

        while (bits.Left >= 4)
        {
            var mode = bits.Take(4);
            if (mode == 0) break;

            if (mode != 4) Flush();

            switch (mode)
            {
                case 1:
                    if (!ReadDigits(bits, (int[])[10, 12, 14], band, text)) return null;
                    break;

                case 2:
                {
                    var length = bits.Take(band == 0 ? 9 : band == 1 ? 11 : 13);
                    if (length < 0) return null;

                    for (; length >= 2; length -= 2)
                    {
                        var pair = bits.Take(11);
                        if (pair is < 0 or >= 45 * 45) return null;
                        text.Append(Alphanumeric[pair / 45]).Append(Alphanumeric[pair % 45]);
                    }

                    if (length == 1)
                    {
                        var one = bits.Take(6);
                        if (one is < 0 or >= 45) return null;
                        text.Append(Alphanumeric[one]);
                    }

                    break;
                }

                case 4:
                {
                    var length = bits.Take(band == 0 ? 8 : 16);
                    if (length < 0 || bits.Left < length * 8) return null;
                    for (var i = 0; i < length; i++) pending.Add((byte)bits.Take(8));
                    break;
                }

                case 7:
                {
                    var first = bits.Take(8);
                    if (first < 0) return null;
                    encoding = first < 128 ? first : first < 192 ? ((first & 63) << 8) | bits.Take(8) : ((first & 31) << 16) | bits.Take(16);
                    break;
                }

                case 8:
                {
                    var length = bits.Take(8 + (band * 2));
                    if (length < 0 || bits.Left < length * 13) return null;

                    var kanji = new byte[length * 2];
                    for (var i = 0; i < length; i++)
                    {
                        var value = bits.Take(13);
                        var both = ((value / 0xC0) << 8) | (value % 0xC0);
                        both += both < 0x1F00 ? 0x8140 : 0xC140;
                        kanji[i * 2] = (byte)(both >> 8);
                        kanji[(i * 2) + 1] = (byte)both;
                    }

                    text.Append(ShiftJis().GetString(kanji));
                    break;
                }

                // One code of several: this part of the text is still worth having.
                case 3:
                    if (bits.Take(16) < 0) return null;
                    break;

                case 5:
                    break;

                case 9:
                    if (bits.Take(8) < 0) return null;
                    break;

                default:
                    return null;
            }
        }

        Flush();
        return text.ToString();

        // Kept until the run of bytes is over: a long text may be in two pieces, and the
        // cut can fall in the middle of a letter.
        void Flush()
        {
            if (pending.Count == 0) return;
            text.Append(Decode([.. pending], encoding));
            pending.Clear();
        }
    }

    private static bool ReadDigits(BitReader bits, int[] lengths, int band, StringBuilder text)
    {
        var length = bits.Take(lengths[band]);
        if (length < 0) return false;

        while (length > 0)
        {
            var digits = Math.Min(3, length);
            var value = bits.Take((digits * 3) + 1);
            if (value < 0 || value >= (digits == 3 ? 1000 : digits == 2 ? 100 : 10)) return false;

            text.Append(value.ToString("D" + digits, System.Globalization.CultureInfo.InvariantCulture));
            length -= digits;
        }

        return true;
    }

    /// <summary>
    /// Bytes as text. The standard says Latin-1 when nothing is stated, and nearly every
    /// program writes UTF-8 without stating it, so that is tried first.
    /// </summary>
    private static string Decode(byte[] bytes, int stated)
    {
        if (stated == 20) return ShiftJis().GetString(bytes);

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static Encoding ShiftJis() => CodePagesEncodingProvider.Instance.GetEncoding(932) ?? Encoding.Latin1;

    private static bool[,] Flipped(bool[,] dark)
    {
        var size = dark.GetLength(0);
        var other = new bool[size, size];
        for (var r = 0; r < size; r++)
        {
            for (var c = 0; c < size; c++) other[r, c] = dark[c, r];
        }

        return other;
    }

    private sealed class BitReader(byte[] bytes)
    {
        private int _at;

        internal int Left => (bytes.Length * 8) - _at;

        /// <summary>Minus one when there are not that many left.</summary>
        internal int Take(int count)
        {
            if (Left < count) return -1;

            var value = 0;
            for (; count > 0; count--, _at++) value = (value << 1) | ((bytes[_at >> 3] >> (7 - (_at & 7))) & 1);
            return value;
        }
    }
}
