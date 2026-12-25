// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;

namespace Islet.Modules.Upkeep;

/// <summary>One row of <c>winget upgrade</c>.</summary>
internal sealed record WingetUpgrade(
    string Name,
    string Id,
    string CurrentVersion,
    string AvailableVersion,
    string Source)
{
    /// <summary>
    /// True when winget cut the id short to fit the column, so it ends in an
    /// ellipsis. An id like that cannot be passed to <c>--id</c>: it would match
    /// nothing, or worse, something else. The page shows the row and refuses to
    /// tick it rather than pretending.
    /// </summary>
    internal bool IdIsTruncated => Id.EndsWith('\u2026');

    /// <summary>
    /// winget prints a second table for packages it will not upgrade as part of a
    /// batch — usually because the installed version cannot be worked out.
    /// </summary>
    internal bool RequiresExplicitTargeting { get; init; }

    internal bool VersionIsUnknown =>
        CurrentVersion.Length == 0 ||
        CurrentVersion.Equals("Unknown", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// One row of <c>winget list</c>. <c>Source</c> is empty for a package winget
/// found in the registry rather than in one of its sources, which is most of them.
/// </summary>
internal sealed record WingetInstalled(string Name, string Id, string Version, string Source)
{
    /// <summary>
    /// True when winget cut the id short to fit the column. Such an id is shown and
    /// never passed back to winget, where it would match nothing — or something else.
    /// </summary>
    internal bool IdIsTruncated => Id.EndsWith('\u2026');
}

/// <summary>Everything a parse of one winget run produced, including what it could not read.</summary>
internal sealed record WingetUpgradeList(
    IReadOnlyList<WingetUpgrade> Upgrades,
    int UnreadableRows)
{
    internal static WingetUpgradeList Empty => new([], 0);
}

/// <summary>
/// Reading <c>winget upgrade</c>, defensively.
///
/// There is no machine-readable way to ask this question on this version. That was
/// checked rather than assumed, on winget 1.30.320:
///
///   * <c>winget upgrade</c> and <c>winget list</c> have no <c>--output</c>,
///     <c>--json</c> or <c>--format</c>. Only <c>--output-locale</c>, which is
///     about language.
///   * <c>winget dscv3 package --get</c> <em>does</em> emit JSON, and this module
///     uses it (see <see cref="WingetRunner"/>) — but it answers "what version of
///     this one package is installed", not "what has an upgrade". It cannot
///     enumerate, and it does not know the available version.
///   * <c>winget export</c> writes JSON of what is installed, with no available
///     versions in it.
///   * The <c>Microsoft.WinGet.Client</c> PowerShell module returns objects, and is
///     not installed here. Shelling out to PowerShell to avoid parsing a table is
///     a worse trade than parsing the table.
///
/// So: the table. Its column widths move with the content, its header is translated
/// on a non-English Windows, and the format has changed between versions. The parse
/// therefore leans on structure rather than on words:
///
///   * The table is found by its rule — a line of nothing but hyphens — not by the
///     word "Name". The header is the line above it.
///   * Columns come from where the header's words start, so widths may be anything.
///   * Fields are matched by English header name when the header is English, and by
///     position otherwise. winget emits the columns in the same order in every
///     locale.
///   * When a value overflows its column — a long package name — the slice produces
///     an id with a space in it, which no winget id has. That row falls back to
///     reading from the right: source, available, version and id are all single
///     words, so whatever is left at the front is the name.
///   * A row that survives neither is counted, not guessed at. The page says how
///     many rows it could not read.
///   * A second table after the first is the "requires explicit targeting" list,
///     and its rows are marked. That is found structurally too, by there being a
///     second rule, so it works in any language.
/// </summary>
internal static class WingetTable
{
    private static readonly string[] NameHeaders = ["Name"];
    private static readonly string[] IdHeaders = ["Id"];
    private static readonly string[] VersionHeaders = ["Version"];
    private static readonly string[] AvailableHeaders = ["Available"];
    private static readonly string[] SourceHeaders = ["Source"];

    internal static WingetUpgradeList Parse(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return WingetUpgradeList.Empty;

        var lines = Clean(output);

        var upgrades = new List<WingetUpgrade>();
        var unreadable = 0;
        var tablesSeen = 0;

        for (var i = 0; i < lines.Count; i++)
        {
            if (!IsRule(lines[i])) continue;
            if (i == 0) continue;

            var header = lines[i - 1];
            var columns = ColumnsOf(header);
            if (columns.Count < 2) continue;

            tablesSeen++;

            // Anything after the first table is the list winget will not upgrade
            // without being pointed at each one by name.
            var explicitTargeting = tablesSeen > 1;

            var row = i + 1;
            while (row < lines.Count)
            {
                var line = lines[row];
                if (line.Trim().Length == 0) break;
                if (IsRule(line)) break;

                var parsed = ParseRow(line, columns);
                if (parsed is null)
                {
                    if (LooksLikeAFailedRow(line, columns)) { unreadable++; row++; continue; }
                    break;
                }

                upgrades.Add(parsed with { RequiresExplicitTargeting = explicitTargeting });
                row++;
            }

            i = row - 1;
        }

        return new WingetUpgradeList(upgrades, unreadable);
    }

    /// <summary>
    /// Reads <c>winget list</c>, which is the same table with a different job.
    ///
    /// Two differences from <see cref="Parse"/> matter. The Available column is
    /// usually empty here, so the trick that rejects winget's trailing
    /// "3 upgrades available." sentence — requiring a version-shaped token beside
    /// the id — has to lean on the Version column instead. And the Source column is
    /// empty for everything winget found in the registry rather than in a source,
    /// which is most of a normal machine: those rows are real and are kept, they
    /// just cannot be uninstalled through winget by id.
    /// </summary>
    internal static List<WingetInstalled> ParseList(string? output)
    {
        var installed = new List<WingetInstalled>();
        if (string.IsNullOrWhiteSpace(output)) return installed;

        var lines = Clean(output);

        for (var i = 0; i < lines.Count; i++)
        {
            if (!IsRule(lines[i])) continue;
            if (i == 0) continue;

            var columns = ColumnsOf(lines[i - 1]);
            if (columns.Count < 2) continue;

            var named = columns.Any(c => Matches(c.Header, IdHeaders));

            var row = i + 1;
            while (row < lines.Count)
            {
                var line = lines[row];
                if (line.Trim().Length == 0) break;
                if (IsRule(line)) break;

                var parsed = ParseInstalledRow(line, columns, named);
                if (parsed is null) break;

                installed.Add(parsed);
                row++;
            }

            i = row - 1;
        }

        return installed;
    }

    /// <summary>
    /// Reads <c>winget search</c>: a name, an id, a version and why it matched.
    ///
    /// Unlike the installed list, a row that cannot be read is skipped and counted
    /// rather than ending the table, because a version with no digit in it is
    /// ordinary here. And a row is only believed when the id starts exactly under
    /// its heading. winget pads by how wide a name looks, so one in Chinese or
    /// Japanese is short of characters and everything after it slides to the left:
    /// the cut then falls inside the id, and "VideoLAN.VLC" becomes "deoLAN.VLC",
    /// which looks like a package and is not the one that was asked for.
    /// </summary>
    internal static (List<WingetInstalled> Found, int Unreadable) ParseSearch(string? output)
    {
        var found = new List<WingetInstalled>();
        var unreadable = 0;
        if (string.IsNullOrWhiteSpace(output)) return (found, unreadable);

        var lines = Clean(output);
        var rule = lines.FindIndex(IsRule);
        if (rule < 1) return (found, unreadable);

        var columns = ColumnsOf(lines[rule - 1]);
        if (columns.Count < 3) return (found, unreadable);

        foreach (var line in lines.Skip(rule + 1))
        {
            // "<additional entries truncated due to result limit>"
            if (line.Trim().Length == 0 || line[0] is '<') break;

            var name = Slice(line, columns[0]);
            var id = Slice(line, columns[1]);
            var version = Slice(line, columns[2]);

            if (name.Length == 0 || version.Length == 0 || !StartsAt(line, columns[1]) ||
                !StartsAt(line, columns[2]) || !(AppList.IsPackageId(id) || id.EndsWith('\u2026')))
            {
                unreadable++;
                continue;
            }

            found.Add(new WingetInstalled(name, id, version, "winget"));
        }

        return (found, unreadable);
    }

    /// <summary>Whether a value begins where its heading does: a space before it and none at it.</summary>
    private static bool StartsAt(string line, Column column) =>
        column.Start > 0 && column.Start < line.Length &&
        line[column.Start] != ' ' && line[column.Start - 1] == ' ';

    private static WingetInstalled? ParseInstalledRow(string line, List<Column> columns, bool named)
    {
        string? name = null, id = null, version = null, source = null;

        for (var i = 0; i < columns.Count; i++)
        {
            var value = Slice(line, columns[i]);

            if (named)
            {
                if (Matches(columns[i].Header, NameHeaders)) name = value;
                else if (Matches(columns[i].Header, IdHeaders)) id = value;
                else if (Matches(columns[i].Header, VersionHeaders)) version = value;
                else if (Matches(columns[i].Header, SourceHeaders)) source = value;
            }
            else
            {
                switch (i)
                {
                    case 0: name = value; break;
                    case 1: id = value; break;
                    case 2: version = value; break;
                    case 4: source = value; break;
                    default: break;
                }
            }
        }

        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(id)) return null;

        // No package id has a space in it, in any source. One that does means the
        // columns have slipped and this row cannot be trusted.
        if (id.Contains(' ', StringComparison.Ordinal)) return null;

        // The sentence winget prints under the table slices into something
        // id-shaped. What it has nowhere is a version.
        if (!LooksLikeAVersion(version ?? string.Empty)) return null;

        return new WingetInstalled(name, id, version ?? string.Empty, source ?? string.Empty);
    }

    // ---- lines ----

    /// <summary>
    /// Strips what winget writes that is not output: the spinner, the progress bar,
    /// and the carriage returns it uses to draw them over themselves.
    /// </summary>
    internal static List<string> Clean(string output)
    {
        var lines = new List<string>();

        foreach (var raw in output.Replace("\r\n", "\n", StringComparison.Ordinal)
                                  .Split(['\n', '\r']))
        {
            var builder = new StringBuilder(raw.Length);
            foreach (var c in raw)
            {
                // Backspace is how the spinner erases itself; control characters
                // generally have no business in a table.
                if (c is '\b' or '\u0007') continue;
                if (char.IsControl(c) && c != '\t') continue;

                builder.Append(c == '\t' ? ' ' : c);
            }

            var line = builder.ToString().TrimEnd();
            if (IsProgressNoise(line)) continue;

            lines.Add(line);
        }

        return lines;
    }

    /// <summary>
    /// A line made of nothing but the characters winget draws progress with. The
    /// block characters arrive as themselves on a UTF-8 console and as mojibake on
    /// a code-page one, so both shapes are dropped.
    /// </summary>
    private static bool IsProgressNoise(string line)
    {
        if (line.Length == 0) return false;

        var meaningful = false;
        foreach (var c in line)
        {
            if (c is ' ' or '-' or '\\' or '|' or '/' or '%' or '.') continue;
            if (c is '\u2588' or '\u2591' or '\u2592' or '\u2593' or '\u25A0') continue;
            if (char.IsAsciiDigit(c)) continue;

            meaningful = true;
            break;
        }

        // A rule is all hyphens and must survive; it is handled before this is asked.
        return !meaningful && !IsRule(line) && line.Trim().Length > 0;
    }

    /// <summary>The line of hyphens under a table's header.</summary>
    internal static bool IsRule(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < 10) return false;

        foreach (var c in trimmed)
        {
            if (c != '-') return false;
        }

        return true;
    }

    // ---- columns ----

    internal sealed record Column(string Header, int Start, int End);

    /// <summary>
    /// Where each header word starts and ends. A header word may contain no space,
    /// which is true of every column winget prints in every locale it ships.
    /// </summary>
    internal static List<Column> ColumnsOf(string header)
    {
        var starts = new List<(string Word, int Start)>();

        var i = 0;
        while (i < header.Length)
        {
            if (char.IsWhiteSpace(header[i])) { i++; continue; }

            var start = i;
            while (i < header.Length && !char.IsWhiteSpace(header[i])) i++;

            starts.Add((header[start..i], start));
        }

        var columns = new List<Column>();
        for (var c = 0; c < starts.Count; c++)
        {
            var end = c + 1 < starts.Count ? starts[c + 1].Start : int.MaxValue;
            columns.Add(new Column(starts[c].Word, starts[c].Start, end));
        }

        return columns;
    }

    internal static string Slice(string line, Column column)
    {
        if (column.Start >= line.Length) return string.Empty;

        var end = Math.Min(column.End, line.Length);
        return line[column.Start..end].Trim();
    }

    // ---- rows ----

    private static WingetUpgrade? ParseRow(string line, List<Column> columns)
    {
        var byColumn = ByColumn(line, columns);
        if (byColumn is not null) return byColumn;

        return FromTheRight(line);
    }

    private static WingetUpgrade? ByColumn(string line, List<Column> columns)
    {
        string? name = null, id = null, version = null, available = null, source = null;

        var named = columns.Any(c => Matches(c.Header, IdHeaders));

        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var value = Slice(line, column);

            if (named)
            {
                if (Matches(column.Header, NameHeaders)) name = value;
                else if (Matches(column.Header, IdHeaders)) id = value;
                else if (Matches(column.Header, VersionHeaders)) version = value;
                else if (Matches(column.Header, AvailableHeaders)) available = value;
                else if (Matches(column.Header, SourceHeaders)) source = value;
            }
            else
            {
                // A translated header. winget keeps the order in every locale.
                switch (i)
                {
                    case 0: name = value; break;
                    case 1: id = value; break;
                    case 2: version = value; break;
                    case 3: available = value; break;
                    case 4: source = value; break;
                    default: break;
                }
            }
        }

        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) return null;

        // An id with a space in it means a value overflowed its column. No winget
        // package id contains a space, in any source, so this is a reliable tell
        // that the columns do not line up and the fallback should have this row.
        if (id.Contains(' ', StringComparison.Ordinal)) return null;

        // And the row must carry a version on offer. Without this, winget's own
        // summary line — "3 upgrades available." — slices into a name of
        // "3 upgrades availab" and an id of "le.", which has no space in it and is
        // otherwise indistinguishable from a package. It was, until this was run
        // against the real thing.
        if (string.IsNullOrEmpty(available) || !LooksLikeAVersion(available)) return null;

        return new WingetUpgrade(name, id, version ?? string.Empty, available, source ?? string.Empty);
    }

    /// <summary>
    /// The fallback, for a row whose columns do not line up.
    ///
    /// Everything except the name is a single word, so the row is read backwards
    /// from the end: source, available version, current version, id, and the rest is
    /// the name. The version-shaped test is what stops a sentence of prose — the
    /// "the following packages…" line, a warning, a stray log line — from being read
    /// as a package.
    /// </summary>
    private static WingetUpgrade? FromTheRight(string line)
    {
        var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 4) return null;

        string source, available, version, id;
        int nameEnd;

        if (LooksLikeAVersion(tokens[^1]))
        {
            // No source column on this row. winget leaves it blank for a package it
            // found installed but cannot trace back to a source.
            source = string.Empty;
            available = tokens[^1];
            version = tokens[^2];
            id = tokens[^3];
            nameEnd = tokens.Length - 3;
        }
        else
        {
            if (tokens.Length < 5) return null;
            if (!LooksLikeAVersion(tokens[^2]) || !LooksLikeAVersion(tokens[^3])) return null;

            source = tokens[^1];
            available = tokens[^2];
            version = tokens[^3];
            id = tokens[^4];
            nameEnd = tokens.Length - 4;
        }

        if (nameEnd <= 0) return null;
        if (id.Length == 0) return null;

        // An id is one word and has no spaces by construction here, but it should
        // also look like an id rather than like prose.
        if (!LooksLikeAnId(id)) return null;

        return new WingetUpgrade(
            string.Join(' ', tokens[..nameEnd]),
            id,
            version,
            available,
            source);
    }

    /// <summary>
    /// A version has a digit in it, or is winget's word for not knowing. Prose does
    /// not, which is the whole point.
    /// </summary>
    internal static bool LooksLikeAVersion(string token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        if (token.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) return true;
        if (token.Equals("&lt;", StringComparison.Ordinal)) return false;

        foreach (var c in token)
        {
            if (char.IsAsciiDigit(c)) return true;
        }

        return false;
    }

    /// <summary>
    /// A winget id is a dotted name, or an MSIX family name, or an ARP key — in
    /// every case a single word with no spaces, and in practice always containing a
    /// dot, a brace or an underscore. Prose tokens do not.
    /// </summary>
    internal static bool LooksLikeAnId(string token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        if (token.Contains(' ', StringComparison.Ordinal)) return false;

        foreach (var c in token)
        {
            if (c is '.' or '_' or '{' or '}') return true;
        }

        return false;
    }

    /// <summary>
    /// Whether a line that failed to parse was plausibly a row — so that it is
    /// counted and reported rather than quietly ending the table. A line is a
    /// candidate if it reaches the id column and starts hard against the left edge,
    /// the way every data row does and no summary line does.
    /// </summary>
    private static bool LooksLikeAFailedRow(string line, List<Column> columns)
    {
        if (line.Length == 0) return false;
        if (char.IsWhiteSpace(line[0])) return false;
        if (columns.Count < 2) return false;

        // Long enough to have reached the second column at all.
        if (line.Length <= columns[1].Start) return false;

        // A summary sentence ends in a full stop or a colon; a table row does not.
        var trimmed = line.TrimEnd();
        return !trimmed.EndsWith('.') && !trimmed.EndsWith(':');
    }

    private static bool Matches(string header, string[] known)
    {
        foreach (var candidate in known)
        {
            if (header.Equals(candidate, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}
