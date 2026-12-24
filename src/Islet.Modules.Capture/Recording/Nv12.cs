// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// Turns a picture into what an encoder works with: a grey one of the full size, and after it
/// the colour for each square of four pixels.
///
/// Windows does this itself, and for a film no taller than an old television it uses the old
/// television's rule. It then says in the file that it used the new one, or, if told to say
/// otherwise, its own player does not read what was said. Red comes out orange either way.
/// So the small ones are done here, by the rule of BT.709 that everything expects.
/// </summary>
internal static class Nv12
{
    /// <summary>The tallest that Windows converts by the old rule.</summary>
    internal const int Tallest = 576;

    internal static int Bytes(int width, int height) => width * height * 3 / 2;

    /// <summary>Two rows of blue, green, red and a spare, to two rows of grey and one of colour.</summary>
    internal static void TwoRows(ReadOnlySpan<byte> upper, ReadOnlySpan<byte> lower, Span<byte> greyUpper, Span<byte> greyLower, Span<byte> colour)
    {
        for (var x = 0; x < greyUpper.Length; x += 2)
        {
            var at = x * 4;
            var one = upper.Slice(at, 8);
            var two = lower.Slice(at, 8);

            greyUpper[x] = Grey(one[2], one[1], one[0]);
            greyUpper[x + 1] = Grey(one[6], one[5], one[4]);
            greyLower[x] = Grey(two[2], two[1], two[0]);
            greyLower[x + 1] = Grey(two[6], two[5], two[4]);

            // Four pixels together, so two more places to shift away.
            var b = one[0] + one[4] + two[0] + two[4];
            var g = one[1] + one[5] + two[1] + two[5];
            var r = one[2] + one[6] + two[2] + two[6];
            colour[x] = (byte)(((-6596 * r) - (22188 * g) + (28784 * b) + Middle) >> 18);
            colour[x + 1] = (byte)(((28784 * r) - (26145 * g) - (2639 * b) + Middle) >> 18);
        }
    }

    private const int Middle = (128 << 18) + (1 << 17);

    private static byte Grey(int r, int g, int b) => (byte)(((11966 * r) + (40254 * g) + (4064 * b) + (16 << 16) + (1 << 15)) >> 16);
}
