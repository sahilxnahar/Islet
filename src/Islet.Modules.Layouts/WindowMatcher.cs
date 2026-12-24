// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>What a saved window was recognised by, surest first.</summary>
internal enum MatchedBy
{
    /// <summary>It is the very same window, still open.</summary>
    Identity,

    /// <summary>Same program, same sort of window, and the title gives the same mark.</summary>
    Title,

    /// <summary>Same program and sort of window; the nearest one left over.</summary>
    Nearest,
}

/// <summary>Positions in the two lists that were matched, and why.</summary>
internal readonly record struct WindowMatch(int Saved, int Open, MatchedBy By);

/// <summary>
/// Decides which open window is which saved one.
///
/// Three passes, each over what the last left behind, so that a sure answer is never
/// spent on a doubtful one: a window recognised by its title must not find its place
/// already given away to another window of the same program that happened to be closer.
/// No open window is ever used twice.
/// </summary>
internal static class WindowMatcher
{
    internal static IReadOnlyList<WindowMatch> Match(SavedLayout layout, IReadOnlyList<OpenWindow> open)
    {
        var saved = layout.Windows;
        var matches = new List<WindowMatch>(saved.Count);
        var savedTaken = new bool[saved.Count];
        var openTaken = new bool[open.Count];

        void Take(int s, int o, MatchedBy by)
        {
            savedTaken[s] = openTaken[o] = true;
            matches.Add(new WindowMatch(s, o, by));
        }

        for (var s = 0; s < saved.Count; s++)
        {
            if (!saved[s].Identity.IsKnown) continue;

            for (var o = 0; o < open.Count; o++)
            {
                if (openTaken[o] || saved[s].Identity != open[o].Facts.Identity) continue;
                if (!ProgramName.IsSame(saved[s], open[o].Facts)) continue;
                Take(s, o, MatchedBy.Identity);
                break;
            }
        }

        var marks = open.Select(w => TitleMark.Of(w.Title, layout.Salt)).ToArray();

        // Titles repeat (two empty documents), and so do the leftovers below, so both
        // remaining passes settle ties by distance: whichever is closest to where it
        // belongs has the least far to move.
        TakeNearest(MatchedBy.Title, (s, o) => saved[s].Mark != TitleMark.None && saved[s].Mark == marks[o]);
        TakeNearest(MatchedBy.Nearest, (_, _) => true);

        matches.Sort((a, b) => a.Saved.CompareTo(b.Saved));
        return matches;

        void TakeNearest(MatchedBy by, Func<int, int, bool> allowed)
        {
            var pairs = new List<(long Distance, int Saved, int Open)>();

            for (var s = 0; s < saved.Count; s++)
            {
                if (savedTaken[s]) continue;

                for (var o = 0; o < open.Count; o++)
                {
                    if (openTaken[o] || !IsSameSort(saved[s], open[o].Facts) || !allowed(s, o)) continue;
                    pairs.Add((Distance(saved[s].Bounds, open[o].Facts.Bounds), s, o));
                }
            }

            // Tuples compare left to right, so equal distances fall back to the saved
            // order and then the stacking order, and the answer is the same every time.
            pairs.Sort();

            foreach (var (_, s, o) in pairs)
            {
                if (!savedTaken[s] && !openTaken[o]) Take(s, o, by);
            }
        }
    }

    private static bool IsSameSort(SavedWindow saved, SavedWindow open) =>
        string.Equals(saved.Kind, open.Kind, StringComparison.Ordinal) && ProgramName.IsSame(saved, open);

    private static long Distance(ScreenRect a, ScreenRect b) =>
        Math.Abs((long)a.Left - b.Left) + Math.Abs((long)a.Top - b.Top) +
        Math.Abs((long)a.Right - b.Right) + Math.Abs((long)a.Bottom - b.Bottom);
}
