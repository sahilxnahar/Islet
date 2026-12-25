// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Storage;

/// <summary>
/// Which files have been counted, so that one with two names is counted once.
///
/// Listing a folder does not say how many names a file has, and asking each one would mean
/// opening it. It does give the file's number, so every number is remembered. On NTFS that is
/// its place in the table of files, and one bit for each place is enough: under half a megabyte
/// for a drive with two million files, where a list of the numbers would be fifty.
/// </summary>
internal sealed class SeenFiles(bool numberIsPlace)
{
    private const int PageBits = 16;
    private readonly Dictionary<uint, ulong[]> _pages = [];
    private readonly HashSet<(ulong, ulong)> _others = [];

    /// <summary>False when this file has been here before. A file with no number is always new.</summary>
    internal bool Add(ulong low, ulong high)
    {
        if (low == 0 && high == 0) return true;
        if (!numberIsPlace) return _others.Add((low, high));

        // The upper 16 bits count how often the place was used again.
        var place = low & 0xFFFF_FFFF_FFFF;
        var page = (uint)(place >> PageBits);
        if (!_pages.TryGetValue(page, out var bits)) _pages[page] = bits = new ulong[(1 << PageBits) / 64];

        var within = (int)(place & ((1 << PageBits) - 1));
        ref var word = ref bits[within / 64];
        var bit = 1UL << (within % 64);
        if ((word & bit) != 0) return false;
        word |= bit;
        return true;
    }
}
