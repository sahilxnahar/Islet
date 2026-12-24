// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Palette;

/// <summary>
/// Decides what the list shows, and in what order.
///
/// A function of its arguments and nothing else, so that "typing mute puts muting the
/// microphones first" can be checked without a window.
/// </summary>
internal static class Ranking
{
    /// <summary>A name hit is a better one than a hit on the words behind it.</summary>
    private const int BehindTheName = 25;

    /// <summary>The right words, but not in the order the name has them.</summary>
    private const int OutOfOrder = 8;

    /// <summary>
    /// An app by its initials, as surely meant as its name but for being shorter. As much
    /// as a whole word would get, since that is what "vsc" is to whoever types it.
    /// </summary>
    internal static int ShortFor(string title, string typed) => (9 * (typed.Length - 1)) + 12 + 18 + ThePhrase - (title.Length / 6);

    /// <summary>
    /// What was typed, exactly, in the name. "Lock the screen" has to beat "Lock the
    /// keyboard to clean the screen", which has all the same words in it.
    /// </summary>
    private const int ThePhrase = 40;

    /// <param name="live">
    /// What the query itself produced — the port readings. Already specific to what
    /// was typed, so they go above everything else, in the order they came.
    /// </param>
    /// <param name="apps">Installed apps that match, already scored on the same scale.</param>
    /// <param name="recencyOf">0 for the command used last, -1 for one never used.</param>
    public static List<PaletteCommand> Rank(
        IReadOnlyList<PaletteCommand> live,
        IReadOnlyList<PaletteCommand> catalogue,
        string query,
        Func<string, int> recencyOf,
        int limit,
        IEnumerable<(PaletteCommand Command, int Score)>? apps = null)
    {
        var scored = new List<(PaletteCommand Command, int Score)>(catalogue.Count);

        foreach (var command in catalogue)
        {
            var recency = recencyOf(command.Id);

            if (query.Length == 0)
            {
                // Nothing typed: what was used last, in that order, then the things
                // that do something, then the pages, then the switches.
                scored.Add((command, recency >= 0 ? 1000 - recency : command.Weight));
                continue;
            }

            if (Score(command, query) is not { } score) continue;

            // What you used last is what you are most likely to want next.
            if (recency >= 0) score += Math.Max(0, 14 - recency);

            scored.Add((command, score + command.Weight));
        }

        var ordered = InOrder(scored);
        if (apps?.ToList() is { Count: > 0 } found)
        {
            var command = ordered.FirstOrDefault();
            ordered = InOrder(scored.Concat(found));

            if (command is not null && query.Length > 0 && KeepsItsPlace(command, ordered[0], query, recencyOf))
            {
                ordered.Remove(command);
                ordered.Insert(0, command);
            }
        }

        return live.Concat(ordered).Take(Math.Max(1, limit)).ToList();
    }

    private static List<PaletteCommand> InOrder(IEnumerable<(PaletteCommand Command, int Score)> scored) => scored
        .OrderByDescending(entry => entry.Score)
        .ThenBy(entry => entry.Command.Title, StringComparer.CurrentCulture)
        .Select(entry => entry.Command)
        .ToList();

    /// <summary>
    /// Whether the best of the commands stays first, with the best app under it.
    ///
    /// "note" and Enter is the scratchpad, and must not turn into Notepad because the
    /// apps are in the list as well. Only for a command that has a word like it, not for
    /// one that has the letters somewhere, and not once the app has been chosen since.
    /// </summary>
    private static bool KeepsItsPlace(PaletteCommand command, PaletteCommand first, string query, Func<string, int> recencyOf)
    {
        if (ReferenceEquals(command, first)) return false;

        // A plug-in calls its commands what it likes, and "Google Chrome" is not for it to be.
        if (command.From is not null) return false;

        var (chosen, app) = (recencyOf(command.Id), recencyOf(first.Id));
        if (app >= 0 && (chosen < 0 || app < chosen)) return false;

        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => BeginsAWord(command.Title, word) || BeginsAWord(command.Keywords, word));
    }

    private static bool BeginsAWord(string text, string typed)
    {
        for (var at = text.IndexOf(typed, StringComparison.OrdinalIgnoreCase);
             at >= 0;
             at = text.IndexOf(typed, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1])) return true;
        }

        return false;
    }

    /// <summary>Null when it does not match at all.</summary>
    internal static int? Score(PaletteCommand command, string query) => Score(command.Title, command.Keywords, query);

    internal static int? Score(string title, string keywords, string query)
    {
        int? best = Matcher.TryScore(title, query, out var inOrder) ? inOrder : null;

        if (ByWords(title, keywords, query) is { } words && (best is null || words > best)) best = words;

        if (best is not null && title.Contains(query, StringComparison.OrdinalIgnoreCase)) best += ThePhrase;

        return best;
    }

    /// <summary>
    /// Every word typed is part of a word in the name or in the keywords.
    ///
    /// Words here, not letters in order. With forty commands and two dozen words
    /// behind each, almost any three letters can be found scattered through the
    /// keywords of almost anything, and a list that answers everything with
    /// everything is no use.
    /// </summary>
    private static int? ByWords(string title, string keywords, string query)
    {
        var score = 0;
        var behind = false;

        foreach (var wanted in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (BestWord(title, wanted) is { } named)
            {
                score += named;
            }
            else if (BestWord(keywords, wanted) is { } keyed)
            {
                score += keyed;
                behind = true;
            }
            else
            {
                return null;
            }
        }

        // The shorter of two names that both fit is the better answer, as in Matcher.
        return score - (behind ? BehindTheName : OutOfOrder) - (title.Length / 6);
    }

    /// <summary>
    /// On the same scale as <see cref="Matcher"/>: 9 a letter in a row, 12 for starting
    /// a word. 18 more for being the whole of one, which is what tells "heic" the format
    /// from the h, e, i and c of "Hide the desktop icons".
    /// </summary>
    private static int? BestWord(string text, string wanted)
    {
        int? best = null;

        for (var at = text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase);
             at >= 0;
             at = text.IndexOf(wanted, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var starts = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
            var end = at + wanted.Length;
            var ends = end == text.Length || !char.IsLetterOrDigit(text[end]);

            // One or two letters from the middle of a word are not what anybody meant.
            if (!starts && wanted.Length < 3) continue;

            var score = (9 * (wanted.Length - 1)) + (starts ? 12 : 0) + (starts && ends && wanted.Length > 1 ? 18 : 0);
            if (best is null || score > best) best = score;
        }

        return best;
    }
}
