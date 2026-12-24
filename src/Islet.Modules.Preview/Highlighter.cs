// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Frozen;

namespace Islet.Modules.Preview;

internal enum Ink
{
    Plain,
    Word,
    Text,
    Remark,
    Number,
}

internal readonly record struct Span(int Start, int Length, Ink Ink);

/// <summary>One line of a file, and which parts of it to colour.</summary>
internal sealed record CodeLine(string Text, int Number)
{
    public IReadOnlyList<Span> Spans { get; init; } = [];
}

/// <summary>
/// Colours for code: words the language keeps for itself, text in quotation marks, remarks and
/// numbers. It knows families of languages and not languages, so it is now and then wrong about
/// a word, and never about what the file says.
/// </summary>
internal sealed class Highlighter
{
    private readonly string[] _remarks;
    private readonly (string Open, string Close)[] _blocks;
    private readonly string _quotes;
    private readonly FrozenSet<string> _words;
    private readonly bool _tags;

    private Highlighter(string words, string remarks, (string, string)[] blocks, string quotes = "\"'", bool anyCase = false, bool tags = false)
    {
        _words = words.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(anyCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        _remarks = remarks.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _blocks = blocks;
        _quotes = quotes;
        _tags = tags;
    }

    // Not translated: the words of programming languages.
    private const string CWords =
        "abstract as async await base bool break byte case catch char class const constexpr continue default delegate delete do double else enum event explicit " +
        "export extends extern false final finally float fn for foreach from func function goto if implements import in inline int interface internal is let lock " +
        "long mut namespace new null nullptr object operator out override package params private protected public readonly record ref return sealed short signed " +
        "sizeof static string struct super switch template this throw throws true try type typedef typeof uint ulong union unsafe unsigned use using var virtual " +
        "void volatile when where while with yield impl pub match mod trait self Self val fun def end then elif None True False and or not lambda pass raise except global nonlocal del";

    // Not translated, for the same reason.
    private const string ShellWords =
        "if then else elseif elif fi for foreach in do done while until case esac function return param begin process end try catch finally throw switch break " +
        "continue exit export local echo set call goto rem not exist true false null and or";

    // Not translated, for the same reason.
    private const string SqlWords =
        "select from where insert into values update set delete create table view index drop alter add join left right inner outer full on as and or not null is in like " +
        "between group by order having limit offset union all distinct case when then else end primary key foreign references default unique constraint begin commit rollback";

    private static readonly Highlighter CLike = new(CWords, "//", [("/*", "*/")], "\"'`");
    private static readonly Highlighter HashLike = new(CWords, "#", [("\"\"\"", "\"\"\""), ("'''", "'''")]);
    private static readonly Highlighter Shell = new(ShellWords, "#", [("<#", "#>")], anyCase: true);
    private static readonly Highlighter Batch = new(ShellWords, ":: rem", [], "\"", anyCase: true);
    private static readonly Highlighter Sql = new(SqlWords, "--", [("/*", "*/")], anyCase: true);
    private static readonly Highlighter Lua = new(CWords, "--", [("--[[", "]]")]);
    private static readonly Highlighter Settings = new("true false null yes no on off", "# ;", [], anyCase: true); // Not translated
    private static readonly Highlighter Json = new("true false null", "//", [("/*", "*/")], "\""); // Not translated
    private static readonly Highlighter Css = new("important inherit initial none auto", "", [("/*", "*/")]); // Not translated
    private static readonly Highlighter Markup = new("", "", [("<!--", "-->")], "\"", tags: true);

    internal static Highlighter For(string ending) => ending switch
    {
        ".py" or ".pyw" or ".pyi" or ".rb" or ".pl" or ".pm" or ".r" or ".jl" or ".ex" or ".exs" or ".cmake" or ".mk" or ".makefile" or ".tf" or ".hcl" or ".graphql" or ".gql" => HashLike,
        ".sh" or ".bash" or ".zsh" or ".fish" or ".ps1" or ".psm1" or ".psd1" or ".dockerfile" => Shell,
        ".bat" or ".cmd" => Batch,
        ".sql" => Sql,
        ".lua" or ".hs" or ".elm" => Lua,
        ".json" or ".jsonc" or ".json5" or ".jsonl" or ".ndjson" or ".geojson" or ".webmanifest" or ".ipynb" => Json,
        ".yml" or ".yaml" or ".toml" or ".ini" or ".cfg" or ".conf" or ".config" or ".properties" or ".env" or ".reg" or ".inf" or ".gitignore" or
            ".gitattributes" or ".gitmodules" or ".editorconfig" or ".dockerignore" or ".po" or ".pot" or ".ics" or ".vcf" or ".eml" => Settings,
        ".css" or ".scss" or ".sass" or ".less" => Css,
        ".html" or ".htm" or ".xhtml" or ".xml" or ".xsd" or ".xsl" or ".xslt" or ".svg" or ".xaml" or ".axaml" or ".csproj" or ".fsproj" or ".vbproj" or ".vcxproj" or
            ".props" or ".targets" or ".slnx" or ".nuspec" or ".resx" or ".plist" or ".rss" or ".atom" or ".kml" or ".gpx" or ".vue" or ".svelte" => Markup,
        _ => CLike,
    };

    /// <param name="inside">Which kind of block the line before left open, counted from one, or zero.</param>
    internal IReadOnlyList<Span> Colour(string line, ref int inside)
    {
        List<Span>? spans = null;
        var at = 0;

        if (inside > 0)
        {
            var close = line.IndexOf(_blocks[inside - 1].Close, StringComparison.Ordinal);
            if (close < 0) return line.Length == 0 ? [] : [new Span(0, line.Length, Ink.Remark)];
            at = close + _blocks[inside - 1].Close.Length;
            inside = 0;
            Add(0, at, Ink.Remark);
        }

        var inTag = false;
        while (at < line.Length)
        {
            var block = Array.FindIndex(_blocks, b => string.CompareOrdinal(line, at, b.Open, 0, b.Open.Length) == 0);
            if (block >= 0)
            {
                var close = line.IndexOf(_blocks[block].Close, at + _blocks[block].Open.Length, StringComparison.Ordinal);
                var end = close < 0 ? line.Length : close + _blocks[block].Close.Length;
                if (close < 0) inside = block + 1;
                Add(at, end - at, Ink.Remark);
                at = end;
                continue;
            }

            var c = line[at];
            if (Array.Exists(_remarks, r => IsRemark(line, at, r)))
            {
                Add(at, line.Length - at, Ink.Remark);
                break;
            }

            if (_tags && c == '<') inTag = true;
            else if (_tags && c == '>') inTag = false;

            if (_quotes.Contains(c, StringComparison.Ordinal) && (!_tags || inTag))
            {
                var end = at + 1;
                while (end < line.Length && line[end] != c) end += line[end] == '\\' ? 2 : 1;
                end = Math.Min(line.Length, end + 1);
                Add(at, end - at, Ink.Text);
                at = end;
            }
            else if (char.IsAsciiDigit(c) && !_tags)
            {
                var end = at + 1;
                while (end < line.Length && (char.IsAsciiLetterOrDigit(line[end]) || line[end] is '.' or '_')) end++;
                Add(at, end - at, Ink.Number);
                at = end;
            }
            else if (char.IsLetter(c) || c is '_' or '@' or '$')
            {
                var end = at + 1;
                while (end < line.Length && (char.IsLetterOrDigit(line[end]) || line[end] is '_' || (_tags && line[end] is '-' or ':'))) end++;
                if (_tags ? inTag && at > 0 && line[at - 1] is '<' or '/' : _words.Contains(line[at..end])) Add(at, end - at, Ink.Word);
                at = end;
            }
            else
            {
                at++;
            }
        }

        return spans ?? (IReadOnlyList<Span>)[];

        void Add(int start, int length, Ink ink) => (spans ??= []).Add(new Span(start, length, ink));
    }

    /// <summary>A # in the middle of an address or a colour is not a remark, so those that are one character long need a space before.</summary>
    private static bool IsRemark(string line, int at, string mark) =>
        string.Compare(line, at, mark, 0, mark.Length, StringComparison.OrdinalIgnoreCase) == 0
        && (mark is "//" or "--" ? at == 0 || line[at - 1] != ':' : at == 0 || char.IsWhiteSpace(line[at - 1]))
        && (mark != "rem" || at + 3 == line.Length || line[at + 3] == ' ');
}
