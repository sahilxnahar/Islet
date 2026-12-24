// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using Islet.Core.Languages;

namespace Islet.Languages.Tool;

/// <summary>
/// <code>
/// report [project] [--list]   what there is, in every project or one
/// check                       are the converted projects right; exit code 1 if not
/// update                      bring the translation files into step with the source
/// new &lt;code&gt;                  begin a language: "new ta"
/// </code>
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // Counts, sorted lists and percentages, all read by people building Islet.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        var words = args.Where(static a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        var root = args.FirstOrDefault(static a => a.StartsWith("--root=", StringComparison.Ordinal))?["--root=".Length..] ?? FindRoot();
        var list = args.Contains("--list");

        if (root is null)
        {
            Console.WriteLine("Run this inside the Islet repository, or say where it is with --root=<folder>.");
            return 2;
        }

        return words.FirstOrDefault() switch
        {
            "report" => Report(root, words.ElementAtOrDefault(1), list),
            "check" => Check(root),
            "update" => Update(root, null),
            "new" when words.Count == 2 => Update(root, words[1]),
            _ => Help(),
        };
    }

    private static int Help()
    {
        Console.WriteLine("report [project] [--list] | check | update | new <language code>");
        return 2;
    }

    private static string? FindRoot()
    {
        for (var folder = new DirectoryInfo(Environment.CurrentDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Islet.slnx"))) return folder.FullName;
        }

        return null;
    }

    // ---- report ----

    private static int Report(string root, string? only, bool list)
    {
        Console.WriteLine($"{"",-32}{"in code",8}{"with",7}{"in",7}{"hand-made",11}{"on",7}{"",8}{"not",7}{"",7}{"",11}");
        Console.WriteLine($"{"project",-32}{"",8}{"values",7}{"pieces",7}{"plurals",11}{"pages",7}{"TO DO",8}{"sure",7}{"done",7}{"log/errors",11}");

        var total = new int[9];

        foreach (var unit in Unit.All(root))
        {
            if (only is not null && !unit.Name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;

            var texts = Catalogue.Read(unit).Texts;
            var shown = texts.Where(static t => t.Kind == Kind.Shown).ToList();

            int[] row =
            [
                shown.Count(static t => !t.InPage),
                shown.Count(static t => t.HasValues && !t.InPage),
                shown.Count(static t => t.InPieces),
                shown.Count(static t => t.HandMadePlural),
                shown.Count(static t => t.InPage),
                shown.Count,
                texts.Count(static t => t.Kind == Kind.Unsure),
                texts.Count(static t => t.Kind == Kind.Wrapped),
                texts.Count(static t => t.Kind is Kind.Logged or Kind.Thrown),
            ];

            for (var i = 0; i < row.Length; i++) total[i] += row[i];
            Line(unit.Name + (unit.IsConverted ? " *" : ""), row);

            if (!list) continue;

            foreach (var text in texts.Where(static t => t.Kind is not Kind.Wrapped))
                Console.WriteLine($"    {text.Kind,-8}{text.File}:{text.Line}  {PageReader.Short(text.English.ReplaceLineEndings(" "))}");
        }

        Line("all of it", total);
        Console.WriteLine();
        Console.WriteLine("* converted. TO DO is code and pages together; \"in pieces\" and \"hand-made plurals\" are the ones that need rewriting and not only wrapping.");
        return 0;

        static void Line(string name, int[] row) => Console.WriteLine(
            $"{name,-32}{row[0],8}{row[1],7}{row[2],7}{row[3],11}{row[4],7}{row[5],8}{row[6],7}{row[7],7}{row[8],11}");
    }

    // ---- check ----

    private static int Check(string root)
    {
        var problems = new List<Problem>();
        var progress = new List<Progress>();

        foreach (var unit in Unit.All(root).Where(static u => u.IsConverted))
        {
            var findings = Catalogue.Read(unit);
            progress.AddRange(Catalogue.Check(root, unit, findings));
            problems.AddRange(findings.Problems);
        }

        foreach (var language in Catalogue.Languages(root))
        {
            var folder = Path.Combine(Unit.LanguagesFolder(root), language);
            Catalogue.CheckTogether(language,
                [.. Directory.EnumerateFiles(folder, "*.po").Order(StringComparer.Ordinal)
                    .Select(static path => (Path.GetFileName(Path.GetDirectoryName(path)) + "/" + Path.GetFileName(path), Catalogue.Load(path)!))],
                problems);
        }

        foreach (var problem in problems) Console.WriteLine($"{problem.File}({problem.Line}): {problem.What}");
        if (problems.Count > 0) Console.WriteLine();

        foreach (var language in progress.GroupBy(static p => p.Language))
        {
            var (done, waiting, missing) = (language.Sum(static p => p.Translated), language.Sum(static p => p.Waiting), language.Sum(static p => p.Missing));
            Console.WriteLine($"{language.Key,-8} {done} translated, {waiting} to look at again because the English changed, {missing} still in English");

            foreach (var part in language.Where(static p => p.Waiting + p.Missing > 0))
                Console.WriteLine($"           {part.Unit}: {part.Waiting} and {part.Missing}");
        }

        Console.WriteLine(problems.Count == 0 ? "The converted projects are in order." : $"{problems.Count} to put right.");
        return problems.Count == 0 ? 0 : 1;
    }

    // ---- update and new ----

    private static int Update(string root, string? begin)
    {
        var languages = Catalogue.Languages(root).ToList();

        if (begin is not null)
        {
            try
            {
                // The name Windows has for it: "pt-br" is the folder "pt-BR".
                begin = CultureInfo.GetCultureInfo(begin, predefinedOnly: true).Name;
            }
            catch (CultureNotFoundException)
            {
                Console.WriteLine($"Windows does not know a language called \"{begin}\". Use a code such as ta, mr or pt-BR.");
                return 2;
            }

            if (!languages.Contains(begin)) languages.Add(begin);
        }

        var changed = 0;
        var units = Unit.All(root).Where(static u => u.IsConverted)
            .Select(static unit => (unit.Name, Entries: Catalogue.Entries(Catalogue.Read(unit)))).ToList();

        foreach (var (name, entries) in units) Write(Catalogue.TemplateFolder, name, Catalogue.Template(name, entries));

        foreach (var language in languages)
        {
            var files = units.ToDictionary(static u => u.Name, u => Catalogue.Load(Catalogue.PathOf(root, language, u.Name)));

            var known = new Dictionary<(string?, string, string?), PoEntry>();
            foreach (var entry in files.Values.OfType<PoFile>().SelectMany(static f => f.Entries))
            {
                if (entry.IsTranslated && !entry.IsFuzzy && !entry.IsObsolete) known.TryAdd(entry.Id, entry);
            }

            var plurals = files.Values.OfType<PoFile>().Select(static f => f["Plural-Forms"]).FirstOrDefault(static p => p is not null)
                ?? Counting.For(language);

            foreach (var (name, entries) in units)
            {
                var merged = Catalogue.Merge(name, language, files[name], entries, plurals, known);

                if (name == Unit.LanguagesName && files[name] is null)
                {
                    merged["X-Islet-Name"] = CultureInfo.GetCultureInfo(language).NativeName;
                    merged["X-Islet-Status"] = "draft";
                }

                Write(language, name, merged);
            }

            if (plurals is null)
            {
                Console.WriteLine($"{language}: add a Plural-Forms line to the header of each file. Opening one in Poedit and saving it does that.");
            }
        }

        Console.WriteLine(changed == 0 ? "Everything was in step already." : $"{changed} files written.");
        return 0;

        void Write(string language, string name, PoFile file)
        {
            var path = Catalogue.PathOf(root, language, name);
            if (!Catalogue.Save(path, file)) return;
            changed++;
            Console.WriteLine($"wrote {Path.GetRelativePath(root, path)}");
        }
    }
}
