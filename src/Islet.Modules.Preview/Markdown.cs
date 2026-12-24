// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;

namespace Islet.Modules.Preview;

internal enum BlockKind
{
    Paragraph,
    Heading,
    Item,
    Quote,
    Code,
    Line,
    Table,
}

[Flags]
internal enum Looks
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Code = 4,
    Struck = 8,

    /// <summary>Drawn as a link and does nothing: a preview never opens anything.</summary>
    Link = 16,
}

/// <param name="Address">Where a link would go, for the person to see before they open the file.</param>
internal readonly record struct Piece(string Text, Looks Looks, string Address = "");

/// <param name="Level">How deep: of a heading, or of a list inside a list.</param>
/// <param name="Mark">What stands before an item: a dot, a number or a box.</param>
internal sealed record Block(BlockKind Kind, IReadOnlyList<Piece> Pieces, int Level = 0, string Mark = "")
{
    /// <summary>For a table: rows of cells, the first of them the names.</summary>
    public IReadOnlyList<string[]> Cells { get; init; } = [];
}

/// <summary>
/// Enough of Markdown to read a document by. Pictures are named and not fetched, HTML is shown
/// as it is written, and links lead nowhere.
/// </summary>
internal static class Markdown
{
    private const int MostBlocks = 5000;

    internal static List<Block> Read(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var blocks = new List<Block>();
        var paragraph = new StringBuilder();
        var i = 0;

        // The settings some programs write at the top.
        if (lines[0].TrimEnd() == "---" && Array.FindIndex(lines, 1, static l => l.TrimEnd() is "---" or "...") is > 0 and < 40 and var end) i = end + 1;

        for (; i < lines.Length && blocks.Count < MostBlocks; i++)
        {
            var line = lines[i].Length > TextFile.LongestLine ? lines[i][..TextFile.LongestLine] : lines[i];
            var trimmed = line.Trim();

            if (trimmed.Length == 0)
            {
                Flush();
                continue;
            }

            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                Flush();
                var fence = trimmed[..3];
                var code = new StringBuilder();
                while (++i < lines.Length && !lines[i].TrimStart().StartsWith(fence, StringComparison.Ordinal))
                    if (code.Length < 100_000) code.Append(lines[i].Replace("\t", "    ", StringComparison.Ordinal)).Append('\n');
                blocks.Add(new Block(BlockKind.Code, [new Piece(code.ToString().TrimEnd('\n'), Looks.Code)]));
                continue;
            }

            var hashes = trimmed.TakeWhile(static c => c == '#').Count();
            if (hashes is > 0 and <= 6 && (trimmed.Length == hashes || trimmed[hashes] == ' '))
            {
                Flush();
                blocks.Add(new Block(BlockKind.Heading, Inline(trimmed[hashes..].Trim().TrimEnd('#').TrimEnd()), hashes));
                continue;
            }

            // A line of === or --- under a sentence makes that a heading.
            if (paragraph.Length > 0 && trimmed.Trim(trimmed[0]).Length == 0 && trimmed[0] is '=' or '-' && paragraph.Length > 0 && trimmed.Length >= 2)
            {
                var heading = paragraph.ToString();
                paragraph.Clear();
                blocks.Add(new Block(BlockKind.Heading, Inline(heading), trimmed[0] == '=' ? 1 : 2));
                continue;
            }

            var bare = trimmed.Replace(" ", "", StringComparison.Ordinal);
            if (bare.Length >= 3 && bare[0] is '-' or '*' or '_' && bare.Trim(bare[0]).Length == 0 && bare.Length >= 3)
            {
                Flush();
                blocks.Add(new Block(BlockKind.Line, []));
                continue;
            }

            if (trimmed.Contains('|', StringComparison.Ordinal) && i + 1 < lines.Length && IsRule(lines[i + 1]))
            {
                Flush();
                var rows = new List<string[]> { Cells(trimmed) };
                for (i += 2; i < lines.Length && lines[i].Contains('|', StringComparison.Ordinal) && rows.Count < 200; i++) rows.Add(Cells(lines[i].Trim()));
                i--;
                blocks.Add(new Block(BlockKind.Table, []) { Cells = rows });
                continue;
            }

            if (trimmed[0] == '>')
            {
                Flush();
                blocks.Add(new Block(BlockKind.Quote, Inline(trimmed.TrimStart('>', ' '))));
                continue;
            }

            if (Item(line) is { } item)
            {
                Flush();
                blocks.Add(item);
                continue;
            }

            if (paragraph.Length > 0) paragraph.Append(' ');
            paragraph.Append(trimmed);

            // Two spaces at the end, or a backslash, ask for a new line.
            if (line.EndsWith("  ", StringComparison.Ordinal) || line.EndsWith('\\')) Flush();
        }

        Flush();
        return blocks;

        void Flush()
        {
            if (paragraph.Length == 0) return;
            blocks.Add(new Block(BlockKind.Paragraph, Inline(paragraph.ToString().TrimEnd('\\'))));
            paragraph.Clear();
        }
    }

    private static Block? Item(string line)
    {
        var start = 0;
        var indent = 0;
        for (; start < line.Length && line[start] is ' ' or '\t'; start++) indent += line[start] == '\t' ? 4 : 1;

        var rest = line.AsSpan(start);
        var digits = 0;
        while (digits < rest.Length && digits < 6 && char.IsAsciiDigit(rest[digits])) digits++;
        var length = rest is ['-' or '*' or '+', ' ', ..] ? 1 : digits > 0 && rest.Length > digits + 1 && rest[digits] is '.' or ')' && rest[digits + 1] == ' ' ? digits + 1 : 0;
        if (length == 0) return null;

        var mark = length == 1 ? "•" : rest[..length].ToString();
        var text = rest[length..].TrimStart();
        start = 0;
        if (text.StartsWith("[ ] ")) (mark, start) = ("☐", 4);
        else if (text.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase)) (mark, start) = ("☑", 4);
        return new Block(BlockKind.Item, Inline(text[start..].ToString()), Math.Min(indent / 2, 6), mark);
    }

    private static bool IsRule(string line)
    {
        var bare = line.Trim();
        return bare.Contains('-', StringComparison.Ordinal) && bare.Contains('|', StringComparison.Ordinal) && bare.All(static c => c is '|' or '-' or ':' or ' ');
    }

    private static string[] Cells(string line) =>
        [.. line.Trim().Trim('|').Replace("\\|", "\u0001", StringComparison.Ordinal).Split('|').Take(20)
            .Select(static c => string.Concat(Inline(c.Trim().Replace('\u0001', '|')).Select(static p => p.Text)))];

    /// <summary>Bold, italic, code and links inside a line. A mark with no partner is shown as it is.</summary>
    internal static List<Piece> Inline(string text)
    {
        var pieces = new List<Piece>();
        var plain = new StringBuilder();
        var style = Looks.None;
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && char.IsPunctuation(text[i + 1]))
            {
                plain.Append(text[i + 1]);
                i += 2;
            }
            else if (c == '`' && text.IndexOf('`', i + 1) is > 0 and var tick)
            {
                Flush();
                pieces.Add(new Piece(text[(i + 1)..tick], Looks.Code));
                i = tick + 1;
            }
            else if ((c == '[' || (c == '!' && i + 1 < text.Length && text[i + 1] == '[')) && Link(text, c == '!' ? i + 1 : i) is var (name, address, after))
            {
                Flush();
                pieces.Add(c == '!'
                    ? new Piece(name.Length > 0 ? Tr($"[picture: {name}]") : Tr("[picture]"), Looks.Italic, address)
                    : new Piece(string.Concat(Inline(name).Select(static p => p.Text)), style | Looks.Link, address));
                i = after;
            }
            else if (c == '~' && Doubled('~') && Toggles(Looks.Struck, "~~"))
            {
                i += 2;
            }
            else if (c is '*' or '_' && Doubled(c) && Toggles(Looks.Bold, new string(c, 2)))
            {
                i += 2;
            }
            else if (c is '*' or '_' && !Doubled(c) && (c == '*' || !InsideAWord()) && Toggles(Looks.Italic, c.ToString()))
            {
                i++;
            }
            else
            {
                plain.Append(c);
                i++;
            }
        }

        Flush();
        return pieces;

        bool Doubled(char c) => i + 1 < text.Length && text[i + 1] == c;

        bool InsideAWord() => i > 0 && i + 1 < text.Length && char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i + 1]);

        // Off if it is on, and on if there is one further along to switch it off.
        bool Toggles(Looks what, string mark)
        {
            var next = i + mark.Length;
            if ((style & what) == 0 && (next >= text.Length || text[next] == ' ' || text.IndexOf(mark, next, StringComparison.Ordinal) < 0)) return false;
            Flush();
            style ^= what;
            return true;
        }

        void Flush()
        {
            if (plain.Length == 0) return;
            pieces.Add(new Piece(plain.ToString(), style));
            plain.Clear();
        }
    }

    /// <summary>[name](address), from the bracket on.</summary>
    private static (string Name, string Address, int After)? Link(string text, int at)
    {
        var depth = 0;
        for (var i = at; i < text.Length; i++)
        {
            if (text[i] == '[') depth++;
            if (text[i] != ']' || --depth > 0) continue;
            if (i + 1 >= text.Length || text[i + 1] != '(') return null;
            var close = text.IndexOf(')', i + 2);
            return close < 0 ? null : (text[(at + 1)..i], text[(i + 2)..close].Split(' ')[0].Trim('<', '>'), close + 1);
        }

        return null;
    }
}
