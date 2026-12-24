// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core.Languages;

/// <summary>
/// One language's sentences, by the English they stand for.
///
/// The English itself is not kept. Every sentence is in the program already, so what is
/// held here is a 64-bit number for each and the translation: about half the memory. Two
/// sentences sharing a number would swap translations, and the tool checks that none do.
/// </summary>
internal sealed class Translation
{
    private readonly Dictionary<ulong, string> _texts = [];
    private readonly Dictionary<ulong, (string[] Forms, PluralRule Rule)> _plurals = [];

    /// <summary>"hi", "pt-BR": what the folder is called.</summary>
    internal string Code { get; }

    internal int Count => _texts.Count + _plurals.Count;

    /// <summary>True for the made-up language that shows what was missed.</summary>
    internal bool Pretends { get; }

    internal Translation(string code, bool pretends = false) => (Code, Pretends) = (code, pretends);

    /// <summary>
    /// Takes in one file. An entry is left out, which means English, if it is empty, waiting
    /// for somebody to look at it again, or has lost or invented a value.
    /// </summary>
    internal void Add(PoFile file)
    {
        foreach (var entry in file.Entries)
        {
            if (entry.IsObsolete || entry.IsFuzzy || !entry.IsTranslated) continue;

            if (entry.EnglishPlural is null)
            {
                var (id, names) = Placeholders.ToPattern(entry.English);
                if (Placeholders.ToPattern(entry.Forms[0], names) is not { } text) continue;
                if (Placeholders.Missing(entry.Forms[0], names).Count > 0) continue;

                _texts.TryAdd(KeyOf(id, null, entry.Meaning), text);
                continue;
            }

            if (file.Plurals is not { } rule || entry.Forms.Length != rule.Count) continue;

            var (many, all) = Placeholders.ToPattern(entry.EnglishPlural);
            var forms = entry.Forms.Select(form => Placeholders.ToPattern(form, all)).OfType<string>().ToArray();
            if (forms.Length != rule.Count) continue;

            _plurals.TryAdd(KeyOf(Placeholders.ToPattern(entry.English).Pattern, many, entry.Meaning), (forms, rule));
        }
    }

    internal string? Find(string pattern, string? meaning) =>
        Pretends ? PretendLanguage.Say(pattern) : _texts.GetValueOrDefault(KeyOf(pattern, null, meaning));

    internal string? FindPlural(string one, string many, string? meaning, long count) =>
        _plurals.TryGetValue(KeyOf(one, many, meaning), out var found) ? found.Forms[found.Rule.For(count)] : null;

    /// <summary>
    /// FNV-1a, 64 bits. .NET's own string hash is different on every start by design, and
    /// the one that is not is in a package.
    /// </summary>
    internal static ulong KeyOf(string pattern, string? many, string? meaning)
    {
        var hash = Mix(14695981039346656037, pattern);
        if (many is not null) hash = Mix(Step(hash, '\u0001'), many);
        if (!string.IsNullOrEmpty(meaning)) hash = Mix(Step(hash, '\u0004'), meaning);
        return hash;

        static ulong Mix(ulong hash, string text)
        {
            foreach (var letter in text)
            {
                // A long sentence can be written over several lines, and the source files
                // are checked out with both characters at the end of each.
                if (letter != '\r') hash = Step(hash, letter);
            }

            return hash;
        }

        static ulong Step(ulong hash, char letter) => unchecked((hash ^ letter) * 1099511628211);
    }
}
