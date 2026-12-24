// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;

namespace Islet.Modules.Capture;

/// <summary>A word that was recognised, and where it was in the picture.</summary>
internal readonly record struct ReadWord(string Text, double Left, double Top, double Width, double Height)
{
    internal double Right => Left + Width;

    internal double Bottom => Top + Height;
}

/// <summary>A line of them, in reading order.</summary>
internal sealed record ReadLine(IReadOnlyList<ReadWord> Words)
{
    internal double Left => Words.Min(w => w.Left);

    internal double Right => Words.Max(w => w.Right);

    internal double Top => Words.Min(w => w.Top);

    internal double Bottom => Words.Max(w => w.Bottom);

    internal double Height => Bottom - Top;

    internal double Middle => (Top + Bottom) / 2;

    internal string Text => TextFlow.Spaced(Words.Select(w => w.Text));
}

/// <summary>
/// Turns lines on a screen into text. A line that ended only because the column did is
/// joined to the next one; a line that ended on purpose stays a line of its own.
///
/// The question asked is whether the first word of the next line would have fitted at the
/// end of this one. If it would, whoever wrote it broke the line deliberately.
/// </summary>
internal static class TextFlow
{
    /// <summary>
    /// The longest entry in a menu also fills its column. A pair of lines on their own is
    /// taken for a wrapped sentence only from this many characters.
    /// </summary>
    private const int SentenceLength = 25;

    internal static string Join(IReadOnlyList<ReadLine> lines, bool keepBreaks, bool rightToLeft = false)
    {
        var usable = lines.Where(l => l.Words.Count > 0).ToList();
        if (usable.Count == 0) return string.Empty;
        if (keepBreaks) return string.Join(Environment.NewLine, usable.Select(l => l.Text));

        var seen = rightToLeft ? usable.ConvertAll(Mirror) : usable;
        var pitch = TypicalPitch(seen);
        var gaps = new Gap[seen.Count - 1];
        for (var i = 0; i < gaps.Length; i++) gaps[i] = Between(seen, i, pitch);

        for (var i = 0; i < gaps.Length; i++)
        {
            if (gaps[i] != Gap.Wrapped) continue;

            var alone = (i == 0 || gaps[i - 1] != Gap.Wrapped) && (i == gaps.Length - 1 || gaps[i + 1] is not Gap.Wrapped);
            if (alone && usable[i].Text.Length < SentenceLength) gaps[i] = Gap.Line;
        }

        var text = new StringBuilder(usable[0].Text);

        for (var i = 0; i < gaps.Length; i++)
        {
            var next = usable[i + 1].Text;

            switch (gaps[i])
            {
                case Gap.Paragraph:
                    text.Append(Environment.NewLine).Append(Environment.NewLine);
                    break;
                case Gap.Line:
                    text.Append(Environment.NewLine);
                    break;
                default:
                    if (SplitByHyphen(text, next)) text.Length--;
                    else if (NeedsSpace(text[^1], next[0])) text.Append(' ');
                    break;
            }

            text.Append(next);
        }

        return text.ToString();
    }

    private enum Gap
    {
        Wrapped,
        Line,
        Paragraph,
    }

    private static Gap Between(List<ReadLine> lines, int index, double pitch)
    {
        var line = lines[index];
        var next = lines[index + 1];
        var height = Math.Max(line.Height, next.Height);
        var step = next.Middle - line.Middle;

        // Back up the page, or level with it: another column, or the next cell of a table.
        if (step < height * 0.5) return Gap.Line;
        if (step > pitch * 1.4 && step > height * 1.5) return Gap.Paragraph;

        // A heading over its text.
        if (height > Math.Min(line.Height, next.Height) * 1.8) return Gap.Line;

        if (StartsItem(next)) return Gap.Line;

        // An indented first line. Under a bullet the indent is only where its text goes on.
        if (next.Left > line.Left + (height * 1.2) && !StartsItem(line)) return Gap.Line;

        var edge = lines.Where(l => l.Left < line.Right && l.Right > line.Left).Max(l => l.Right);
        var needed = next.Words[0].Width + (height * 0.35);
        return line.Right + needed < edge - (height * 0.35) ? Gap.Line : Gap.Wrapped;
    }

    private static double TypicalPitch(List<ReadLine> lines)
    {
        var steps = new List<double>();
        for (var i = 0; i + 1 < lines.Count; i++)
        {
            var step = lines[i + 1].Middle - lines[i].Middle;
            if (step > lines[i].Height * 0.5) steps.Add(step);
        }

        // Too few to say what is usual, so go by the size of the letters.
        if (steps.Count < 3) return lines.Max(l => l.Height) * 1.6;

        steps.Sort();
        return steps[steps.Count / 2];
    }

    private static bool StartsItem(ReadLine line)
    {
        var first = line.Words[0].Text;
        if (first is "-" or "–" or "•" or "·" or "*" or "o" or "◦" or "▪" or "■" or "●" or "○" or "□" or "☐" or "✓") return true;
        if (first[0] is '•' or '●' or '▪' or '■') return true;

        // "1." and "12)" and "a)".
        return first.Length is 2 or 3 && first[^1] is '.' or ')' && (char.IsAsciiDigit(first[0]) || (first.Length == 2 && first[1] == ')'));
    }

    /// <summary>
    /// "recog-" and "nition" are one word. A hyphen somebody meant looks the same, so
    /// "well-" and "known" loses its own; that is what the text box is for.
    /// </summary>
    private static bool SplitByHyphen(StringBuilder text, string next) =>
        text.Length > 1 && text[^1] is '-' or '\u00AD' && char.IsLetter(text[^2]) && char.IsLower(next[0]);

    internal static string Spaced(IEnumerable<string> words)
    {
        var text = new StringBuilder();

        foreach (var word in words)
        {
            if (word.Length == 0) continue;
            if (text.Length > 0 && NeedsSpace(text[^1], word[0])) text.Append(' ');
            text.Append(word);
        }

        return text.ToString();
    }

    /// <summary>Chinese and Japanese are written without spaces, and recognition puts them in.</summary>
    private static bool NeedsSpace(char before, char after) => !(IsSpaceless(before) && IsSpaceless(after));

    private static bool IsSpaceless(char c) => c is
        (>= '\u3000' and <= '\u30FF') or (>= '\u3400' and <= '\u4DBF') or (>= '\u4E00' and <= '\u9FFF') or
        (>= '\uF900' and <= '\uFAFF') or (>= '\uFF00' and <= '\uFFEF');

    private static ReadLine Mirror(ReadLine line) =>
        new([.. line.Words.Select(w => w with { Left = -w.Right })]);
}
