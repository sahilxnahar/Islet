// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;
using Islet.Core.Languages;

namespace Islet.Languages.Tool;

/// <summary>What one language's file for one project comes to.</summary>
internal sealed record Progress(string Language, string Unit, int Translated, int Waiting, int Missing);

/// <summary>
/// The translation files: one template per project, and one file per project per language.
/// </summary>
internal static class Catalogue
{
    /// <summary>The folder with the English only, to begin a language from.</summary>
    internal const string TemplateFolder = "template";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static HashSet<string>? _themeNames;

    internal static Findings Read(Unit unit)
    {
        var findings = new Findings();
        _themeNames ??= Unit.ThemeNames(unit.Root);

        var code = unit.Files.Where(static f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(static f => f, File.ReadAllText, StringComparer.OrdinalIgnoreCase);

        var constants = CodeReader.ConstantsIn(code.Values.Select(static text =>
            Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text)));

        foreach (var file in unit.Files.Where(f => !unit.StaysEnglish(f)))
        {
            if (code.TryGetValue(file, out var source))
            {
                CodeReader.Read(unit.Relative(file), source, findings, constants, _themeNames);
            }
            else
            {
                PageReader.Read(unit.Relative(file), File.ReadAllText(file), code.GetValueOrDefault(file + ".cs"), unit.IsConverted, findings);
            }
        }

        if (unit.IsConverted)
        {
            foreach (var text in findings.Texts.Where(static t => t.Kind is Kind.Shown or Kind.Unsure && !t.InPage))
            {
                findings.Problems.Add(new Problem(text.File, text.Line,
                    $"\"{PageReader.Short(text.English)}\" looks like text people see, and is not inside Tr. " +
                    "If it is meant to stay English, say why in a comment above it that begins \"Not translated\"."));
            }
        }

        return findings;
    }

    // ---- what the files should say ----

    /// <summary>Every sentence of a project once, in the order it comes in the source.</summary>
    internal static List<PoEntry> Entries(Findings findings)
    {
        var entries = new Dictionary<(string?, string, string?), PoEntry>();

        foreach (var text in findings.Texts.Where(static t => t.Kind == Kind.Wrapped))
        {
            var found = new PoEntry { Meaning = text.Meaning, English = text.English, EnglishPlural = text.Plural };

            if (!entries.TryGetValue(found.Id, out var entry))
            {
                entries[found.Id] = entry = found;
                if (text.Keywords) entry.Hints.Add("Words somebody might search for this by, separated by spaces. The English ones go on working.");
            }

            // The file and not the line: a line would change with every edit above it.
            var place = Path.GetFileName(text.File);
            if (!entry.Places.Contains(place)) entry.Places.Add(place);
        }

        return [.. entries.Values];
    }

    internal static PoFile Template(string unit, List<PoEntry> entries)
    {
        var file = new PoFile
        {
            Notes =
            {
                $"Islet: the text of {unit}, in English.",
                "Copyright (c) 2026 Sahil Nahar. MIT licence, like the rest of Islet.",
                "",
                "Made by src/Islet.Languages. To begin a language, see src/Islet.Core/Languages/README.md.",
            },
            ["Project-Id-Version"] = "Islet",
            ["MIME-Version"] = "1.0",
            ["Content-Type"] = "text/plain; charset=UTF-8",
            ["Content-Transfer-Encoding"] = "8bit",
        };

        foreach (var entry in entries)
        {
            // Two empty forms, which is what gettext writes when it cannot know how many.
            if (entry.EnglishPlural is not null) entry.Forms = [string.Empty, string.Empty];
            file.Entries.Add(entry);
        }

        return file;
    }

    /// <summary>
    /// Brings a translation into step with the source, and throws nothing away. A sentence
    /// that is gone is kept at the end. One that was reworded gets the old translation back,
    /// marked for somebody to look at: Islet will not use it until they have.
    /// </summary>
    internal static PoFile Merge(string unit, string language, PoFile? old, List<PoEntry> wanted, string? plurals,
        IReadOnlyDictionary<(string?, string, string?), PoEntry>? elsewhere = null)
    {
        var merged = Template(unit, []);
        merged.Notes.Clear();
        merged.Header.Clear();

        if (old is not null)
        {
            merged.Notes.AddRange(old.Notes);
            merged.Header.AddRange(old.Header);
        }
        else
        {
            merged.Notes.Add($"Islet: the text of {unit}.");
            merged.Notes.Add("Copyright (c) 2026 Sahil Nahar and contributors. MIT licence, like the rest of Islet.");
            merged["Project-Id-Version"] = "Islet";
            merged["Report-Msgid-Bugs-To"] = "https://github.com/sahilxnahar/Islet/issues";
        }

        merged["Language"] = language;
        merged["MIME-Version"] = "1.0";
        merged["Content-Type"] = "text/plain; charset=UTF-8";
        merged["Content-Transfer-Encoding"] = "8bit";
        if (plurals is not null) merged["Plural-Forms"] = plurals;

        var forms = merged.Plurals?.Count ?? 2;
        var before = new Dictionary<(string?, string, string?), PoEntry>();
        foreach (var entry in old?.Entries ?? []) before.TryAdd(entry.Id, entry);

        var ids = wanted.Select(static e => e.Id).ToHashSet();
        var spare = before.Values.Where(e => !ids.Contains(e.Id) && Array.Exists(e.Forms, static f => f.Length > 0)).ToList();

        foreach (var source in wanted)
        {
            var entry = new PoEntry { Meaning = source.Meaning, English = source.English, EnglishPlural = source.EnglishPlural };
            entry.Places.AddRange(source.Places);
            entry.Hints.AddRange(source.Hints);
            entry.Forms = [.. Enumerable.Repeat(string.Empty, source.EnglishPlural is null ? 1 : forms)];

            if (before.TryGetValue(source.Id, out var known))
            {
                entry.Notes.AddRange(known.Notes);
                entry.Forms = Renamed(known, source);
                (entry.IsFuzzy, entry.Before) = (known.IsFuzzy, known.Before);
            }
            else if (elsewhere?.GetValueOrDefault(source.Id) is { } same)
            {
                // Another module says this already, and one sentence has one translation.
                entry.Forms = Renamed(same, source);
            }
            else if (Closest(source, spare) is { } reworded)
            {
                spare.Remove(reworded);
                entry.Notes.AddRange(reworded.Notes);
                entry.Forms = reworded.Forms;
                (entry.IsFuzzy, entry.Before) = (true, reworded.English);
            }

            merged.Entries.Add(entry);
        }

        foreach (var entry in spare)
        {
            entry.IsObsolete = true;
            merged.Entries.Add(entry);
        }

        return merged;
    }

    /// <summary>The same translation with the values called what the code calls them now.</summary>
    private static string[] Renamed(PoEntry old, PoEntry now)
    {
        var was = Placeholders.ToPattern(old.EnglishPlural ?? old.English).Names;
        var names = Placeholders.ToPattern(now.EnglishPlural ?? now.English).Names;
        if (was.SequenceEqual(names)) return old.Forms;

        return Array.ConvertAll(old.Forms, form => Placeholders.Rename(form, was, names));
    }

    private static PoEntry? Closest(PoEntry wanted, List<PoEntry> spare)
    {
        // Two thirds the same. Lower and the suggestions are of the kind that is quicker to
        // delete than to correct.
        const double Enough = 0.66;

        return spare
            .Where(e => e.EnglishPlural is null == wanted.EnglishPlural is null && e.Meaning == wanted.Meaning)
            .Select(e => (Entry: e, Alike: Alike(e.English, wanted.English)))
            .Where(static pair => pair.Alike >= Enough)
            .OrderByDescending(static pair => pair.Alike)
            .FirstOrDefault().Entry;
    }

    /// <summary>How much of the words two sentences share, in order: 0 to 1.</summary>
    internal static double Alike(string one, string other)
    {
        var a = one.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var b = other.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (a.Length == 0 || b.Length == 0) return 0;

        var row = new int[b.Length + 1];
        foreach (var word in a)
        {
            var corner = 0;
            for (var i = 1; i <= b.Length; i++)
            {
                var above = row[i];
                row[i] = word == b[i - 1] ? corner + 1 : Math.Max(row[i], row[i - 1]);
                corner = above;
            }
        }

        return 2.0 * row[^1] / (a.Length + b.Length);
    }

    // ---- on disk ----

    internal static IEnumerable<string> Languages(string root) =>
        Directory.EnumerateDirectories(Unit.LanguagesFolder(root))
            .Select(static d => Path.GetFileName(d))
            .Where(static name => name != TemplateFolder)
            .Order(StringComparer.Ordinal);

    internal static string PathOf(string root, string language, string unit) =>
        Path.Combine(Unit.LanguagesFolder(root), language, unit + (language == TemplateFolder ? ".pot" : ".po"));

    internal static PoFile? Load(string path)
    {
        if (!File.Exists(path)) return null;
        using var text = File.OpenText(path);
        return PoFile.Parse(text);
    }

    /// <summary>True if it was different.</summary>
    internal static bool Save(string path, PoFile file)
    {
        // The repository's own line endings, so that Git has nothing to say about them.
        var text = file.Write().Replace("\n", "\r\n", StringComparison.Ordinal);
        if (File.Exists(path) && File.ReadAllText(path) == text) return false;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Utf8);
        return true;
    }

    // ---- checking ----

    /// <summary>
    /// Whether the files on disk are the ones the source asks for, and whether what is in
    /// them can be used. A missing translation is counted and is not a problem: whoever adds
    /// a sentence need not know nine languages.
    /// </summary>
    internal static List<Progress> Check(string root, Unit unit, Findings findings)
    {
        var wanted = Entries(findings);
        var progress = new List<Progress>();

        Compare(TemplateFolder);

        foreach (var language in Languages(root))
        {
            if (Compare(language) is not { } file) continue;

            CheckEntries(unit.Relative(PathOf(root, language, unit.Name)), language, file, findings.Problems);

            var live = file.Entries.Where(static e => !e.IsObsolete).ToList();
            progress.Add(new Progress(language, unit.Name,
                live.Count(static e => e.IsTranslated && !e.IsFuzzy),
                live.Count(static e => e.IsTranslated && e.IsFuzzy),
                live.Count(static e => !e.IsTranslated)));
        }

        return progress;

        PoFile? Compare(string language)
        {
            var path = PathOf(root, language, unit.Name);
            var name = unit.Relative(path);
            var file = Load(path);

            if (file is null)
            {
                findings.Problems.Add(new Problem(name, 1, "is not there. Run update.ps1 in src\\Islet.Languages."));
                return null;
            }

            var has = file.Entries.Where(static e => !e.IsObsolete).Select(static e => e.Id).ToHashSet();
            var (lost, gone) = (wanted.Where(e => !has.Contains(e.Id)).ToList(), has.Except(wanted.Select(static e => e.Id)).ToList());

            if (lost.Count + gone.Count > 0)
            {
                var example = lost.Count > 0 ? $"has not got \"{PageReader.Short(lost[0].English)}\"" : $"still has \"{PageReader.Short(gone[0].English)}\"";
                findings.Problems.Add(new Problem(name, 1,
                    $"is behind the source by {lost.Count + gone.Count}: it {example}. Run update.ps1 in src\\Islet.Languages."));
            }

            return file;
        }
    }

    internal static void CheckEntries(string name, string language, PoFile file, List<Problem> problems)
    {
        foreach (var problem in file.Problems) problems.Add(new Problem(name, 1, problem));

        if (!string.Equals(file["Language"], language, StringComparison.OrdinalIgnoreCase))
            problems.Add(new Problem(name, 1, $"says its language is \"{file["Language"]}\" and is in the folder for \"{language}\"."));

        var rule = file.Plurals;
        if (rule is null) problems.Add(new Problem(name, 1, "has no Plural-Forms line, or one that cannot be read."));

        foreach (var entry in file.Entries.Where(static e => !e.IsObsolete && !e.IsFuzzy))
        {
            if (!entry.IsTranslated)
            {
                if (Array.Exists(entry.Forms, static f => f.Length > 0)) Say(entry, "is translated for some counts and not for others.");
                continue;
            }

            if (entry.EnglishPlural is not null && rule is not null && entry.Forms.Length != rule.Count)
                Say(entry, $"has {entry.Forms.Length} forms, and this language has {rule.Count}.");

            var names = Placeholders.ToPattern(entry.EnglishPlural ?? entry.English).Names;

            foreach (var form in entry.Forms)
            {
                if (Placeholders.ToPattern(form, names) is null)
                {
                    Say(entry, $"has a {{value}} in the translation that is not in the English: \"{PageReader.Short(form)}\".");
                    continue;
                }

                var missing = Placeholders.Missing(form, names);

                // "One minute" need not say 1. Nothing else may be left out.
                if (missing.Count > (entry.EnglishPlural is null ? 0 : 1))
                    Say(entry, $"has lost {{{missing[0]}}} in the translation.");

                if (char.IsWhiteSpace(form[0]) != char.IsWhiteSpace(entry.English[0]) || char.IsWhiteSpace(form[^1]) != char.IsWhiteSpace(entry.English[^1]))
                    Say(entry, "begins or ends with a space in one language and not in the other.");
            }
        }

        void Say(PoEntry entry, string what) => problems.Add(new Problem(name, 1, $"\"{PageReader.Short(entry.English)}\" {what}"));
    }

    /// <summary>What only shows when every file of a language is looked at together, as Islet does.</summary>
    internal static void CheckTogether(string language, IReadOnlyList<(string Name, PoFile File)> files, List<Problem> problems)
    {
        var said = new Dictionary<(string?, string, string?), (string Name, string[] Forms)>();
        var keys = new Dictionary<ulong, (string?, string, string?)>();
        string? plurals = null;

        foreach (var (name, file) in files)
        {
            plurals ??= file["Plural-Forms"];
            if (file["Plural-Forms"] != plurals)
                problems.Add(new Problem(name, 1, $"has another Plural-Forms line than the rest of \"{language}\"."));

            foreach (var entry in file.Entries.Where(static e => !e.IsObsolete))
            {
                var key = Translation.KeyOf(entry.Id.English, entry.Id.Plural, entry.Id.Meaning);

                if (!keys.TryAdd(key, entry.Id) && keys[key] != entry.Id)
                {
                    problems.Add(new Problem(name, 1,
                        $"\"{PageReader.Short(entry.English)}\" and \"{PageReader.Short(keys[key].Item2)}\" come to the same number, one chance in billions. Reword either."));
                }

                if (entry.IsFuzzy || !entry.IsTranslated) continue;

                // By number, because {count} here may be {total} there.
                var names = Placeholders.ToPattern(entry.EnglishPlural ?? entry.English).Names;
                var forms = Array.ConvertAll(entry.Forms, form => Placeholders.ToPattern(form, names) ?? form);

                if (said.TryGetValue(entry.Id, out var other) && !other.Forms.SequenceEqual(forms))
                {
                    problems.Add(new Problem(name, 1,
                        $"\"{PageReader.Short(entry.English)}\" is \"{PageReader.Short(entry.Forms[0])}\" here and \"{PageReader.Short(other.Forms[0])}\" in {other.Name}. " +
                        "One sentence has one translation; if it means two things, give the code a meaning."));
                }

                said.TryAdd(entry.Id, (name, forms));
            }
        }
    }
}
