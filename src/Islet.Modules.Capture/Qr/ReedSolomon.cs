// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Capture.Qr;

/// <summary>
/// The error correction in a QR code: arithmetic on bytes in the field the standard
/// defines (0x11D), and the usual way of finding and mending the wrong ones.
/// </summary>
internal static class ReedSolomon
{
    private static readonly byte[] Exp = new byte[512];
    private static readonly int[] Log = new int[256];

    static ReedSolomon()
    {
        var value = 1;
        for (var i = 0; i < 255; i++)
        {
            Exp[i] = (byte)value;
            Exp[i + 255] = (byte)value;
            Log[value] = i;
            value <<= 1;
            if (value > 255) value ^= 0x11D;
        }
    }

    internal static byte Multiply(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];

    private static byte Divide(byte a, byte b) => a == 0 ? (byte)0 : Exp[Log[a] + 255 - Log[b]];

    private static byte Evaluate(ReadOnlySpan<byte> polynomial, byte x)
    {
        // Lowest power first.
        byte sum = 0;
        for (var i = polynomial.Length - 1; i >= 0; i--) sum = (byte)(Multiply(sum, x) ^ polynomial[i]);
        return sum;
    }

    /// <summary>
    /// Mends a block in place; the last <paramref name="correction"/> bytes are the
    /// correction. False if there is more wrong with it than that can mend.
    /// </summary>
    internal static bool Correct(byte[] block, int correction)
    {
        var syndromes = new byte[correction];
        if (!Syndromes(block, syndromes)) return true;

        // Berlekamp and Massey: the shortest polynomial that explains the syndromes.
        // Its roots say where the errors are.
        var locator = new byte[correction + 1];
        var previous = new byte[correction + 1];
        locator[0] = previous[0] = 1;
        var errors = 0;
        var shift = 1;
        byte last = 1;

        for (var n = 0; n < correction; n++)
        {
            var off = syndromes[n];
            for (var i = 1; i <= errors; i++) off ^= Multiply(locator[i], syndromes[n - i]);

            if (off == 0)
            {
                shift++;
                continue;
            }

            var before = (byte[])locator.Clone();
            var factor = Divide(off, last);
            for (var i = shift; i <= correction; i++) locator[i] ^= Multiply(factor, previous[i - shift]);

            if (2 * errors <= n)
            {
                errors = n + 1 - errors;
                previous = before;
                last = off;
                shift = 1;
            }
            else
            {
                shift++;
            }
        }

        if (errors * 2 > correction) return false;

        var evaluator = new byte[correction];
        for (var i = 0; i < correction; i++)
        {
            for (var j = 0; j <= i; j++) evaluator[i] ^= Multiply(syndromes[i - j], locator[j]);
        }

        var found = 0;
        for (var position = 0; position < block.Length; position++)
        {
            var inverse = Exp[(255 - (position % 255)) % 255];
            if (Evaluate(locator, inverse) != 0) continue;

            // The derivative: in this field only the odd powers are left.
            byte slope = 0;
            for (var i = 1; i <= errors; i += 2) slope ^= Multiply(locator[i], Power(inverse, i - 1));
            if (slope == 0) return false;

            var size = Multiply(Exp[position % 255], Divide(Evaluate(evaluator, inverse), slope));
            block[block.Length - 1 - position] ^= size;
            found++;
        }

        // Checked again rather than believed: with enough damage the sums above can agree
        // on something that is not a code word at all.
        return found == errors && !Syndromes(block, syndromes);
    }

    private static byte Power(byte value, int power) => power == 0 ? (byte)1 : Exp[Log[value] * power % 255];

    /// <summary>True if anything is wrong with the block.</summary>
    private static bool Syndromes(byte[] block, byte[] syndromes)
    {
        var wrong = false;

        for (var i = 0; i < syndromes.Length; i++)
        {
            byte sum = 0;
            foreach (var value in block) sum = (byte)(Multiply(sum, Exp[i]) ^ value);
            syndromes[i] = sum;
            wrong |= sum != 0;
        }

        return wrong;
    }
}
