// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Unicode;

namespace Islet.Modules.Preview;

/// <summary>Text of any kind, from the first two megabytes of a file.</summary>
internal static class TextFile
{
    /// <summary>A line longer than this is one nobody wrote, and laying it out would take seconds.</summary>
    internal const int LongestLine = 2000;

    /// <summary>What names in an old zip file are written in.</summary>
    internal static Encoding Dos { get; } = CodePagesEncodingProvider.Instance.GetEncoding(437) ?? Encoding.Latin1;

    /// <summary>What Windows wrote text in before UTF-8, which depends on where it was bought.</summary>
    private static Encoding OfThisWindows =>
        CodePagesEncodingProvider.Instance.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage) ??
        CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;

    /// <summary>Null when it is not text.</summary>
    internal static Content? Load(Facts facts, Kind kind, CancellationToken stop)
    {
        using var stream = new LetGoStream(facts.Path, stop);
        var bytes = new byte[(int)Math.Min(stream.Length, Loader.MostText)];
        stream.ReadExactly(bytes);

        // A name that says it is text is believed further than one that says nothing.
        if (Read(bytes, cut: bytes.Length < stream.Length) is not { } text || (kind == Kind.Unknown && LooksLikeNoise(text)))
            return kind == Kind.Unknown ? null : Loader.Card(facts, Tr("This does not hold any text that Islet can read."));

        stop.ThrowIfCancellationRequested();
        var whole = bytes.Length == stream.Length;
        return kind switch
        {
            Kind.Markdown => new MarkdownContent(Markdown.Read(text)) { Note = whole ? "" : OnlyTheBeginning },
            Kind.Table when Table.Read(text, facts.Ending == ".csv" ? null : '\t', whole) is { } table => table,
            _ => Lines(text, kind == Kind.Code ? Highlighter.For(facts.Ending.Length > 0 ? facts.Ending : "." + facts.Name.ToLowerInvariant()) : null, whole),
        };
    }

    internal static string OnlyTheBeginning => Tr("This is only the beginning. Open it to see the rest.");

    private static TextContent Lines(string text, Highlighter? colours, bool whole)
    {
        var lines = new List<CodeLine>();
        var inside = 0;
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            if (lines.Count == Loader.MostLines)
            {
                whole = false;
                break;
            }

            var shown = line.Length > LongestLine ? string.Concat(line[..LongestLine], "…") : line.ToString();
            lines.Add(new CodeLine(shown.Replace("\t", "    ", StringComparison.Ordinal), lines.Count + 1));
            if (colours is not null) lines[^1] = lines[^1] with { Spans = colours.Colour(lines[^1].Text, ref inside) };
        }

        // The line break at the very end of a file does not begin another line.
        if (whole && lines.Count > 1 && lines[^1].Text.Length == 0) lines.RemoveAt(lines.Count - 1);

        return new TextContent(lines, colours is not null)
        {
            About = whole ? Plural(lines.Count, $"{lines.Count:N0} line", $"{lines.Count:N0} lines") : "",
            Note = whole ? "" : OnlyTheBeginning,
        };
    }

    /// <summary>
    /// By its mark if it has one, as UTF-8 if it holds up as that, and as what Windows used before
    /// if not. Null for something with zeros in it, which text does not have.
    /// </summary>
    /// <param name="cut">It is the beginning of something longer, so the last character may be half there.</param>
    internal static string? Read(ReadOnlySpan<byte> bytes, bool cut = false)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0, 0])) return Encoding.UTF32.GetString(bytes[4..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(bytes[2..]);

        if (bytes.Contains((byte)0))
        {
            // UTF-16 without a mark: ordinary letters have a zero for every second byte.
            var look = bytes[..Math.Min(bytes.Length, 4096)];
            int odd = 0, even = 0;
            for (var i = 0; i < look.Length; i++)
            {
                if (look[i] != 0) continue;
                if ((i & 1) == 1) odd++;
                else even++;
            }

            if (odd > look.Length * 2 / 5 && even < look.Length / 50) return Encoding.Unicode.GetString(bytes);
            if (even > look.Length * 2 / 5 && odd < look.Length / 50) return Encoding.BigEndianUnicode.GetString(bytes);
            return null;
        }

        if (cut)
        {
            // Back to before the last character that was begun.
            var end = bytes.Length;
            for (var back = 1; back <= 4 && back <= end; back++)
            {
                if ((bytes[end - back] & 0xC0) == 0x80) continue;
                if (bytes[end - back] >= 0xC0) bytes = bytes[..(end - back)];
                break;
            }
        }

        return Utf8.IsValid(bytes) ? Encoding.UTF8.GetString(bytes) : OfThisWindows.GetString(bytes);
    }

    /// <summary>Control characters, for a file whose name says nothing.</summary>
    private static bool LooksLikeNoise(string text)
    {
        var look = text.AsSpan(0, Math.Min(text.Length, 4096));
        var odd = 0;
        foreach (var c in look)
            if (c is < ' ' and not ('\t' or '\r' or '\n' or '\f' or '\x1b') or '\uFFFD' or (>= '\x7F' and < '\xA0')) odd++;
        return odd > look.Length / 100;
    }
}

/// <summary>Files of values with commas between them, or whatever else is.</summary>
internal static class Table
{
    private const int MostColumns = 60;

    /// <param name="separator">Null to find out, because a spreadsheet in half of Europe writes semicolons.</param>
    internal static TableContent? Read(string text, char? separator, bool whole)
    {
        var between = separator ?? Guess(text);
        var rows = new List<string[]>();
        var columns = 0;
        var wide = false;
        var at = 0;

        while (at < text.Length && rows.Count <= Loader.MostRows)
        {
            var cells = Row(text, between, ref at);
            if (cells is [""] ) continue;
            wide |= cells.Count > MostColumns;
            if (cells.Count > MostColumns) cells.RemoveRange(MostColumns, cells.Count - MostColumns);
            columns = Math.Max(columns, cells.Count);
            rows.Add([.. cells]);
        }

        if (rows.Count == 0 || columns == 0) return null;

        // Cut off halfway through its last line.
        if (!whole && rows.Count > 1) rows.RemoveAt(rows.Count - 1);
        var more = !whole || rows.Count > Loader.MostRows || at < text.Length;

        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Length == columns) continue;
            var filled = new string[columns];
            Array.Fill(filled, "");
            rows[i].CopyTo(filled, 0);
            rows[i] = filled;
        }

        // Names of columns are neither empty nor numbers. Anything else gets A, B, C.
        var named = rows.Count > 1 && rows[0].All(static c => c.Trim().Length > 0 && !IsNumber(c));
        var header = named ? rows[0] : [.. Enumerable.Range(0, columns).Select(Letters)];
        if (named) rows.RemoveAt(0);

        var look = rows.Take(300).ToList();
        return new TableContent(
            header, rows,
            [.. Enumerable.Range(0, columns).Select(c => Math.Clamp(look.Select(r => r[c].Length).Append(header[c].Length).Max(), 3, 45))],
            [.. Enumerable.Range(0, columns).Select(c => look.Exists(r => r[c].Length > 0) && look.TrueForAll(r => r[c].Length == 0 || IsNumber(r[c])))])
        {
            About = more ? "" : Shape(rows.Count, columns),
            Note = more ? TextFile.OnlyTheBeginning : wide ? Tr($"Only the first {columns} columns are shown.") : "",
        };
    }

    private static string Shape(int rowCount, int columnCount)
    {
        var rows = Plural(rowCount, $"{rowCount:N0} row", $"{rowCount:N0} rows");
        var columns = Plural(columnCount, $"{columnCount} column", $"{columnCount} columns");
        return Tr($"{rows}, {columns}");
    }

    private static bool IsNumber(string cell) =>
        double.TryParse(cell.Trim().TrimEnd('%').TrimStart('$', '€', '£', '₹'), NumberStyles.Any, CultureInfo.InvariantCulture, out _);

    private static string Letters(int column) => column < 26 ? $"{(char)('A' + column)}" : $"{(char)('A' + (column / 26) - 1)}{(char)('A' + (column % 26))}";

    /// <summary>
    /// The one that comes up most outside quotation marks. The first line counts for most: it is
    /// usually names, and further down there are numbers like "1,5".
    /// </summary>
    private static char Guess(string text)
    {
        const string candidates = ",;\t|";
        var counts = new int[candidates.Length];
        var quoted = false;
        var lines = 0;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            else if (c == '\n' && !quoted && ++lines == 10) break;
            else if (!quoted && candidates.IndexOf(c, StringComparison.Ordinal) is >= 0 and var which) counts[which] += lines == 0 ? 1000 : 1;
        }

        return candidates[Array.IndexOf(counts, counts.Max())];
    }

    private static List<string> Row(string text, char between, ref int at)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        while (at < text.Length)
        {
            var c = text[at++];
            if (quoted)
            {
                if (c != '"') Add(c);
                else if (at < text.Length && text[at] == '"') Add(text[at++]);
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == between) Next();
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && at < text.Length && text[at] == '\n') at++;
                break;
            }
            else Add(c);
        }

        Next();
        return cells;

        void Add(char c)
        {
            if (cell.Length < 300) cell.Append(c is '\r' or '\n' or '\t' ? ' ' : c);
        }

        void Next()
        {
            cells.Add(cell.ToString());
            cell.Clear();
        }
    }
}
