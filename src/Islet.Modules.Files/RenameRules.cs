// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Islet.Modules.Files;

internal enum Place { None, Before, After }

internal enum DateSource { Changed, Created, Taken, TakenOrChanged }

internal enum LetterCase { Keep, Lower, Upper, Title, Sentence }

internal enum ExtensionChange { Keep, Lower, Upper, Replace }

/// <summary>
/// How a name is made from the old one. The steps always run in this order: the new name
/// if there is one, find and replace, letter case, the date, the number, the extension.
/// </summary>
internal sealed record RenameRules
{
    /// <summary>A regular expression can be written that never finishes. This one stops.</summary>
    private static readonly TimeSpan PatternLimit = TimeSpan.FromMilliseconds(250);

    /// <summary>Used instead of the old name, before the extension. Empty keeps the old one.</summary>
    internal string NewName { get; init; } = string.Empty;

    internal string Find { get; init; } = string.Empty;
    internal string Replace { get; init; } = string.Empty;
    internal bool UsePattern { get; init; }
    internal bool MatchCase { get; init; }

    internal LetterCase Case { get; init; }

    internal Place Date { get; init; }
    internal DateSource DateFrom { get; init; }
    internal string DateFormat { get; init; } = "yyyy-MM-dd";

    internal Place Number { get; init; }
    internal int NumberFrom { get; init; } = 1;
    internal int NumberStep { get; init; } = 1;
    internal int NumberDigits { get; init; } = 3;

    /// <summary>What goes between the name and a date or a number.</summary>
    internal string Separator { get; init; } = " ";

    internal ExtensionChange Extension { get; init; }
    internal string NewExtension { get; init; } = string.Empty;

    internal bool NeedsDate => Date != Place.None;

    /// <summary>
    /// The name without its extension, and the extension with its dot. A name that is only
    /// an extension, such as ".gitignore", is all name.
    /// </summary>
    internal static (string Stem, string Extension) Split(string name)
    {
        var extension = Path.GetExtension(name);
        return extension.Length == name.Length ? (name, string.Empty) : (name[..^extension.Length], extension);
    }

    /// <summary>What is wrong with the pattern, or null.</summary>
    internal string? PatternProblem()
    {
        if (!UsePattern || Find.Length == 0) return null;

        try
        {
            _ = Pattern();
            return null;
        }
        catch (ArgumentException ex)
        {
            return $"That pattern does not work: {ex.Message}";
        }
    }

    private Regex Pattern() => new(Find,
        MatchCase ? RegexOptions.CultureInvariant : RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, PatternLimit);

    /// <summary>
    /// The rules ready to use on many names. The function takes the old name, its place in
    /// the list and its date, and throws <see cref="RegexMatchTimeoutException"/> when the
    /// pattern runs away.
    /// </summary>
    internal Func<string, int, DateTime?, string> Compile()
    {
        var pattern = UsePattern && Find.Length > 0 ? Pattern() : null;

        return (name, index, date) =>
        {
            var (stem, extension) = Split(name);
            if (NewName.Length > 0) stem = NewName;

            if (pattern is not null) stem = pattern.Replace(stem, Replace);
            else if (Find.Length > 0)
                stem = stem.Replace(Find, Replace, MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

            stem = Recase(stem);

            if (date is { } when) stem = Join(stem, when.ToString(DateFormat, CultureInfo.InvariantCulture), Date);

            if (Number != Place.None)
            {
                var number = NumberFrom + ((long)index * NumberStep);
                stem = Join(stem, number.ToString("D" + NumberDigits, CultureInfo.InvariantCulture), Number);
            }

            return stem + Reextend(extension);
        };
    }

    private string Join(string stem, string part, Place place) => place switch
    {
        Place.None => stem,
        _ when stem.Length == 0 => part,
        Place.Before => part + Separator + stem,
        _ => stem + Separator + part,
    };

    private string Recase(string stem)
    {
        var words = CultureInfo.CurrentCulture.TextInfo;
        switch (Case)
        {
            case LetterCase.Lower: return words.ToLower(stem);
            case LetterCase.Upper: return words.ToUpper(stem);
            case LetterCase.Title: return words.ToTitleCase(words.ToLower(stem));
            case LetterCase.Sentence:
                var lower = words.ToLower(stem);
                var first = lower.AsSpan().IndexOfAnyExcept(' ', '_', '-');
                return first < 0 ? lower : lower[..first] + words.ToUpper(lower[first]) + lower[(first + 1)..];
            default: return stem;
        }
    }

    private string Reextend(string extension)
    {
        switch (Extension)
        {
            case ExtensionChange.Lower: return extension.ToLowerInvariant();
            case ExtensionChange.Upper: return extension.ToUpperInvariant();
            case ExtensionChange.Replace:
                var wanted = NewExtension.Trim().TrimStart('.');
                return wanted.Length == 0 ? string.Empty : "." + wanted;
            default: return extension;
        }
    }
}
