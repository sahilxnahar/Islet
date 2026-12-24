// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;

namespace Islet.Modules.TextTools;

/// <summary>What the changes make of a piece of text. Text in, text out, and nothing else.</summary>
internal static class TextOps
{
    // ---- upper and lower case ----

    internal static string Upper(string text) => CultureInfo.CurrentCulture.TextInfo.ToUpper(text);

    internal static string Lower(string text) => CultureInfo.CurrentCulture.TextInfo.ToLower(text);

    /// <summary>A capital at the start of every word. "iPhone" and "NASA" stay as they are, unless all of it is shouted.</summary>
    internal static string Title(string text) => Recase(text, static (_, _) => true);

    /// <summary>A capital at the start of every sentence and line, and for "I". Names lose theirs, because nothing here knows a name.</summary>
    internal static string Sentence(string text) => Recase(text, static (word, starts) => starts || word is "i" || word.StartsWith("i'", StringComparison.Ordinal) || word.StartsWith("i’", StringComparison.Ordinal));

    private static string Recase(string text, Func<string, bool, bool> capital)
    {
        var info = CultureInfo.CurrentCulture.TextInfo;
        var shouted = IsShouted(text);
        var made = new StringBuilder(text.Length);
        var starts = true;

        for (var at = 0; at < text.Length;)
        {
            var end = at;
            while (end < text.Length && IsInWord(text, end)) end++;

            if (end == at)
            {
                if (EndsSentence(text, at)) starts = true;
                made.Append(text[at++]);
                continue;
            }

            var word = text[at..end];
            if (!shouted && KeepsItsOwn(word))
            {
                made.Append(word);
            }
            else
            {
                var small = info.ToLower(word);
                made.Append(capital(small, starts) ? Capital(small, info) : small);
            }

            starts = false;
            at = end;
        }

        return made.ToString();
    }

    private static string Capital(string word, TextInfo info)
    {
        var first = char.IsHighSurrogate(word[0]) && word.Length > 1 ? 2 : 1;
        return info.ToUpper(word[..first]) + word[first..];
    }

    /// <summary>A capital after the first letter means that somebody meant it.</summary>
    private static bool KeepsItsOwn(string word) => word.AsSpan(1).IndexOfAnyInRange('A', 'Z') >= 0 || word.Skip(1).Any(char.IsUpper);

    /// <summary>Nothing in small letters: then capitals say nothing about any one word.</summary>
    private static bool IsShouted(string text) => !text.Any(char.IsLower);

    /// <summary>Marks belong to the letter before them, which is most of what a Hindi vowel is.</summary>
    private static bool IsInWord(string text, int at) => char.IsLetterOrDigit(text[at]) || char.IsSurrogate(text[at])
        || CharUnicodeInfo.GetUnicodeCategory(text[at]) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
        || (text[at] is '\'' or '’' && at > 0 && at + 1 < text.Length && char.IsLetter(text[at - 1]) && char.IsLetter(text[at + 1]));

    private static bool EndsSentence(string text, int at) =>
        text[at] is '\n' or '\r' or '\u2028' or '\u2029' or '।' or '॥'
        || (text[at] is '.' or '!' or '?' or '…' && (at + 1 == text.Length || !char.IsLetterOrDigit(text[at + 1])));

    internal static bool HasCase(string text) => text.Any(static c => char.IsUpper(c) || char.IsLower(c));

    // ---- spaces and lines ----

    /// <summary>
    /// One space where there were several, none at the ends of lines, and no more than one
    /// empty line. Spaces at the start of a line go too, so this is not for a program.
    /// </summary>
    internal static string TidySpaces(string text)
    {
        var made = new StringBuilder(text.Length);
        var empty = 0;
        var any = false;

        foreach (var line in Lines(text))
        {
            var tidy = Squeeze(line);
            if (tidy.Length == 0)
            {
                empty++;
                continue;
            }

            if (any) made.Append(empty > 0 ? "\n\n" : "\n");
            made.Append(tidy);
            (any, empty) = (true, 0);
        }

        return made.ToString();
    }

    /// <summary>
    /// Undoes the line breaks of a PDF or an email: lines that follow each other become one,
    /// an empty line stays, and a line that begins like an item in a list stays on its own.
    /// </summary>
    internal static string JoinLines(string text)
    {
        var made = new StringBuilder(text.Length);
        var gap = false;

        foreach (var line in Lines(text))
        {
            var tidy = Squeeze(line);
            if (tidy.Length == 0)
            {
                gap = made.Length > 0;
                continue;
            }

            if (made.Length > 0)
            {
                if (gap) made.Append("\n\n");
                else if (IsListItem(tidy)) made.Append('\n');

                // "exam-" and "ple" are one word that was cut. "well-" and "Known" are not.
                else if (made.Length > 1 && made[^1] == '-' && char.IsLower(made[^2]) && char.IsLower(tidy[0])) made.Length--;
                else if (made[^1] == '\u00AD') made.Length--;
                else made.Append(' ');
            }

            made.Append(tidy);
            gap = false;
        }

        return made.ToString();
    }

    private static bool IsListItem(string line)
    {
        if (line[0] is '•' or '◦' or '▪' or '‣' or '●') return true;
        if (line.Length > 1 && line[0] is '-' or '*' or '–' && line.Length > 1 && line[1] == ' ') return true;

        var digits = 0;
        while (digits < line.Length && char.IsDigit(line[digits])) digits++;
        return digits is > 0 and < 4 && digits + 1 < line.Length && line[digits] is '.' or ')' && digits + 1 < line.Length && line[digits + 1] == ' ';
    }

    private static string Squeeze(string line)
    {
        var made = new StringBuilder(line.Length);
        foreach (var c in line)
        {
            // Invisible ones that come along from web pages. The two joiners stay: Hindi is spelt with them.
            if (c is '\u200B' or '\uFEFF') continue;
            if (!char.IsWhiteSpace(c)) made.Append(c);
            else if (made.Length > 0 && made[^1] != ' ') made.Append(' ');
        }

        return made.ToString().TrimEnd();
    }

    internal static string[] Lines(string text) => Plain(text).Split('\n');

    /// <summary>One sort of line break, whatever the program used, and without the mark that stands for a picture.</summary>
    internal static string Plain(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace('\v', '\n')
        .Replace('\u2028', '\n').Replace('\u2029', '\n').Replace("\uFFFC", "", StringComparison.Ordinal);

    // ---- around it ----

    /// <summary>Spaces and line breaks at the ends stay outside, because a double click often takes one along.</summary>
    internal static string Wrap(string text, string before, string after)
    {
        var from = 0;
        while (from < text.Length && char.IsWhiteSpace(text[from])) from++;
        var to = text.Length;
        while (to > from && char.IsWhiteSpace(text[to - 1])) to--;
        return from == to ? text : string.Concat(text.AsSpan(0, from), before, text.AsSpan(from, to - from), after + text[to..]);
    }

    // ---- how much of it ----

    internal readonly record struct Counts(int Words, int Characters, int WithoutSpaces, int Lines);

    /// <summary>
    /// Characters as a person counts them, so that कि is one and a flag is one. A word is
    /// whatever stands between spaces and has a letter or a figure in it.
    /// </summary>
    internal static Counts Count(string text)
    {
        var plain = Plain(text);
        int words = 0, characters = 0, spaces = 0;
        var inWord = false;

        foreach (var c in plain)
        {
            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord && char.IsLetterOrDigit(c)) (inWord, words) = (true, words + 1);
        }

        for (var left = plain.AsSpan(); left.Length > 0;)
        {
            var length = StringInfo.GetNextTextElementLength(left);
            if (left[0] != '\n')
            {
                characters++;
                if (char.IsWhiteSpace(left[0])) spaces++;
            }

            left = left[length..];
        }

        return new Counts(words, characters, characters - spaces, plain.Trim('\n').Length == 0 ? 0 : plain.Trim('\n').Split('\n').Length);
    }
}
