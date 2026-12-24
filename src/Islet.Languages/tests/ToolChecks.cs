// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Islet.Languages.Tool;

namespace Islet.Languages.Tests;

/// <summary>The tool: what it finds, what it leaves alone, and what it does to a file of translations.</summary>
internal static partial class Checks
{
    /// <summary>
    /// Translates every sentence the tool finds in Agreement.cs into itself between two marks,
    /// then runs the same code. Anything that comes back without the marks was looked up under
    /// another name than the tool gave it.
    /// </summary>
    private static void AgreementChecks()
    {
        Section("What the tool finds is what Islet looks up");

        var findings = new Findings();
        CodeReader.Read("Agreement.cs", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Agreement.cs")), findings);
        Eq("nothing in it is refused", "", string.Join("; ", findings.Problems.Select(static p => $"{p.Line}: {p.What}")));

        var file = Catalogue.Template("Test", Catalogue.Entries(findings));
        file["Language"] = "fr";
        file["Plural-Forms"] = "nplurals=2; plural=(n > 1);";
        foreach (var entry in file.Entries)
        {
            entry.Forms = entry.EnglishPlural is { } many
                ? [$"‹{(entry.English.Contains('{', StringComparison.Ordinal) ? entry.English : many)}›", $"‹{many}›"]
                : [$"‹{entry.English}›"];
        }

        Directory.CreateDirectory(Path.Combine(Folder, "fr"));
        File.WriteAllText(Path.Combine(Folder, "fr", "Test.po"), file.Write());

        var when = new DateTime(2026, 3, 4);
        foreach (var (n, yes) in ((int, bool)[])[(0, false), (1, true), (1234, false)])
        {
            LanguageChoice.Use("en");
            var english = Agreement.Everything(n, "Ann", when, yes).ToList();
            LanguageChoice.Use("fr");
            var french = Agreement.Everything(n, "Ann", when, yes).ToList();

            for (var i = 0; i < english.Count; i++)
            {
                // Search words keep the English in front.
                var marked = french[i].StartsWith(english[i] + " ‹", StringComparison.Ordinal) ? french[i][(english[i].Length + 1)..] : french[i];
                var found = marked.StartsWith('‹') && marked.EndsWith('›');

                // French counts nothing as one and English does not, and "One file" is filled
                // from the sentence for many. Those differ and are right to.
                Check($"{n}: {PageReader.Short(english[i].ReplaceLineEndings(" "))}",
                    found && (marked[1..^1].ReplaceLineEndings() == english[i].ReplaceLineEndings() || n < 2));
            }
        }
    }

    private static Findings Code(string body)
    {
        var findings = new Findings();
        CodeReader.Read("Test.cs", $"class Test {{\n{body} }}", findings, constants: null, ["Muted"]);
        return findings;
    }

    private static void CodeChecks()
    {
        Section("Telling a sentence from everything else in quotation marks");

        void Is(string code, Kind? kind)
        {
            var texts = Code(code).Texts;
            var got = texts.Count == 0 ? null : (Kind?)texts[0].Kind;
            Check($"{kind?.ToString() ?? "nothing",-8} {code}{(got == kind ? "" : $"   got {got?.ToString() ?? "nothing"}")}", got == kind);
        }

        Is("void F() { Tr(\"Break over\"); }", Kind.Wrapped);
        Is("void F() { Words.Tr(\"Break over\"); }", Kind.Wrapped);
        Is("string Title => \"Break over\";", Kind.Shown);
        Is("string Title => \"Settings\";", Kind.Shown);
        Is("string F() => $\"{n} files left\";", Kind.Shown);
        Is("void F() { x.Text = \"The disk is nearly full.\"; }", Kind.Shown);
        Is("void F() { x.Text = n + \" minutes\" + more; }", Kind.Shown);
        Is("void F() { AutomationProperties.SetName(x, \"Close\"); }", Kind.Shown);
        Is("string F() => \"In C:\\\\Users you will find it.\";", Kind.Shown);
        Is("void F() { G(\"Tools\"); }", Kind.Unsure);
        Is("void F() { Log.Write(\"could not read it\"); }", Kind.Logged);
        Is("void F() { Log.Write($\"could not read it ({ex.Message})\"); }", Kind.Logged);
        Is("void F() { throw new InvalidOperationException(\"it was closed already\"); }", Kind.Thrown);
        Is("string Id => \"pomodoro toggle now\";", null);
        Is("const string ToggleId = \"pomodoro.toggle\";", null);
        Is("void F() { if (x == \"Not a sentence\") G(); }", null);
        Is("bool F() => x.StartsWith(\"Not a sentence\");", null);
        Is("void F() { Registry.CurrentUser.OpenSubKey(@\"Software\\Microsoft\\Windows NT\"); }", null);
        Is("string F() => @\"Software\\Microsoft\\Windows NT\\CurrentVersion\";", null);
        Is("string F() => \"SELECT * FROM Win32_Battery\";", null);
        Is("string F() => \"https://github.com/some where\";", null);
        Is("string F() => \"--open now\";", null);
        Is("string F() => \"settings.json\";", null);
        Is("string F() => \"n0\";", null);
        Is("string F() => \"\\uE916\";", null);
        Is("[Obsolete(\"Do not use this\")] void F() { }", null);
        Is("void F() { var a = map[\"Not a sentence\"]; }", null);
        Is("void F() { switch (x) { case \"Not a sentence\": break; } }", null);
        Is("// Not translated: a key.\nstring F() => \"Do not disturb me\";", null);
        Is("string F() => \"Do not disturb me\"; // Not translated: a key.", null);
        Is("/// <summary>Something else.</summary>\nstring F() => \"Do not disturb me\";", Kind.Shown);

        Is("string Title => \"Islet\";", null);
        Check("a colour named beside a sentence is not one", Code("object F() => Look.Text(\"Saved\", \"Muted\");").Texts.Count == 1);
        Is("object F() => Look.Text(\"Muted\");", Kind.Shown);

        var glued = Code("string F() => $\"{n} file{(n == 1 ? \"\" : \"s\")} left\";").Texts;
        Check("a plural made by hand is counted, once", glued.Count(static t => t.HandMadePlural) == 1);
        Check("and so is this kind", Code("string F() => n == 1 ? \"1 hour ago\" : $\"{n} hours ago\";").Texts.Count(static t => t.HandMadePlural) == 1);
        Check("a word dropped into a sentence that is translated is found",
            Code("string F() => Tr($\"It is {(on ? \"on\" : \"off\")}.\");").Texts.Count(static t => t.Kind == Kind.Shown) == 2);

        Section("How a new language counts");

        Check("every rule it can begin with is one Islet can read", Counting.All.All(static r => PluralRule.Parse(r) is not null));
        string Forms(string language) => string.Join(" ", ((long[])[0, 1, 2, 5, 11, 21, 22, 112]).Select(n => PluralRule.Parse(Counting.For(language))!.For(n)));
        Eq("Tamil", "1 0 1 1 1 1 1 1", Forms("ta"));
        Eq("French, which says one of nothing", "0 0 1 1 1 1 1 1", Forms("fr"));
        Eq("Japanese, which has the one", "0 0 0 0 0 0 0 0", Forms("ja"));
        Eq("Russian, where 21 is like 1", "2 0 1 2 2 0 1 2", Forms("ru"));
        Eq("Polish, where it is not", "2 0 1 2 2 2 1 2", Forms("pl"));
        Check("Brazil's Portuguese and Portugal's are not the same", Counting.For("pt-BR") != Counting.For("pt-PT"));
        Check("and one that is not known is left for a person", Counting.For("cy") is null);

        Section("Which projects are held to it");

        const string Import = "<Import Project=\"..\\Islet.Core\\Languages\\Languages.targets\" />";
        Check("one that imports the file", Unit.IsConvertedBy(XDocument.Parse($"<Project>{Import}</Project>")));
        Check("not one that does not", !Unit.IsConvertedBy(XDocument.Parse("<Project><Import Project=\"Other.targets\" /></Project>")));
        Check("nor one that says its text is still English",
            !Unit.IsConvertedBy(XDocument.Parse($"<Project><PropertyGroup><IsletTextIsEnglish>true</IsletTextIsEnglish></PropertyGroup>{Import}</Project>")));

        Section("Refusing what would not work");

        void Refused(string what, string code) => Check(what, Code(code).Problems.Count == 1);

        Refused("a sentence in a variable", "void F() { Tr(text); }");
        Refused("a finished string", "void F() { Tr(string.Format(\"{0} files\", n)); }");
        Refused("half of it without a $", "void F() { Tr(\"There are \" + $\"{n} files\"); }");
        Refused("values inside a choice", "void F() { Tr(yes ? $\"{n} files\" : \"none\"); }");
        Refused("a meaning that is not written out", "void F() { Tr(\"Open\", why); }");
        Refused("a value only the sentence for one has", "void F() { Plural(n, $\"{n} file in {place}\", $\"{n} files\"); }");
        Check("and a Plural of somebody's own is not this one", Code("void F() { Plural(n, \"replacement\"); }").Problems.Count == 0);

        Section("What a translator is told a value is");

        foreach (var (code, name) in ((string, string)[])[("minutes", "minutes"), ("_count", "count"), ("(int)left.TotalMinutes", "minutes"), ("files.Count", "filesCount"),
                     ("update.Version.ToString(3)", "version"), ("Math.Round(size, 1)", "size"), ("Describe(x)", "describe"), ("a ? 1 : 2", "value"), ("list[0]", "list"), ("done + 1", "done")])
        {
            Eq(code, $"It is {{{name}}}", Code($"void F() {{ Tr($\"It is {{({code})}}\"); }}").Texts[0].English);
        }
    }

    private static void PageSourceChecks()
    {
        Section("Finding text on a page");

        const string Start = "<UserControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:l=\"clr-namespace:Islet.Core.Languages\">";
        const string Behind = "InitializeComponent(); PageText.Translate(this);";

        Findings Read(string body, string? code = Behind)
        {
            var findings = new Findings();
            PageReader.Read("Test.xaml", Start + body + "</UserControl>", code, isConverted: true, findings);
            return findings;
        }

        string Texts(Findings found) => string.Join("|", found.Texts.Select(static t => t.English));

        var said = Read("<StackPanel><TextBlock Text=\"One\" /><Button Content=\"Two\" ToolTip=\"Three\" AutomationProperties.Name=\"Four\" /><TextBlock>Five\n   six</TextBlock></StackPanel>");
        Eq("attributes and what is between tags", "One|Two|Three|Four|Five six", Texts(said));
        Check("all of it reached", said.Problems.Count == 0 && said.Texts.TrueForAll(static t => t.Kind == Kind.Wrapped));

        Eq("not a binding, a number, a glyph or what somebody types", "", Texts(Read(
            "<StackPanel><TextBlock Text=\"{Binding Name}\" /><TextBlock Text=\"5:00\" /><TextBlock Text=\"&#xE916;\" /><TextBox Text=\"typed by them\" /></StackPanel>")));
        Check("a page whose code never translates it", Read("<TextBlock Text=\"One\" />", "InitializeComponent();").Problems.Count == 1);
        Check("text in a template", Read("<DataTemplate><TextBlock Text=\"One\" /></DataTemplate>").Problems.Count == 1);
        Check("text in a style", Read("<Style><Setter Property=\"ToolTip\" Value=\"One thing\" /></Style>").Problems.Count == 1);
        Check("a sentence in an attribute nobody knows", Read("<Slider Spoken=\"How loud it is\" />").Problems.Count == 1);
        Check("half a sentence in a Run", Read("<TextBlock>Press <Run Text=\"Enter\" /> to go on</TextBlock>").Problems.Count == 2);

        var written = Read("<DataTemplate><Button Content=\"{l:Tr 'Isn\\'t it, though', Meaning='button'}\" /></DataTemplate>");
        Check("written out in a template it is found, with its meaning",
            written.Problems.Count == 0 && written.Texts is [{ Kind: Kind.Wrapped, English: "Isn't it, though", Meaning: "button" }]);
        Check("and without the quotes", Read("<Button Content=\"{l:Tr Open}\" />").Texts is [{ English: "Open", Meaning: null }]);
    }

    private static void MergeChecks()
    {
        Section("Keeping translations when the English moves");

        PoEntry Said(string english, string? hindi = null, string? plural = null) => new()
        {
            English = english,
            EnglishPlural = plural,
            Forms = plural is null ? [hindi ?? ""] : [hindi ?? "", hindi ?? ""],
        };

        var old = new PoFile { ["Language"] = "hi", ["Plural-Forms"] = HindiPlurals, ["Last-Translator"] = "Somebody" };
        old.Notes.Add("Their note.");
        old.Entries.AddRange([
            Said("The same as before", "वही"), Said("Stop the timer? The count is lost.", "टाइमर बंद करें?"),
            Said("{minutes} minutes for {name}", "{name} के लिए {minutes} मिनट"), Said("Nothing says this now", "गया")]);

        var merged = Catalogue.Merge("Test", "hi", old, [
            Said("Stop the timer? The count will be lost."), Said("The same as before"), Said("{left} minutes for {who}"),
            Said("Brand new"), Said("{n} file", plural: "{n} files"), Said("In another module")], HindiPlurals,
            new Dictionary<(string?, string, string?), PoEntry> { [(null, "In another module", null)] = Said("In another module", "वहाँ से") });

        var by = merged.Entries.ToDictionary(static e => e.English);
        Eq("one that did not change", "वही", by["The same as before"].Forms[0]);
        Check("one that was reworded keeps the old words, to be looked at",
            by["Stop the timer? The count will be lost."] is { IsFuzzy: true, Before: "Stop the timer? The count is lost.", Forms: ["टाइमर बंद करें?"] });
        Check("renamed values are renamed in the translation, and that is all",
            by["{left} minutes for {who}"] is { IsFuzzy: false, Forms: ["{who} के लिए {left} मिनट"] });
        Check("a new one is empty", by["Brand new"].Forms is [""] && !by["Brand new"].IsFuzzy);
        Eq("with a place for every plural form", 2, by["{n} file"].Forms.Length);
        Eq("one that another module says already is filled in", "वहाँ से", by["In another module"].Forms[0]);
        Check("one that is gone is kept at the end", merged.Entries[^1] is { IsObsolete: true, English: "Nothing says this now" });
        Check("and nobody's header or note is touched", merged["Last-Translator"] == "Somebody" && merged.Notes is ["Their note."]);

        var again = Catalogue.Merge("Test", "hi", PoFile.Parse(new StringReader(merged.Write())),
            [.. merged.Entries.Where(static e => !e.IsObsolete)], HindiPlurals);
        Eq("doing it twice changes nothing", merged.Write(), again.Write());

        var back = Catalogue.Merge("Test", "hi", merged, [Said("Nothing says this now")], HindiPlurals);
        Check("a sentence that comes back finds its translation", back.Entries[0] is { English: "Nothing says this now", Forms: ["गया"], IsObsolete: false });
        Check("two sentences with little in common are not one reworded", Catalogue.Alike("Open the window", "Close every door in the house") < 0.66);
    }

    private static void FileProblemChecks()
    {
        Section("Finding what is wrong in a file of translations");

        int Problems(string body, string language = "hi", string header = "\"Language: hi\\n\"\n\"Plural-Forms: nplurals=2; plural=n>1;\\n\"\n")
        {
            var problems = new List<Problem>();
            Catalogue.CheckEntries("Test.po", language, PoFile.Parse(new StringReader($"msgid \"\"\nmsgstr \"\"\n{header}\n{body}")), problems);
            return problems.Count;
        }

        const string Plural = "msgid \"{n} file in {place}\"\nmsgid_plural \"{n} files in {place}\"\n";

        Eq("a good one", 0, Problems("msgid \"{n} files\"\nmsgstr \"{n} फ़ाइलें\"\n"));
        Eq("one nobody has translated is no fault", 0, Problems("msgid \"{n} files\"\nmsgstr \"\"\n"));
        Eq("a lost value", 1, Problems("msgid \"{n} files\"\nmsgstr \"फ़ाइलें\"\n"));
        Eq("a value that is spelled differently", 1, Problems("msgid \"{n} files\"\nmsgstr \"{N} फ़ाइलें\"\n"));
        Eq("a space that was dropped", 1, Problems("msgid \"files \"\nmsgstr \"फ़ाइलें\"\n"));
        Eq("too few forms", 1, Problems(Plural + "msgstr[0] \"{n} {place}\"\n"));
        Eq("one form left empty", 1, Problems(Plural + "msgstr[0] \"{n} {place}\"\nmsgstr[1] \"\"\n"));
        Eq("a count that is not repeated", 0, Problems(Plural + "msgstr[0] \"{place} में एक\"\nmsgstr[1] \"{n} {place}\"\n"));
        Eq("a count and a place that are not", 1, Problems(Plural + "msgstr[0] \"एक\"\nmsgstr[1] \"{n} {place}\"\n"));
        Eq("the wrong folder", 1, Problems("", language: "mr"));
        Eq("no plural rule", 1, Problems("", header: "\"Language: hi\\n\"\n"));

        PoFile One(string hindi) => PoFile.Parse(new StringReader($"msgid \"\"\nmsgstr \"\"\n\"Plural-Forms: x\\n\"\n\nmsgid \"Close {{a}}\"\nmsgstr \"{hindi}\"\n"));
        PoFile Other(string hindi) => PoFile.Parse(new StringReader($"msgid \"\"\nmsgstr \"\"\n\"Plural-Forms: x\\n\"\n\nmsgid \"Close {{b}}\"\nmsgstr \"{hindi}\"\n"));
        var together = new List<Problem>();
        Catalogue.CheckTogether("hi", [("a", One("{a} बंद")), ("b", Other("{b} बंद"))], together);
        Eq("two modules that agree, whatever they call the value", 0, together.Count);
        Catalogue.CheckTogether("hi", [("a", One("{a} बंद")), ("b", Other("{b} हटाएँ"))], together);
        Eq("two that do not", 1, together.Count);
    }
}
