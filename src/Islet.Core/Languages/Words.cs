// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core.Languages;

/// <summary>
/// The functions every sentence a person sees goes through. Converted projects have them
/// in scope everywhere, so a place that said <c>"Break over"</c> says
/// <c>Tr("Break over")</c> and nothing else about it changes.
///
/// The English sentence is the name of the translation. When there is no translation the
/// English comes back, so the worst a missing one can do is be in English. README.md,
/// beside this file, is the page to read before writing new text.
/// </summary>
public static class Words
{
    /// <summary>What <see cref="TrKeywords"/> is filed under. Not translated: it is a note to translators.</summary>
    internal const string SearchWords = "search words";

    /// <summary>A sentence with nothing inserted in it.</summary>
    /// <param name="text">The English, written out here. A variable cannot be found by the tool.</param>
    /// <param name="meaning">
    /// Which of two meanings, when one English word has two: <c>Tr("Open", "button")</c>
    /// and <c>Tr("Open", "state of a port")</c> are translated separately.
    /// </param>
    public static string Tr(string text, string? meaning = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        return LanguageChoice.Spoken is { } spoken ? spoken.Find(text, meaning) ?? text : text;
    }

    /// <summary>
    /// A sentence with values in it, written as an ordinary <c>$"…"</c>. The translation may
    /// put them in any order.
    /// </summary>
    public static string Tr(Sentence sentence, string? meaning = null)
    {
        if (!sentence.IsPattern) return sentence.English();

        var pattern = sentence.Pattern();
        return sentence.Fill(LanguageChoice.Spoken?.Find(pattern, meaning) ?? pattern);
    }

    /// <summary>
    /// A sentence that depends on a count. English has two forms and is given both here;
    /// a translation has as many as its language needs.
    /// </summary>
    public static string Plural(long count, Sentence one, Sentence many, string? meaning = null)
    {
        if (!many.IsPattern) return Matches(count) ? one.English() : many.English();

        var (single, several) = (one.Pattern(), many.Pattern());

        // A translation is filled from the second sentence, which has every value in it.
        return LanguageChoice.Spoken?.FindPlural(single, several, meaning, count) is { } found
            ? many.Fill(found)
            : Matches(count) ? one.Fill(Pretend(single)) : many.Fill(Pretend(several));
    }

    /// <inheritdoc cref="Plural(long, Sentence, Sentence, string?)"/>
    public static string Plural(long count, string one, Sentence many, string? meaning = null)
    {
        ArgumentNullException.ThrowIfNull(one);

        if (!many.IsPattern) return Matches(count) ? one : many.English();

        var several = many.Pattern();
        return LanguageChoice.Spoken?.FindPlural(one, several, meaning, count) is { } found
            ? many.Fill(found)
            : Matches(count) ? Pretend(one) : many.Fill(Pretend(several));
    }

    /// <inheritdoc cref="Plural(long, Sentence, Sentence, string?)"/>
    public static string Plural(long count, string one, string many, string? meaning = null)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(many);

        return LanguageChoice.Spoken?.FindPlural(one, many, meaning, count) ?? Pretend(Matches(count) ? one : many);
    }

    /// <summary>
    /// Words something is searched by, never shown. The English ones stay when there is a
    /// translation: somebody reading Islet in Hindi may well type "timer".
    /// </summary>
    public static string TrKeywords(string words)
    {
        ArgumentNullException.ThrowIfNull(words);

        return LanguageChoice.Spoken?.Find(words, SearchWords) is { } found ? $"{words} {found}" : words;
    }

    private static bool Matches(long count) => count == 1;

    /// <summary>The made-up language has no plurals of its own, so it dresses up the English one.</summary>
    private static string Pretend(string english) =>
        LanguageChoice.Spoken is { Pretends: true } ? PretendLanguage.Say(english) : english;
}
