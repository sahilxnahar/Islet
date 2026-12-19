// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Palette;

/// <summary>
/// Subsequence matching: "shf" finds "Show hidden files".
///
/// Plain substring search is wrong for a palette — nobody wants to type the middle
/// of a command name — and a full edit-distance search is wrong too, because it
/// happily matches things that share no letters with what was typed. Subsequence
/// matching is the behaviour people have learned from every other palette: every
/// letter you type must appear, in that order, and the closer together and the
/// nearer to the start of a word they are, the better the match.
/// </summary>
internal static class Matcher
{
    /// <summary>A score for how well <paramref name="query"/> fits <paramref name="text"/>.</summary>
    /// <returns>False when a letter is missing, which means no match at all.</returns>
    public static bool TryScore(string text, string query, out int score)
    {
        score = 0;
        if (string.IsNullOrEmpty(query)) return true;
        if (string.IsNullOrEmpty(text)) return false;

        var cursor = 0;
        var previousMatch = -2;

        foreach (var wanted in query)
        {
            if (wanted == ' ') continue;

            var found = IndexOfFrom(text, wanted, cursor);
            if (found < 0)
            {
                score = 0;
                return false;
            }

            // A letter at the start of the name, or at the start of a word inside
            // it, is what someone typing an abbreviation means. "shf" should rank
            // "Show hidden files" far above "Switch to the dark theme".
            if (found == 0) score += 18;
            else if (IsBoundary(text[found - 1])) score += 12;

            // Letters typed in a row that land in a row are a strong signal.
            if (found == previousMatch + 1) score += 9;

            // Everything skipped over costs a little, so an early match wins.
            score -= Math.Min(found - cursor, 12);

            previousMatch = found;
            cursor = found + 1;
        }

        // Between two names that both match, the shorter one is the better answer.
        score -= text.Length / 6;

        if (text.StartsWith(query, StringComparison.OrdinalIgnoreCase)) score += 30;
        else if (text.Contains(query, StringComparison.OrdinalIgnoreCase)) score += 14;

        return true;
    }

    private static int IndexOfFrom(string text, char wanted, int from)
    {
        for (var i = from; i < text.Length; i++)
        {
            if (char.ToUpperInvariant(text[i]) == char.ToUpperInvariant(wanted)) return i;
        }

        return -1;
    }

    private static bool IsBoundary(char c) => c is ' ' or '-' or '_' or '.' or '/' or '(';
}
