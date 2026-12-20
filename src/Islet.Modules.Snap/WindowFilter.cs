// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Snap;

/// <summary>
/// Narrowing the window list by what is typed.
///
/// Subsequence matching rather than substring: "vsc" should find "main.cs —
/// Visual Studio Code", and nobody types the middle of a window title. Every
/// letter typed has to appear, in order; letters that land at the start of a word
/// and letters that land in a row score higher, so a few initials beat an
/// accidental scatter of the same letters across a long title.
///
/// Both the title and the application name are searched, which matters more here
/// than in a command palette: half the time you know what program you want and
/// have no idea what it has called its window.
///
/// Kept apart from the window that draws the list because this is the part worth
/// checking without a desktop in front of it, and the harness does exactly that
/// against windows it opened itself.
/// </summary>
internal static class WindowFilter
{
    /// <summary>
    /// The windows matching <paramref name="query"/>, best first.
    ///
    /// An empty query keeps the order it was given, which is z-order — the
    /// front-most windows first, which is the order wanted when the list is
    /// opened and nothing has been typed.
    /// </summary>
    internal static List<WindowEntry> Apply(IReadOnlyList<WindowEntry> windows, string? query)
    {
        ArgumentNullException.ThrowIfNull(windows);

        var text = (query ?? string.Empty).Trim();
        if (text.Length == 0) return [.. windows];

        var scored = new List<(WindowEntry Window, int Score, int Order)>();

        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            int score;

            if (TryScore(window.Title, text, out var titleScore))
            {
                score = titleScore;
            }
            else if (TryScore(window.App, text, out var appScore))
            {
                // A hit on the program's name is a real hit, but if some other
                // window's own title matches it is the better answer.
                score = appScore - 20;
            }
            else
            {
                continue;
            }

            scored.Add((window, score, i));
        }

        return [.. scored
            .OrderByDescending(entry => entry.Score)
            .ThenBy(entry => entry.Order)
            .Select(entry => entry.Window)];
    }

    /// <summary>
    /// How well <paramref name="query"/> fits <paramref name="text"/>. False when a
    /// letter is missing, which is no match at all rather than a bad one.
    /// </summary>
    internal static bool TryScore(string text, string query, out int score)
    {
        score = 0;
        if (string.IsNullOrEmpty(query)) return true;
        if (string.IsNullOrEmpty(text)) return false;

        var cursor = 0;
        var previous = -2;

        foreach (var wanted in query)
        {
            if (wanted == ' ') continue;

            var found = IndexOfFrom(text, wanted, cursor);
            if (found < 0)
            {
                score = 0;
                return false;
            }

            if (found == 0) score += 18;
            else if (IsBoundary(text[found - 1])) score += 12;

            if (found == previous + 1) score += 9;

            score -= Math.Min(found - cursor, 12);

            previous = found;
            cursor = found + 1;
        }

        // Between two titles that both match, the shorter one is the better answer.
        score -= text.Length / 8;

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

    /// <summary>
    /// What counts as the start of a word in a window title. Em dashes and pipes
    /// are in here because that is how nearly every program separates the document
    /// from its own name: "report.docx — Word", "Inbox | Mail".
    /// </summary>
    private static bool IsBoundary(char c) =>
        c is ' ' or '-' or '_' or '.' or '/' or '\\' or '(' or '[' or '—' or '–' or '|' or ':';
}
