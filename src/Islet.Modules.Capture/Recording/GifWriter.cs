// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// Writes an animated GIF. Windows' own encoder writes the pictures and has no way to say how
/// long each is shown or that it should go round again.
///
/// A GIF has 256 colours to a picture. Each one here gets its own set, and holds only what
/// is different from the last, so a window where a few words change costs a few words.
/// </summary>
internal sealed class GifWriter : IDisposable
{
    /// <summary>
    /// How far a colour has to move to have changed. A film is never quite still: the same
    /// grey comes out a step lighter or darker from one picture to the next.
    /// </summary>
    internal const int Tolerance = 8;

    private const byte Nothing = 255;
    private const int MostColours = 255;

    private readonly Stream _to;
    private readonly int _width, _height;

    /// <summary>What somebody looking at the GIF sees, before its colours were reduced.</summary>
    private readonly byte[] _shown;
    private Frame? _waiting;

    internal GifWriter(Stream to, int width, int height)
    {
        (_to, _width, _height) = (to, width, height);
        _shown = new byte[width * height * 3];

        _to.Write("GIF89a"u8);
        Number(width);
        Number(height);
        _to.Write([0x70, 0, 0]);

        // For ever. Netscape thought of it, and it has been called that since.
        _to.Write([0x21, 0xFF, 11]);
        _to.Write("NETSCAPE2.0"u8);
        _to.Write([3, 1, 0, 0, 0]);
    }

    /// <summary>Pictures written. Those that were the same as the one before are not among them.</summary>
    internal int Frames { get; private set; }

    /// <param name="hundredths">How long it is shown. Fewer than two, and browsers show it for ten.</param>
    internal void Add(Pixels picture, int hundredths)
    {
        var area = _waiting is null ? new ScreenArea(0, 0, _width, _height) : Changed(picture);
        if (area is not { } part)
        {
            _waiting!.Hundredths += hundredths;
            return;
        }

        Flush();
        _waiting = Reduce(picture, part, whole: Frames == 0);
        _waiting.Hundredths = hundredths;
        Frames++;
    }

    private readonly record struct ScreenArea(int Left, int Top, int Right, int Bottom);

    private sealed record Frame(ScreenArea Area, byte[] Indices, byte[] Colours)
    {
        internal int Hundredths { get; set; }
    }

    private bool IsSame(byte[] data, int at, int shown) =>
        Math.Abs(data[at + 2] - _shown[shown]) <= Tolerance &&
        Math.Abs(data[at + 1] - _shown[shown + 1]) <= Tolerance &&
        Math.Abs(data[at] - _shown[shown + 2]) <= Tolerance;

    private ScreenArea? Changed(Pixels picture)
    {
        var (left, top, right, bottom) = (_width, _height, -1, -1);
        for (var y = 0; y < _height; y++)
        {
            var (at, shown) = (y * picture.Stride, y * _width * 3);
            for (var x = 0; x < _width; x++, at += 4, shown += 3)
            {
                if (IsSame(picture.Data, at, shown)) continue;
                (left, right) = (Math.Min(left, x), Math.Max(right, x));
                (top, bottom) = (Math.Min(top, y), y);
            }
        }

        return right < 0 ? null : new ScreenArea(left, top, right + 1, bottom + 1);
    }

    private Frame Reduce(Pixels picture, ScreenArea area, bool whole)
    {
        var (width, height) = (area.Right - area.Left, area.Bottom - area.Top);
        var bins = new ushort[width * height];
        var used = new Bin[32768];
        const ushort Same = ushort.MaxValue;

        for (var y = 0; y < height; y++)
        {
            var at = ((area.Top + y) * picture.Stride) + (area.Left * 4);
            var shown = (((area.Top + y) * _width) + area.Left) * 3;
            for (var x = 0; x < width; x++, at += 4, shown += 3)
            {
                if (!whole && IsSame(picture.Data, at, shown))
                {
                    bins[(y * width) + x] = Same;
                    continue;
                }

                var (b, g, r) = (picture.Data[at], picture.Data[at + 1], picture.Data[at + 2]);
                (_shown[shown], _shown[shown + 1], _shown[shown + 2]) = (r, g, b);
                var bin = (ushort)(((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3));
                bins[(y * width) + x] = bin;
                used[bin].Count++;
                used[bin].R += r;
                used[bin].G += g;
                used[bin].B += b;
            }
        }

        var (colours, index) = Colours(used);
        var indices = new byte[bins.Length];
        for (var i = 0; i < bins.Length; i++) indices[i] = bins[i] == Same ? Nothing : index[bins[i]];
        return new Frame(area, indices, colours);
    }

    private struct Bin
    {
        public int Count;
        public long R, G, B;
    }

    /// <summary>
    /// The fewest colours that do: the colours that are there, in a box, which is cut in two
    /// where it is longest until there are enough boxes. Each box is one colour, its average.
    /// </summary>
    private static (byte[] Colours, byte[] Index) Colours(Bin[] bins)
    {
        var all = new List<int>();
        for (var i = 0; i < bins.Length; i++) if (bins[i].Count > 0) all.Add(i);

        var boxes = new List<List<int>> { all };
        var worth = new List<(double Score, int Axis)> { Weigh(all) };
        while (boxes.Count < MostColours)
        {
            var most = 0;
            for (var i = 1; i < boxes.Count; i++) if (worth[i].Score > worth[most].Score) most = i;
            if (worth[most].Score <= 0) break;

            var (box, axis) = (boxes[most], worth[most].Axis);
            box.Sort((a, b) => Along(a, axis).CompareTo(Along(b, axis)));
            var half = box.Sum(b => (long)bins[b].Count) / 2;
            var cut = 0;
            for (var seen = 0L; cut < box.Count - 1 && seen < half; cut++) seen += bins[box[cut]].Count;
            cut = Math.Clamp(cut, 1, box.Count - 1);

            var second = box.GetRange(cut, box.Count - cut);
            box.RemoveRange(cut, box.Count - cut);
            worth[most] = Weigh(box);
            boxes.Add(second);
            worth.Add(Weigh(second));
        }

        var (colours, index) = (new byte[768], new byte[32768]);
        for (var i = 0; i < boxes.Count; i++)
        {
            var sum = default(Bin);
            foreach (var bin in boxes[i])
            {
                index[bin] = (byte)i;
                sum.Count += bins[bin].Count;
                sum.R += bins[bin].R;
                sum.G += bins[bin].G;
                sum.B += bins[bin].B;
            }

            if (sum.Count == 0) continue;
            colours[i * 3] = (byte)((sum.R + (sum.Count / 2)) / sum.Count);
            colours[(i * 3) + 1] = (byte)((sum.G + (sum.Count / 2)) / sum.Count);
            colours[(i * 3) + 2] = (byte)((sum.B + (sum.Count / 2)) / sum.Count);
        }

        return (colours, index);

        static int Along(int bin, int axis) => (bin >> (10 - (axis * 5))) & 31;

        (double, int) Weigh(List<int> box)
        {
            if (box.Count < 2) return (0, 0);

            var (longest, along, count) = (0, 0, 0L);
            for (var axis = 0; axis < 3; axis++)
            {
                var (least, most) = (31, 0);
                foreach (var bin in box) (least, most) = (Math.Min(least, Along(bin, axis)), Math.Max(most, Along(bin, axis)));
                if (most - least > longest) (longest, along) = (most - least, axis);
            }

            foreach (var bin in box) count += bins[bin].Count;

            // By size first. A small red light on a page of white is worth a colour.
            return (longest * longest * Math.Sqrt(count), along);
        }
    }

    // ---- the file ----

    private void Number(int value) => _to.Write([(byte)value, (byte)(value >> 8)]);

    private void Flush()
    {
        if (_waiting is not { } frame) return;

        // Leave it there afterwards, and one of the colours is no colour.
        _to.Write([0x21, 0xF9, 4, (1 << 2) | 1]);
        Number(Math.Min(frame.Hundredths, 65535));
        _to.Write([Nothing, 0]);

        _to.WriteByte(0x2C);
        Number(frame.Area.Left);
        Number(frame.Area.Top);
        Number(frame.Area.Right - frame.Area.Left);
        Number(frame.Area.Bottom - frame.Area.Top);
        _to.WriteByte(0x87);
        _to.Write(frame.Colours);
        Pack(frame.Indices);
        _waiting = null;
    }

    /// <summary>
    /// The compression of GIF, LZW: strings seen before are written as a number, and the
    /// numbers get longer as there are more of them, up to twelve bits. Then it starts again.
    /// </summary>
    private void Pack(byte[] indices)
    {
        const int Clear = 256, End = 257, Most = 4096;
        var block = new byte[256];
        var (inBlock, bits, held) = (0, 0u, 0);
        var known = new Dictionary<int, int>(Most);
        var (next, size) = (End + 1, 9);

        _to.WriteByte(8);
        Put(Clear);
        var current = (int)indices[0];
        for (var i = 1; i < indices.Length; i++)
        {
            var longer = (current << 8) | indices[i];
            if (known.TryGetValue(longer, out var code))
            {
                current = code;
                continue;
            }

            Put(current);
            if (next == Most)
            {
                Put(Clear);
                known.Clear();
                (next, size) = (End + 1, 9);
            }
            else
            {
                // The reader learns each one a step later, so the width grows after it is used.
                if (next == 1 << size) size++;
                known[longer] = next++;
            }

            current = indices[i];
        }

        Put(current);
        Put(End);
        if (held > 0) Byte((byte)bits);
        if (inBlock > 0) Block();
        _to.WriteByte(0);

        void Put(int code)
        {
            bits |= (uint)code << held;
            held += size;
            for (; held >= 8; held -= 8, bits >>= 8) Byte((byte)bits);
        }

        void Byte(byte value)
        {
            block[++inBlock] = value;
            if (inBlock == 255) Block();
        }

        void Block()
        {
            block[0] = (byte)inBlock;
            _to.Write(block, 0, inBlock + 1);
            inBlock = 0;
        }
    }

    public void Dispose()
    {
        Flush();
        _to.WriteByte(0x3B);
    }
}
