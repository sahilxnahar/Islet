// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.TextReplace;

/// <summary>
/// Placeholders inside an expansion: today's date, the time, whatever is on the
/// clipboard, and where to leave the caret.
///
/// Static text covers most of what people want, but not the signature that should
/// carry today's date, the reply that should quote what you just copied, or the
/// template you always have to click back into the middle of. Espanso and
/// TextExpander both do this, and without it a list of fixed strings is the whole
/// feature.
///
/// Resolution happens on the injector's own thread, immediately before the text
/// goes in, for two reasons: the clipboard can only be read from an STA thread,
/// and it must be read BEFORE the paste overwrites it with the expansion itself.
///
/// An unknown placeholder is left exactly as written. Deleting it would silently
/// eat text the user meant to keep, and "{foo}" appearing in the output tells them
/// what went wrong far better than its absence would.
/// </summary>
internal static class Placeholders
{
    /// <summary>A cheap test so the common case never pays for the parser.</summary>
    public static bool Any(string text) => text.Contains('{', StringComparison.Ordinal);

    /// <summary>
    /// Resolves every placeholder. <paramref name="clipboard"/> is called at most
    /// once, and only if the text actually asks for it.
    /// </summary>
    /// <returns>
    /// The finished text, and how many characters from its end the caret belongs —
    /// 0 meaning "leave it where the text ends", which is the usual answer.
    /// </returns>
    public static (string Text, int CaretFromEnd) Expand(string text, Func<string> clipboard)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(clipboard);

        var now = DateTime.Now;
        var built = new System.Text.StringBuilder(text.Length + 32);

        string? clipboardText = null;
        var caret = -1;
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];

            if (c != '{') { built.Append(c); i++; continue; }

            // "{{" is how you write a brace you mean literally.
            if (i + 1 < text.Length && text[i + 1] == '{') { built.Append('{'); i += 2; continue; }

            var close = text.IndexOf('}', i + 1);
            if (close < 0) { built.Append(c); i++; continue; }

            var token = text[(i + 1)..close];
            var name = token;
            var argument = string.Empty;

            var colon = token.IndexOf(':', StringComparison.Ordinal);
            if (colon >= 0)
            {
                name = token[..colon];
                argument = token[(colon + 1)..];
            }

            // A day offset rides on the name: {date+1}, {date-7:dddd}.
            var offset = 0;
            var sign = name.IndexOfAny(['+', '-']);
            if (sign > 0 &&
                int.TryParse(name.AsSpan(sign), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days))
            {
                offset = days;
                name = name[..sign];
            }

            switch (name.Trim().ToLowerInvariant())
            {
                case "cursor":
                    // Only the first one counts; a second would be ambiguous.
                    if (caret < 0) caret = built.Length;
                    break;

                case "clipboard":
                    clipboardText ??= clipboard();
                    built.Append(clipboardText);
                    break;

                case "date":
                    built.Append(Format(now.AddDays(offset), argument, "d"));
                    break;

                case "time":
                    built.Append(Format(now.AddDays(offset), argument, "t"));
                    break;

                default:
                    // Not ours. Put it back exactly as it was written.
                    built.Append(text, i, close - i + 1);
                    break;
            }

            i = close + 1;
        }

        var finished = built.ToString();
        return (finished, caret < 0 ? 0 : finished.Length - caret);
    }

    private static string Format(DateTime when, string pattern, string fallback)
    {
        var format = string.IsNullOrWhiteSpace(pattern) ? fallback : pattern;

        try
        {
            return when.ToString(format, CultureInfo.CurrentCulture);
        }
        catch (FormatException)
        {
            // A bad format string is the user's typo, not a reason to lose the
            // expansion. Fall back rather than throw on the injector thread.
            return when.ToString(fallback, CultureInfo.CurrentCulture);
        }
    }
}
