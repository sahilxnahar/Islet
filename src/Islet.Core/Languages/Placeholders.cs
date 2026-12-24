// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;

namespace Islet.Core.Languages;

/// <summary>
/// <c>A {minutes}-minute break</c>, which is what a translator reads and writes, to and
/// from the numbered pattern <see cref="Sentence"/> makes while Islet runs.
///
/// The names are for people. The program only counts them, so renaming a variable in the
/// code does not lose a translation. A brace that is really a brace is written twice.
/// </summary>
internal static class Placeholders
{
    /// <summary>An English sentence: its pattern, and the name of each value in the order the code gives them.</summary>
    internal static (string Pattern, List<string> Names) ToPattern(string english)
    {
        var names = new List<string>();
        var pattern = Walk(english, name =>
        {
            names.Add(name);
            return names.Count - 1;
        });

        return (pattern ?? english, names);
    }

    /// <summary>A translation, in the numbers of the English it belongs to. Null if it names a value that is not there.</summary>
    internal static string? ToPattern(string translated, List<string> names) =>
        Walk(translated, name => names.IndexOf(name));

    /// <summary>The values a translation leaves out.</summary>
    internal static List<string> Missing(string translated, List<string> names)
    {
        var used = ToPattern(translated).Names;
        return [.. names.Distinct().Where(name => !used.Contains(name))];
    }

    /// <summary>The same text with its values called something else.</summary>
    internal static string Rename(string translated, List<string> from, List<string> to)
    {
        if (ToPattern(translated, from) is not { } pattern || from.Count != to.Count) return translated;

        var renamed = new StringBuilder(translated.Length);
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == Sentence.Hole) renamed.Append('{').Append(to[pattern[++i] - Sentence.FirstValue]).Append('}');
            else if (pattern[i] is '{' or '}') renamed.Append(pattern[i], 2);
            else renamed.Append(pattern[i]);
        }

        return renamed.ToString();
    }

    /// <summary>Text with nothing to insert, as it is written in a file.</summary>
    internal static string Escape(string text) =>
        text.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    private static string? Walk(string text, Func<string, int> number)
    {
        // Most sentences have neither, and are used as they are.
        if (text.AsSpan().IndexOfAny('{', '}') < 0) return text;

        var pattern = new StringBuilder(text.Length);

        for (var i = 0; i < text.Length; i++)
        {
            var letter = text[i];

            if (letter is '{' or '}' && i + 1 < text.Length && text[i + 1] == letter)
            {
                pattern.Append(letter);
                i++;
                continue;
            }

            if (letter != '{')
            {
                pattern.Append(letter);
                continue;
            }

            var end = text.IndexOf('}', i);
            if (end < 0) return null;

            var which = number(text[(i + 1)..end]);
            if (which < 0) return null;

            pattern.Append(Sentence.Hole).Append((char)(Sentence.FirstValue + which));
            i = end;
        }

        return pattern.ToString();
    }
}
