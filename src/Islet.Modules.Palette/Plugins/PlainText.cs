// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;

namespace Islet.Modules.Palette.Plugins;

/// <summary>
/// Somebody else's words, made safe to put on a line of ours.
///
/// What goes is what could make a line look like something it is not: characters that turn
/// the direction of the text round, the private ones Windows' icon font draws its icons
/// with, ones that cannot be seen, and marks piled up until they cover the row above.
/// </summary>
internal static class PlainText
{
    /// <summary>As many as any living script puts on one letter.</summary>
    private const int MarksOnALetter = 4;

    /// <summary>Two that cannot be seen and are needed all the same: for Persian and Hindi, and in emoji.</summary>
    private const int NonJoiner = 0x200C, Joiner = 0x200D;

    /// <summary>One line and no longer than this. Empty if there would be nothing to see.</summary>
    public static string Line(string? text, int most)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var line = new StringBuilder(Math.Min(text.Length, most + 1));
        var (gap, marks, seen) = (false, 0, false);

        foreach (var rune in text.EnumerateRunes())
        {
            var kind = Rune.GetUnicodeCategory(rune);
            if (IsGap(rune, kind))
            {
                gap = seen;
                continue;
            }

            if (kind is UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate) continue;
            if (kind is UnicodeCategory.Format && rune.Value is not (NonJoiner or Joiner)) continue;

            var isMark = kind is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark;
            marks = isMark ? marks + 1 : 0;
            if (marks > MarksOnALetter) continue;

            // Not one of these to begin with. It would sit on whatever is in front of the line.
            if (!seen && (isMark || kind is UnicodeCategory.Format)) continue;

            if (line.Length + rune.Utf16SequenceLength + (gap ? 1 : 0) > most)
            {
                line.Append('…');
                break;
            }

            if (gap) line.Append(' ');
            line.Append(rune.ToString());
            (gap, seen) = (false, true);
        }

        return line.ToString();
    }

    /// <summary>A few are letters or signs as far as Unicode goes, and look like a space.</summary>
    private static bool IsGap(Rune rune, UnicodeCategory kind) =>
        kind is UnicodeCategory.Control or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        || rune.Value is 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800;
}
