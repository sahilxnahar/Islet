// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Islet.Core.Languages;

/// <summary>
/// What the compiler turns the <c>$"…"</c> in <see cref="Words.Tr(Sentence, string?)"/>
/// into, in place of a finished string.
///
/// A finished string is too late: "A 25-minute break" cannot be looked up, "A … -minute
/// break" can. The compiler prefers this over <c>string</c> for anything with a value in
/// it, which is why the same <c>Tr(</c> does for both.
///
/// In English it is the handler every other interpolated string uses, and costs the same.
/// </summary>
[InterpolatedStringHandler]
public ref struct Sentence
{
    /// <summary>
    /// Stands where a value goes, followed by a character that says which. It is Unicode's
    /// own "an object goes here", and no sentence has one in it.
    /// </summary>
    internal const char Hole = '\uFFFC';

    /// <summary>Value 0 is a digit, so that a pattern can be read in a debugger.</summary>
    internal const char FirstValue = '0';

    private DefaultInterpolatedStringHandler _english;
    private readonly StringBuilder? _pattern;
    private readonly List<string>? _values;

    public Sentence(int literalLength, int formattedCount)
    {
        if (LanguageChoice.Spoken is null)
        {
            _english = new DefaultInterpolatedStringHandler(literalLength, formattedCount);
            return;
        }

        _pattern = new StringBuilder(literalLength + (2 * formattedCount));
        _values = new List<string>(formattedCount);
    }

    /// <summary>False in English, when there is nothing to look up and the string is already made.</summary>
    internal readonly bool IsPattern => _pattern is not null;

    public void AppendLiteral(string value)
    {
        if (_pattern is null) _english.AppendLiteral(value);
        else _pattern.Append(value);
    }

    public void AppendFormatted<T>(T value) => AppendFormatted(value, 0, null);

    public void AppendFormatted<T>(T value, string? format) => AppendFormatted(value, 0, format);

    public void AppendFormatted<T>(T value, int alignment) => AppendFormatted(value, alignment, null);

    public void AppendFormatted<T>(T value, int alignment, string? format)
    {
        if (_pattern is null)
        {
            _english.AppendFormatted(value, alignment, format);
            return;
        }

        // Formatted exactly as it would have been in English, with the region Windows is
        // set to. The language only decides the words round it.
        var one = new DefaultInterpolatedStringHandler(0, 1, CultureInfo.CurrentCulture);
        one.AppendFormatted(value, alignment, format);

        _pattern.Append(Hole).Append((char)(FirstValue + _values!.Count));
        _values.Add(one.ToStringAndClear());
    }

    internal string English() => _english.ToStringAndClear();

    internal readonly string Pattern() => _pattern!.ToString();

    /// <summary>Puts the values where a pattern asks for them.</summary>
    internal readonly string Fill(string pattern)
    {
        if (!pattern.Contains(Hole, StringComparison.Ordinal)) return pattern;

        var filled = new StringBuilder(pattern.Length + 32);

        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] != Hole || i + 1 == pattern.Length)
            {
                filled.Append(pattern[i]);
                continue;
            }

            var which = pattern[++i] - FirstValue;
            if (which >= 0 && which < _values!.Count) filled.Append(_values[which]);
        }

        return filled.ToString();
    }
}
