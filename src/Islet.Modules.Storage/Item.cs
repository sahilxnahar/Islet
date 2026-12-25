// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Storage;

/// <summary>One thing on the map, and the same thing in the list beside it.</summary>
/// <param name="Key">Stays the same while the figures change, so that what is chosen stays chosen.</param>
/// <param name="Weight">How much of the map it gets.</param>
/// <param name="Detail">The second line in the list.</param>
internal sealed record Item(string Key, string Name, long Weight, string Detail)
{
    /// <summary>In the theme's colour. The others are what is left over, or cannot be gone into.</summary>
    internal bool Main { get; init; }

    /// <summary>Whether there is something to see inside.</summary>
    internal bool Opens { get; init; }

    /// <summary>The sizes of what is in it, drawn small and without names.</summary>
    internal IReadOnlyList<long> Inside { get; init; } = [];

    /// <summary>Instead of the size, for a folder nobody was let into.</summary>
    internal string? SizeText { get; init; }

    /// <summary>What the page needs to do something with it.</summary>
    internal object? What { get; init; }

    internal string Size => SizeText ?? Wording.Size(Weight);

    internal string Spoken => Detail.Length == 0 ? $"{Name}, {Size}" : $"{Name}, {Size}, {Detail}";

    /// <summary>
    /// The first so many, and the rest as one, so that neither the map nor the list has more in
    /// it than somebody can take in.
    /// </summary>
    internal static IReadOnlyList<Item> Fold(IReadOnlyList<Item> items, int most, double leastShare)
    {
        double total = items.Sum(static i => Math.Max(0, i.Weight));
        var kept = items.Take(most).TakeWhile(i => i.Weight >= total * leastShare).Count();

        // One left over is shown as itself.
        if (items.Count - kept < 2) return items;
        var rest = items.Skip(kept).ToList();
        return
        [
            .. items.Take(kept),
            new Item("rest", Plural(rest.Count, "1 smaller one", $"{Wording.Count(rest.Count)} smaller ones"), rest.Sum(static i => i.Weight),
                rest.Any(static i => i.SizeText is not null) ? Tr("Not all of them could be looked at") : ""),
        ];
    }
}
