// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.TextTools;

/// <summary>Cuts text into sentences, which are read, shown and gone back to one at a time.</summary>
internal static class Sentences
{
    /// <summary>A minute of speech. Something without a full stop is cut at a comma, or at a space.</summary>
    internal const int Longest = 600;

    private static readonly string[] Short = ["mr", "mrs", "ms", "dr", "prof", "st", "vs", "etc", "e.g", "i.e", "no", "fig", "approx", "rs", "डॉ", "श्री", "रु"];

    internal static IEnumerable<string> In(string text)
    {
        var plain = TextOps.Plain(text);
        var from = 0;
        for (var at = 0; at < plain.Length; at++)
        {
            if (!EndsAt(plain, from, at)) continue;

            // Closing quotes and brackets, and the rest of "?!" and "...", go with it.
            while (at + 1 < plain.Length && plain[at] != '\n' && plain[at + 1] is '.' or '!' or '?' or '"' or '\'' or '”' or '’' or ')' or ']' or '»' or '।') at++;
            foreach (var piece in Pieces(plain[from..(at + 1)])) yield return piece;
            from = at + 1;
        }

        foreach (var piece in Pieces(plain[from..])) yield return piece;
    }

    private static bool EndsAt(string text, int from, int at)
    {
        if (text[at] is '।' or '॥' or '。' or '！' or '？') return true;

        // An empty line ends it, and so does a line break before a capital or an item in a
        // list. Any other line break is where a PDF ran out of room.
        if (text[at] == '\n')
        {
            var next = at + 1;
            while (next < text.Length && text[next] is ' ' or '\t') next++;
            return next >= text.Length || !(char.IsLower(text[next]) || char.IsDigit(text[next]) || text[next] is '(' or ',') || at - from > Longest;
        }

        if (text[at] is not ('.' or '!' or '?' or '…')) return false;
        var after = at + 1;
        while (after < text.Length && text[after] is '.' or '!' or '?' or '"' or '\'' or '”' or '’' or ')' or ']' or '»') after++;
        if (after < text.Length && !char.IsWhiteSpace(text[after])) return false;
        if (text[at] != '.') return true;

        var word = at;
        while (word > from && !char.IsWhiteSpace(text[word - 1]) && text[word - 1] != '(') word--;
        var last = text[word..at];

        // "Dr. Rao" and "R. K. Narayan" go on. So does "e.g. this".
        return !Array.Exists(Short, s => s.Equals(last, StringComparison.OrdinalIgnoreCase)) && !(last.Length == 1 && char.IsUpper(last[0]) && last != "I");
    }

    private static IEnumerable<string> Pieces(string sentence)
    {
        var left = string.Join(' ', sentence.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        while (left.Length > Longest)
        {
            var cut = left.LastIndexOfAny([',', ';', ':', '–', '—'], Longest - 1, Longest / 2);
            if (cut < 0) cut = left.LastIndexOf(' ', Longest - 1, Longest / 2);
            if (cut < 0) cut = char.IsHighSurrogate(left[Longest - 1]) ? Longest - 2 : Longest - 1;
            yield return left[..(cut + 1)].Trim();
            left = left[(cut + 1)..].Trim();
        }

        // A row of dashes is not read as forty times "dash".
        if (left.Any(char.IsLetterOrDigit)) yield return left;
    }
}
