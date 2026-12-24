// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

// Not translated, any of it: what is wrong with a file is said to whoever is building Islet.

using System.Text;

namespace Islet.Core.Languages;

/// <summary>One sentence in a translation file.</summary>
internal sealed class PoEntry
{
    /// <summary>Which of two meanings, when the English has two. The file's <c>msgctxt</c>.</summary>
    internal string? Meaning { get; set; }

    internal string English { get; set; } = string.Empty;

    /// <summary>The English for any number but one, for a sentence that depends on a count.</summary>
    internal string? EnglishPlural { get; set; }

    /// <summary>The translation: one, or as many as the language has plural forms.</summary>
    internal string[] Forms { get; set; } = [string.Empty];

    /// <summary>
    /// The English was reworded after this was translated. Islet shows the new English, and
    /// the old translation waits here for somebody to say whether it still fits.
    /// </summary>
    internal bool IsFuzzy { get; set; }

    /// <summary>The program does not say this any more.</summary>
    internal bool IsObsolete { get; set; }

    /// <summary>What the English used to be, for a fuzzy entry.</summary>
    internal string? Before { get; set; }

    /// <summary>Written by people: kept exactly.</summary>
    internal List<string> Notes { get; } = [];

    /// <summary>Written by the tool: where the sentence is.</summary>
    internal List<string> Places { get; } = [];

    /// <summary>Written by the tool: what a translator should know.</summary>
    internal List<string> Hints { get; } = [];

    internal bool IsTranslated => Array.TrueForAll(Forms, static form => form.Length > 0);

    /// <summary>
    /// What makes two entries the same sentence, which is what makes them so while Islet
    /// runs: the words, and not what the values are called.
    /// </summary>
    internal (string? Meaning, string English, string? Plural) Id =>
        (string.IsNullOrEmpty(Meaning) ? null : Meaning,
            Placeholders.ToPattern(English).Pattern,
            EnglishPlural is null ? null : Placeholders.ToPattern(EnglishPlural).Pattern);
}

/// <summary>
/// A translation file, in the format of GNU gettext.
///
/// Not a format of our own, for one reason: the people who can translate Islet are mostly
/// not programmers, and Poedit, Lokalize, Weblate and the rest open this one. It also has
/// a place for everything that is needed here: two meanings, any number of plural forms,
/// and a translation whose English has moved on.
/// </summary>
internal sealed class PoFile
{
    internal List<PoEntry> Entries { get; } = [];

    /// <summary>The lines at the top: "Language: hi" and the like. In order, because people read them.</summary>
    internal List<KeyValuePair<string, string>> Header { get; } = [];

    /// <summary>The comment above them.</summary>
    internal List<string> Notes { get; } = [];

    /// <summary>What could not be read, with its line. Empty for a good file.</summary>
    internal List<string> Problems { get; } = [];

    internal PluralRule? Plurals => PluralRule.Parse(this["Plural-Forms"]);

    internal string? this[string name]
    {
        get => Header.Find(line => line.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
        set
        {
            var at = Header.FindIndex(line => line.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
            var line = KeyValuePair.Create(name, value ?? string.Empty);
            if (at < 0) Header.Add(line);
            else Header[at] = line;
        }
    }

    /// <param name="text">The file.</param>
    /// <param name="forPeople">False while Islet runs, which has no use for the comments.</param>
    /// <param name="headerOnly">Stops after the first entry, for asking a file what language it is.</param>
    internal static PoFile Parse(TextReader text, bool forPeople = true, bool headerOnly = false)
    {
        var file = new PoFile();
        var reading = new Reader(file, forPeople);

        while (text.ReadLine() is { } line)
        {
            reading.Line(line.AsSpan().Trim());
            if (headerOnly && file.Header.Count > 0) return file;
        }

        reading.Finish();
        return file;
    }

    private sealed class Reader(PoFile file, bool forPeople)
    {
        private PoEntry _entry = new();
        private readonly SortedDictionary<int, string> _forms = [];
        private readonly StringBuilder _text = new();
        private string _into = "";
        private int _form;
        private int _line;
        private bool _hasEnglish;

        internal void Line(ReadOnlySpan<char> line)
        {
            _line++;

            if (line.IsEmpty) return;

            if (line[0] == '#')
            {
                if (line.StartsWith("#~"))
                {
                    // An obsolete sentence is written as a comment all the way down.
                    var rest = line[2..].Trim();
                    if (rest.StartsWith("msgctxt") || (rest.StartsWith("msgid ") && _into != "msgctxt")) Finish();
                    _entry.IsObsolete = true;
                    if (!rest.IsEmpty && rest[0] != '|') Field(rest);
                    return;
                }

                // A comment belongs to the sentence after it.
                if (_hasEnglish) Finish();
                Comment(line);
                return;
            }

            if (line.StartsWith("msgctxt") || (line.StartsWith("msgid ") && _into != "msgctxt")) Finish(onlyIfEnglish: true);
            Field(line);
        }

        private void Comment(ReadOnlySpan<char> line)
        {
            var kind = line.Length > 1 ? line[1] : ' ';
            var rest = line.Length > 2 ? line[2..].Trim() : [];

            switch (kind)
            {
                case ',':
                    if (rest.Contains("fuzzy", StringComparison.Ordinal)) _entry.IsFuzzy = true;
                    break;
                case '|' when forPeople && rest.StartsWith("msgid "):
                    _entry.Before = Unquote(rest["msgid ".Length..].Trim());
                    break;
                case ':' when forPeople:
                    foreach (var place in rest.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)) _entry.Places.Add(place);
                    break;
                case '.' when forPeople:
                    _entry.Hints.Add(rest.ToString());
                    break;
                case ' ' when forPeople:
                    _entry.Notes.Add(line.Length > 2 ? line[2..].ToString() : string.Empty);
                    break;
                default:
                    break;
            }
        }

        private void Field(ReadOnlySpan<char> line)
        {
            if (line[0] == '"')
            {
                if (_into.Length == 0) Problem("text that belongs to nothing");
                _text.Append(Unquote(line));
                return;
            }

            Keep();

            var quote = line.IndexOf('"');
            if (quote < 0)
            {
                Problem("a line that is not understood");
                return;
            }

            var name = line[..quote].Trim();
            _form = 0;

            if (name.StartsWith("msgstr[") && name[^1] == ']')
            {
                if (!int.TryParse(name[7..^1], out _form)) Problem("a plural form without a number");
                name = "msgstr";
            }

            _into = name.ToString();
            if (_into is not ("msgctxt" or "msgid" or "msgid_plural" or "msgstr")) Problem($"'{_into}' is not a word this format has");
            if (_into == "msgid") _hasEnglish = true;

            _text.Append(Unquote(line[quote..]));
        }

        private void Keep()
        {
            var text = _text.ToString();
            _text.Clear();

            switch (_into)
            {
                case "msgctxt": _entry.Meaning = text; break;
                case "msgid": _entry.English = text; break;
                case "msgid_plural": _entry.EnglishPlural = text; break;
                case "msgstr": _forms[_form] = text; break;
                default: break;
            }

            _into = "";
        }

        internal void Finish(bool onlyIfEnglish = false)
        {
            if (onlyIfEnglish && !_hasEnglish) return;

            Keep();

            if (_hasEnglish)
            {
                if (_forms.Count > 0) _entry.Forms = [.. _forms.Values];

                if (_entry.English.Length == 0 && _entry.Meaning is null)
                {
                    TakeHeader();
                }
                else
                {
                    file.Entries.Add(_entry);
                }
            }

            _entry = new PoEntry();
            _forms.Clear();
            _hasEnglish = false;
        }

        private void TakeHeader()
        {
            file.Notes.AddRange(_entry.Notes);

            foreach (var line in _entry.Forms[0].Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0) file[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        private string Unquote(ReadOnlySpan<char> quoted)
        {
            if (quoted.Length < 2 || quoted[0] != '"' || quoted[^1] != '"')
            {
                Problem("a quotation mark is missing");
                return string.Empty;
            }

            var inside = quoted[1..^1];
            if (inside.IndexOf('\\') < 0) return inside.ToString();

            var text = new StringBuilder(inside.Length);
            for (var i = 0; i < inside.Length; i++)
            {
                if (inside[i] != '\\' || i + 1 == inside.Length)
                {
                    text.Append(inside[i]);
                    continue;
                }

                text.Append(inside[++i] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    var other => other,
                });
            }

            return text.ToString();
        }

        private void Problem(string what) => file.Problems.Add($"line {_line}: {what}");
    }

    // ---- writing, which only the tool does ----

    internal string Write()
    {
        var text = new StringBuilder();

        foreach (var note in Notes) text.Append(note.Length == 0 ? "#" : "# " + note).Append('\n');

        text.Append("msgid \"\"\nmsgstr \"\"\n");
        foreach (var (name, value) in Header) text.Append(Quote($"{name}: {value}\n")).Append('\n');

        foreach (var entry in Entries)
        {
            text.Append('\n');
            foreach (var note in entry.Notes) text.Append(note.Length == 0 ? "#" : "# " + note).Append('\n');

            var dead = entry.IsObsolete ? "#~ " : "";

            if (!entry.IsObsolete)
            {
                foreach (var hint in entry.Hints) text.Append("#. ").Append(hint).Append('\n');
                foreach (var place in entry.Places) text.Append("#: ").Append(place).Append('\n');
            }

            if (entry.IsFuzzy) text.Append("#, fuzzy\n");
            if (entry.IsFuzzy && !entry.IsObsolete && entry.Before is { } before) text.Append("#| msgid ").Append(Quote(before)).Append('\n');

            if (entry.Meaning is { Length: > 0 } meaning) Field("msgctxt", meaning);
            Field("msgid", entry.English);

            if (entry.EnglishPlural is { } plural)
            {
                Field("msgid_plural", plural);
                for (var i = 0; i < entry.Forms.Length; i++) Field($"msgstr[{i}]", entry.Forms[i]);
            }
            else
            {
                Field("msgstr", entry.Forms[0]);
            }

            void Field(string name, string value)
            {
                // One line, or one for each line of the text. Never folded at a width: a
                // reworded sentence should be one changed line and not a paragraph of them.
                var lines = value.Split('\n');
                if (lines.Length == 1)
                {
                    text.Append(dead).Append(name).Append(' ').Append(Quote(value)).Append('\n');
                    return;
                }

                text.Append(dead).Append(name).Append(" \"\"\n");
                for (var i = 0; i < lines.Length; i++)
                {
                    var last = i == lines.Length - 1;
                    if (last && lines[i].Length == 0) break;
                    text.Append(dead).Append(Quote(last ? lines[i] : lines[i] + "\n")).Append('\n');
                }
            }
        }

        return text.ToString();
    }

    private static string Quote(string text) => "\"" + text
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\r", "", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal) + "\"";
}
