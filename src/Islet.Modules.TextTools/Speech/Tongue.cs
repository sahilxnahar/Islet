// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Frozen;

namespace Islet.Modules.TextTools;

/// <summary>
/// Which language a sentence is in, well enough to choose a voice: by its letters, and for
/// the Latin alphabet by the small words that no text goes without.
/// </summary>
internal static class Tongue
{
    /// <summary>One language stands for each alphabet that several share, the one with most readers.</summary>
    private static readonly (char From, char To, string Language)[] Letters =
    [
        ('\u0370', '\u03FF', "el"), ('\u0400', '\u052F', "ru"), ('\u0531', '\u058F', "hy"), ('\u0590', '\u05FF', "he"),
        ('\u0600', '\u06FF', "ar"), ('\u0750', '\u077F', "ar"), ('\u0900', '\u097F', "hi"), ('\u0980', '\u09FF', "bn"),
        ('\u0A00', '\u0A7F', "pa"), ('\u0A80', '\u0AFF', "gu"), ('\u0B00', '\u0B7F', "or"), ('\u0B80', '\u0BFF', "ta"),
        ('\u0C00', '\u0C7F', "te"), ('\u0C80', '\u0CFF', "kn"), ('\u0D00', '\u0D7F', "ml"), ('\u0E00', '\u0E7F', "th"),
        ('\u10A0', '\u10FF', "ka"), ('\u1100', '\u11FF', "ko"), ('\u3040', '\u30FF', "ja"), ('\u3400', '\u4DBF', "zh"),
        ('\u4E00', '\u9FFF', "zh"), ('\uAC00', '\uD7AF', "ko"),
    ];

    /// <summary>Words that are common in one of these languages and rare in the others. Not translated: they are looked for in text.</summary>
    private static readonly FrozenDictionary<string, string> Small = new (string Language, string Words)[]
    {
        ("en", "the and is are was were of with that this it you have has not from they would which be at by"),
        ("fr", "le les des et est une dans pour pas vous nous sur avec sont mais ce cette qui au aux je il elle"),
        ("de", "der die das und ist nicht ein eine einen mit auf für von zu den dem sich auch wird sind ich wir"),
        ("es", "el los las y es una por para con no pero su sus está son como más muy lo del al yo"),
        ("it", "il gli di è un per non che della sono con anche questo questa più nel alla ma ho lo si"),
        ("pt", "o os as e é um uma não com para por mais mas são dos das na no você seu sua eu está"),
        ("nl", "het een en van ik je niet dat zijn op voor met ook maar er aan wij naar deze wordt"),
    }
    .SelectMany(static l => l.Words.Split(' ').Select(word => (word, l.Language)))
    .GroupBy(static w => w.word)
    .Where(static g => g.Count() == 1)
    .ToFrozenDictionary(static g => g.Key, static g => g.First().Language, StringComparer.Ordinal);

    /// <summary>Two letters, "hi" or "en". Null when it cannot be told: a number, or a word or two in Latin letters.</summary>
    internal static string? Of(string text)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var latin = 0;

        foreach (var c in text)
        {
            if (c < 0x250)
            {
                if (char.IsLetter(c)) latin++;
                continue;
            }

            foreach (var (from, to, language) in Letters)
            {
                if (c < from) break;
                if (c > to) continue;
                counts[language] = counts.GetValueOrDefault(language) + 1;
                break;
            }
        }

        // Japanese is written with Chinese characters among its own.
        if (counts.ContainsKey("ja")) counts["ja"] += counts.GetValueOrDefault("zh");

        if (counts.Count > 0)
        {
            var most = counts.MaxBy(static c => c.Value);
            if (most.Value >= latin) return most.Key;
        }

        return latin > 0 ? OfLatin(text) : null;
    }

    private static string? OfLatin(string text)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var word in text.ToLowerInvariant().Split([' ', '\t', '\n', '\r', '.', ',', ';', ':', '!', '?', '(', ')', '"', '“', '”', '\'', '’'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Small.TryGetValue(word, out var language)) counts[language] = counts.GetValueOrDefault(language) + 1;
        }

        // Two, and more than any other, or a name in an English sentence would make it Dutch.
        if (counts.Count == 0) return null;
        var order = counts.OrderByDescending(static c => c.Value).ToList();
        return order[0].Value >= 2 && (order.Count == 1 || order[0].Value > order[1].Value) ? order[0].Key : null;
    }
}
