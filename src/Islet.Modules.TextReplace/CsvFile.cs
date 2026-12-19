// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text;

namespace Islet.Modules.TextReplace;

/// <summary>
/// RFC 4180 CSV, written by hand rather than taken from a package because the two
/// corner cases that matter here are specific: embedded newlines, for multi-line
/// expansions, and preserved trailing spaces, because several expansions end in a
/// space on purpose ("No problem ").
/// </summary>
public static class CsvFile
{
    /// <summary>
    /// Two columns when every row is plain, seven when any row carries rules. A
    /// list nobody has customised therefore stays a file a spreadsheet opens
    /// without five columns of defaults, and round-trips to the standalone app.
    /// </summary>
    public static string Write(IEnumerable<Replacement> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var list = rows as IList<Replacement> ?? [.. rows];
        var wide = false;

        foreach (var row in list)
        {
            if (row.IsPlain) continue;
            wide = true;
            break;
        }

        var text = new StringBuilder();
        text.Append(wide ? "shortcut,expands_to,enabled,case,mode,only_in,never_in\r\n"
                         : "shortcut,expands_to\r\n");

        foreach (var row in list)
        {
            text.Append(Quote(row.Trigger));
            text.Append(',');
            text.Append(Quote(row.Expansion));

            if (wide)
            {
                text.Append(',');
                text.Append(row.Enabled ? "yes" : "no");
                text.Append(',');
                text.Append(CaseToText(row.Case));
                text.Append(',');
                text.Append(ModeToText(row.Mode));
                text.Append(',');
                text.Append(Quote(row.OnlyInApps));
                text.Append(',');
                text.Append(Quote(row.NeverInApps));
            }

            text.Append("\r\n");
        }

        return text.ToString();
    }

    private static string CaseToText(CaseMode? mode) => mode switch
    {
        CaseMode.SmartCase => "smart",
        CaseMode.Verbatim => "verbatim",
        CaseMode.ExactOnly => "exact",
        _ => "",
    };

    private static string ModeToText(TriggerMode mode) => mode switch
    {
        TriggerMode.Immediate => "immediate",
        TriggerMode.Anywhere => "anywhere",
        _ => "word",
    };

    private static string Quote(string? field)
    {
        field ??= string.Empty;

        var needsQuotes = field.Contains('"', StringComparison.Ordinal)
                       || field.Contains(',', StringComparison.Ordinal)
                       || field.Contains('\n', StringComparison.Ordinal)
                       || field.Contains('\r', StringComparison.Ordinal)
                       || field.StartsWith(' ')
                       || field.EndsWith(' ');

        return needsQuotes
            ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : field;
    }

    /// <summary>
    /// Parses CSV text into rows of fields. Handles quoted fields containing commas,
    /// doubled quotes, and CR / LF / CRLF breaks both inside and outside quotes.
    /// </summary>
    public static List<List<string>> Parse(string? text)
    {
        var rows = new List<List<string>>();
        if (string.IsNullOrEmpty(text)) return rows;

        // Strip a UTF-8 BOM the reader may have left behind.
        if (text[0] == '﻿') text = text[1..];

        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var fieldWasQuoted = false;
        var rowHasContent = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else if (c == '\r')
                {
                    // Normalise CRLF inside a quoted field to LF, so a multi-line
                    // expansion does not pick up stray carriage returns when pasted.
                    if (i + 1 < text.Length && text[i + 1] == '\n') continue;
                    field.Append('\n');
                }
                else field.Append(c);

                continue;
            }

            if (c == '"' && field.Length == 0)
            {
                inQuotes = true;
                fieldWasQuoted = true;
                rowHasContent = true;
                continue;
            }

            if (c == ',')
            {
                row.Add(field.ToString());
                field.Clear();
                fieldWasQuoted = false;
                rowHasContent = true;
                continue;
            }

            if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Clear();
                if (rowHasContent || row.Count > 1 || row[0].Length > 0) rows.Add(row);
                row = [];
                fieldWasQuoted = false;
                rowHasContent = false;
                continue;
            }

            field.Append(c);
            rowHasContent = true;
        }

        if (field.Length > 0 || fieldWasQuoted || row.Count > 0)
        {
            row.Add(field.ToString());
            if (row.Exists(f => f.Length > 0)) rows.Add(row);
        }

        return rows;
    }

    /// <summary>
    /// Reads replacements from CSV text. Tolerates a header row in either of the
    /// usual spellings, or no header at all.
    /// </summary>
    public static List<Replacement> ReadReplacements(string? text, out int skipped)
    {
        skipped = 0;

        var result = new List<Replacement>();
        var rows = Parse(text);
        if (rows.Count == 0) return result;

        var start = 0;
        var columns = DefaultColumns;

        if (LooksLikeHeader(rows[0]))
        {
            start = 1;
            columns = MapColumns(rows[0]);
        }

        for (var i = start; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Count < 2) { skipped++; continue; }

            var trigger = Field(row, columns.Trigger).Trim();
            if (trigger.Length == 0) { skipped++; continue; }

            result.Add(new Replacement(
                trigger,
                Field(row, columns.Expansion),
                ParseEnabled(Field(row, columns.Enabled)),
                ParseCase(Field(row, columns.Case)),
                ParseMode(Field(row, columns.Mode)),
                NullIfBlank(Field(row, columns.OnlyIn)),
                NullIfBlank(Field(row, columns.NeverIn))));
        }

        return result;
    }

    /// <summary>
    /// Which CSV column holds what. -1 means the column is absent, which is the
    /// normal case for a two-column list and for every file the standalone app
    /// ever wrote.
    /// </summary>
    private readonly record struct ColumnMap(
        int Trigger, int Expansion, int Enabled, int Case, int Mode, int OnlyIn, int NeverIn);

    private static ColumnMap DefaultColumns => new(0, 1, 2, 3, 4, 5, 6);

    private static ColumnMap MapColumns(List<string> header)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < header.Count; i++)
        {
            var name = header[i].Trim();
            if (name.Length > 0 && !map.ContainsKey(name)) map[name] = i;
        }

        return new ColumnMap(
            Column(map, 0, "shortcut", "replace", "trigger", "abbreviation", "phrase"),
            Column(map, 1, "expands_to", "with", "expansion", "replacement", "expanded"),
            Column(map, -1, "enabled", "on", "active"),
            Column(map, -1, "case"),
            Column(map, -1, "mode", "when", "fires"),
            Column(map, -1, "only_in", "only in", "onlyin"),
            Column(map, -1, "never_in", "never in", "neverin"));
    }

    private static int Column(Dictionary<string, int> map, int fallback, params string[] names)
    {
        foreach (var name in names)
        {
            if (map.TryGetValue(name, out var index)) return index;
        }

        return fallback;
    }

    private static string Field(List<string> row, int index) =>
        index >= 0 && index < row.Count ? row[index] : string.Empty;

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Absent or unreadable means on: a row is only off if it says so.</summary>
    private static bool ParseEnabled(string value)
    {
        var text = value.Trim();
        if (text.Length == 0) return true;

        return !(text.Equals("no", StringComparison.OrdinalIgnoreCase)
              || text.Equals("false", StringComparison.OrdinalIgnoreCase)
              || text.Equals("off", StringComparison.OrdinalIgnoreCase)
              || text.Equals("0", StringComparison.Ordinal));
    }

    /// <summary>Blank means "follow the global setting", which is not the same as SmartCase.</summary>
    private static CaseMode? ParseCase(string value)
    {
        var text = value.Trim();

        if (text.Equals("smart", StringComparison.OrdinalIgnoreCase)) return CaseMode.SmartCase;
        if (text.Equals("verbatim", StringComparison.OrdinalIgnoreCase)) return CaseMode.Verbatim;
        if (text.Equals("exact", StringComparison.OrdinalIgnoreCase)) return CaseMode.ExactOnly;

        return null;
    }

    private static TriggerMode ParseMode(string value)
    {
        var text = value.Trim();

        if (text.Equals("immediate", StringComparison.OrdinalIgnoreCase)
         || text.Equals("instant", StringComparison.OrdinalIgnoreCase)) return TriggerMode.Immediate;

        if (text.Equals("anywhere", StringComparison.OrdinalIgnoreCase)) return TriggerMode.Anywhere;

        return TriggerMode.WordBoundary;
    }

    /// <summary>
    /// Whether the first row names columns rather than holding data. The ordered
    /// test comes first and is the original one; the unordered fallback is what
    /// lets the rule columns appear in any order, which they will as soon as
    /// anybody edits the file in a spreadsheet.
    /// </summary>
    private static bool LooksLikeHeader(List<string> row)
    {
        if (row.Count < 2) return false;

        if (IsTriggerName(row[0]) && IsExpansionName(row[1])) return true;

        var hasTrigger = false;
        var hasExpansion = false;

        foreach (var cell in row)
        {
            if (IsTriggerName(cell)) hasTrigger = true;
            else if (IsExpansionName(cell)) hasExpansion = true;
        }

        return hasTrigger && hasExpansion;
    }

    private static bool IsTriggerName(string cell) =>
        cell.Trim().ToUpperInvariant()
            is "SHORTCUT" or "REPLACE" or "TRIGGER" or "ABBREVIATION" or "PHRASE";

    private static bool IsExpansionName(string cell) =>
        cell.Trim().ToUpperInvariant()
            is "EXPANDS_TO" or "WITH" or "EXPANSION" or "REPLACEMENT" or "EXPANDED";

    public static List<Replacement> ReadFile(string path, out int skipped) =>
        ReadReplacements(ReadAllTextDetectEncoding(path), out skipped);

    /// <summary>
    /// Reads a text file, honouring a byte-order mark and otherwise assuming UTF-8.
    /// It matters here: expansions contain Devanagari and emoji, and reading a UTF-8
    /// file as the system codepage would silently mangle them.
    /// </summary>
    public static string ReadAllTextDetectEncoding(string path)
    {
        var bytes = File.ReadAllBytes(path);

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        return new UTF8Encoding(false).GetString(bytes);
    }
}
