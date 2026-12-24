// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Capture.Qr;

/// <summary>What is where in a QR code of each size, and how its bytes are divided (ISO/IEC 18004).</summary>
internal static class QrLayout
{
    internal const int MaxVersion = 40;

    internal static int SizeOf(int version) => 17 + (version * 4);

    /// <summary>Correction bytes in each block. Levels L, M, Q, H; versions 1 to 40.</summary>
    private static readonly byte[][] CorrectionPerBlock =
    [
        [7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
        [13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
    ];

    private static readonly byte[][] Blocks =
    [
        [1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        [1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        [1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    internal static int CorrectionBytes(int level, int version) => CorrectionPerBlock[level][version - 1];

    internal static int BlockCount(int level, int version) => Blocks[level][version - 1];

    /// <summary>Where the small squares are centred, along either side.</summary>
    internal static int[] AlignmentCentres(int version)
    {
        if (version == 1) return [];

        var count = (version / 7) + 2;
        var step = version == 32 ? 26 : ((version * 4) + (count * 2) + 1) / ((count * 2) - 2) * 2;

        var centres = new int[count];
        centres[0] = 6;
        for (int i = count - 1, at = SizeOf(version) - 7; i >= 1; i--, at -= step) centres[i] = at;
        return centres;
    }

    /// <summary>Which modules are part of the pattern rather than the message. Row, then column.</summary>
    internal static bool[,] Reserved(int version)
    {
        var size = SizeOf(version);
        var taken = new bool[size, size];

        Take(0, 0, 9, 9);
        Take(0, size - 8, 9, 8);
        Take(size - 8, 0, 8, 9);
        Take(6, 0, 1, size);
        Take(0, 6, size, 1);

        var centres = AlignmentCentres(version);
        var last = centres.Length - 1;

        for (var i = 0; i < centres.Length; i++)
        {
            for (var j = 0; j < centres.Length; j++)
            {
                // The three corners the large squares are in.
                if ((i == 0 && j == 0) || (i == 0 && j == last) || (i == last && j == 0)) continue;
                Take(centres[i] - 2, centres[j] - 2, 5, 5);
            }
        }

        if (version >= 7)
        {
            Take(0, size - 11, 6, 3);
            Take(size - 11, 0, 3, 6);
        }

        return taken;

        void Take(int row, int column, int rows, int columns)
        {
            for (var r = row; r < row + rows; r++)
            {
                for (var c = column; c < column + columns; c++) taken[r, c] = true;
            }
        }
    }

    internal static bool IsMasked(int mask, int row, int column) => mask switch
    {
        0 => (row + column) % 2 == 0,
        1 => row % 2 == 0,
        2 => column % 3 == 0,
        3 => (row + column) % 3 == 0,
        4 => ((row / 2) + (column / 3)) % 2 == 0,
        5 => (row * column % 2) + (row * column % 3) == 0,
        6 => ((row * column % 2) + (row * column % 3)) % 2 == 0,
        _ => (((row + column) % 2) + (row * column % 3)) % 2 == 0,
    };
}
