// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;

namespace Islet.Modules.Palette.Answers;

/// <summary>
/// The one question the palette asks: does what has been typed have an answer?
///
/// Asked on every keystroke, on the UI thread, about searches that nearly always have
/// none. So it is quick to say no, it never guesses, and it does not throw.
/// </summary>
internal static class Answering
{
    /// <summary>Longer than anybody types. A pasted page is not a sum.</summary>
    internal const int Longest = 200;

    /// <summary>
    /// The time zone this computer is in, read again. Windows changes it when a laptop
    /// lands somewhere, and .NET goes on answering with the first one it saw.
    /// </summary>
    public static void Refresh() => TimeZoneInfo.ClearCachedData();

    /// <summary>Null for an ordinary search.</summary>
    public static Answer? For(string query, Surroundings around)
    {
        if (query.Length > Longest) return null;

        var text = Tidied(query);

        // What the palette already does with a port, however much it looks like a number.
        if (text.StartsWith("port", StringComparison.Ordinal) || text.StartsWith(':')) return null;

        foreach (var asked in (string[])["what is ", "what's ", "whats ", "how much is ", "= ", "="])
        {
            if (!text.StartsWith(asked, StringComparison.Ordinal)) continue;
            text = text[asked.Length..];
            break;
        }

        if (text.Length == 0) return null;
        if (Generators.For(text) is { } made) return made;

        // Everything else that has an answer has a figure in it, or asks about a day or a time.
        if (text.Any(char.IsAsciiDigit))
        {
            if (Sums.For(text.TrimEnd('=', '?', ' '), around.Numbers) is { } sum) return sum;
            if (Units.For(text, around.Numbers) is { } converted) return converted;
        }
        else if (text.StartsWith("how many ", StringComparison.Ordinal))
        {
            // "how many seconds in a day", where the figure is the "a".
            if (Units.For(text, around.Numbers) is { } converted) return converted;
        }

        return Dates.For(text, around) ?? Zones.For(text, around);
    }

    /// <summary>The answer as a line in the palette. Null for an ordinary search.</summary>
    public static PaletteCommand? CommandFor(string query, Surroundings around)
    {
        if (For(query, around) is not { } answer) return null;

        return new PaletteCommand
        {
            Id = "answer",
            Title = answer.Title,
            Subtitle = answer.About + (answer is { Copy: null, Secret: null } ? "." : ". Enter copies it."),
            Glyph = answer.Glyph,
            KeptOutOfRecent = true,
            Run = () => Copy(answer, query),
        };
    }

    private static CommandOutcome Copy(Answer answer, string query)
    {
        if (answer.Secret is { } make)
        {
            return AnswerClipboard.Put(make(), isSecret: true)
                ? CommandOutcome.Say("Password copied. Clipboard history has been told to skip it.")
                : CommandOutcome.Say(Busy);
        }

        // A reason rather than an answer. There is nothing to copy, so stay put.
        if (answer.Copy is not { } text) return CommandOutcome.Search(query);

        return CommandOutcome.Say(AnswerClipboard.Put(text, isSecret: false) ? $"Copied {text}" : Busy);
    }

    private const string Busy = "Another program is using the clipboard. Nothing was copied.";

    private static string Tidied(string query)
    {
        var text = new StringBuilder(query.Length);
        foreach (var c in query)
        {
            var one = char.IsWhiteSpace(c) ? ' ' : char.ToLowerInvariant(c);
            if (one != ' ' || (text.Length > 0 && text[^1] != ' ')) text.Append(one);
        }

        return text.ToString().TrimEnd();
    }
}
