// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Islet.Core;

namespace Islet.Languages.Tests;

/// <summary>
/// What has to be true for Islet to be in another language: that a missing translation is
/// English and never a gap, that a count gets the right words, and that nothing but words
/// changes. Several of these languages are not ones Islet has. They are here because Hindi
/// happens to need two plural forms, like English, and Russian and Arabic do not.
///
/// Opens no visible window, uses no network, and keeps its settings in a folder of its own
/// under %TEMP%.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "islet-languages-" + Guid.NewGuid().ToString("N"));

    /// <summary>Text made when a class is first touched, which can be before anything else has happened.</summary>
    private static class Early
    {
        internal static readonly string Text = Tr("Plain");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args is ["pictures", var into]) return Pictures.Draw(into);
        if (args is ["measure", ..]) return Measure.Run(args);

        try
        {
            LanguageChoice.Folder = Folder;

            // First of all, and before anything has asked for a language.
            EarlyChecks();

            LookupChecks();
            PluralChecks();
            FileChecks();
            BrokenChecks();
            RegionChecks();
            ChoiceChecks();
            PretendChecks();
            AgreementChecks();
            CodeChecks();
            PageSourceChecks();
            MergeChecks();
            FileProblemChecks();
            PageChecks();
            PickerChecks();
        }
        finally
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    // ---- languages to check with ----

    private const string HindiPlurals = "nplurals=2; plural=(n==0 || n==1) ? 0 : 1;";

    private const string RussianPlurals =
        "nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<12 || n%100>14) ? 1 : 2);";

    private const string ArabicPlurals =
        "nplurals=6; plural=(n==0 ? 0 : n==1 ? 1 : n==2 ? 2 : n%100>=3 && n%100<=10 ? 3 : n%100>=11 && n%100<=99 ? 4 : 5);";

    private static void Write(string code, string body, string plurals = HindiPlurals, string file = "Test.po", string? about = null)
    {
        var folder = Path.Combine(Folder, code);
        Directory.CreateDirectory(folder);
        var header = $"msgid \"\"\nmsgstr \"\"\n\"Language: {code}\\n\"\n\"Plural-Forms: {plurals}\\n\"\n{about}\n\n";
        File.WriteAllText(Path.Combine(folder, file), header + body);
    }

    private static void EarlyChecks()
    {
        Section("Text made before anything has chosen a language");

        Write("hi", "msgid \"Plain\"\nmsgstr \"सादा\"\n");
        Directory.CreateDirectory(Log.Directory);
        File.WriteAllText(LanguageChoice.FilePath, "{ \"Language\": \"hi\" }");

        Eq("a static readonly string is already in it", "सादा", Early.Text);
        Eq("and so is the choice", "hi", LanguageChoice.Current);
        File.Delete(LanguageChoice.FilePath);
    }

    private static void LookupChecks()
    {
        Section("Looking a sentence up");

        Write("hi", """
            msgid "Break over"
            msgstr "ब्रेक खत्म"

            msgid "{done} of {all} copied to {folder}"
            msgstr "{folder} में {all} में से {done} कॉपी हुईं"

            msgctxt "button"
            msgid "Open"
            msgstr "खोलें"

            msgctxt "state of a port"
            msgid "Open"
            msgstr "खुला"

            msgid "{name} is {name2}"
            msgstr "{name2}, {name}, {name2}"

            msgid "Use {{this}} for {name}"
            msgstr "{name} के लिए {{यह}}"

            msgctxt "search words"
            msgid "timer countdown"
            msgstr "टाइमर गिनती"
            """);

        LanguageChoice.Use("en");
        var (done, all, folder) = (3, 12, "Photos");
        Eq("English is what is written", "Break over", Tr("Break over"));
        Eq("with its values", "3 of 12 copied to Photos", Tr($"{done} of {all} copied to {folder}"));
        Eq("and its search words", "timer countdown", TrKeywords("timer countdown"));

        LanguageChoice.Use("hi");
        Eq("a translation is found", "ब्रेक खत्म", Tr("Break over"));
        Eq("values go where the translation wants them", "Photos में 12 में से 3 कॉपी हुईं", Tr($"{done} of {all} copied to {folder}"));
        Eq("one word, first meaning", "खोलें", Tr("Open", "button"));
        Eq("one word, second meaning", "खुला", Tr("Open", "state of a port"));
        Eq("a word whose meaning nobody has translated is English", "Open", Tr("Open"));
        Eq("a missing sentence is English", "Not in the file", Tr("Not in the file"));
        Eq("with its values", "Not in the file: 3, Photos", Tr($"Not in the file: {done}, {folder}"));

        // What the values are called in the code is no part of the sentence.
        var (anything, else_, whatever) = (3, 12, "Photos");
        Eq("renaming the variables loses nothing", "Photos में 12 में से 3 कॉपी हुईं", Tr($"{anything} of {else_} copied to {whatever}"));

        Eq("a value can be used twice", "b, a, b", Tr($"{folder[..0] + "a"} is {folder[..0] + "b"}"));
        Eq("a real brace is kept", "Photos के लिए {यह}", Tr($"Use {{this}} for {folder}"));
        Eq("a value that looks like a placeholder is left alone", "{done} में 12 में से 3 कॉपी हुईं", Tr($"{done} of {all} copied to {"{done}"}"));
        Eq("search words are added to and not replaced", "timer countdown टाइमर गिनती", TrKeywords("timer countdown"));
        Eq("search words nobody has translated", "alarm bell", TrKeywords("alarm bell"));
        string? none = null;
        Eq("a value that is null is nothing, as in any $\"\"", " में 12 में से 3 कॉपी हुईं", Tr($"{done} of {all} copied to {none}"));

        var wrong = 0;
        Parallel.For(0, 2000, i =>
        {
            if (Tr($"{i} of {all} copied to {folder}") != $"Photos में 12 में से {i} कॉपी हुईं") System.Threading.Interlocked.Increment(ref wrong);
        });
        Eq("from any thread", 0, wrong);
    }

    private static void PluralChecks()
    {
        Section("Counts");

        string Files(long n) => Plural(n, $"{n} file", $"{n} files");
        string Said(params long[] counts) => string.Join(" ", counts.Select(Files));

        LanguageChoice.Use("en");
        Eq("English", "0 files 1 file 2 files", Said(0, 1, 2));

        Write("hi", "msgid \"{n} file\"\nmsgid_plural \"{n} files\"\nmsgstr[0] \"{n} फ़ाइल\"\nmsgstr[1] \"{n} फ़ाइलें\"\n");
        LanguageChoice.Use("hi");
        Eq("Hindi counts nothing as one", "0 फ़ाइल 1 फ़ाइल 2 फ़ाइलें", Said(0, 1, 2));

        Write("ru", "msgid \"{n} file\"\nmsgid_plural \"{n} files\"\nmsgstr[0] \"{n} файл\"\nmsgstr[1] \"{n} файла\"\nmsgstr[2] \"{n} файлов\"\n", RussianPlurals);
        LanguageChoice.Use("ru");
        Eq("Russian has three", "1 файл 2 файла 5 файлов 11 файлов 21 файл 22 файла 112 файлов", Said(1, 2, 5, 11, 21, 22, 112));

        Write("ar", "msgid \"{n} file\"\nmsgid_plural \"{n} files\"\n" + string.Concat(Enumerable.Range(0, 6).Select(i => $"msgstr[{i}] \"f{i}\"\n")), ArabicPlurals);
        LanguageChoice.Use("ar");
        Eq("Arabic has six, and need not repeat the number", "f0 f1 f2 f3 f4 f5", Said(0, 1, 2, 5, 11, 100));

        LanguageChoice.Use("hi");
        Eq("a missing one falls back to both English forms", "1 folder 2 folders",
            $"{Plural(1, $"{1} folder", $"{2} folders")} {Plural(2, $"{1} folder", $"{2} folders")}");
        Eq("and with the one written as words", "One thing", Plural(1, "One thing", $"{1} things"));
        Eq("and with no number in either", "The things are gone", Plural(2, "The thing is gone", "The things are gone"));

        Eq("one form for everything, as in Japanese", "0 0 0", Forms("nplurals=1; plural=0;", 0, 1, 7));
        Eq("a rule that answers yes or no", "1 0 1", Forms("nplurals=2; plural=(n != 1);", 0, 1, 2));
        Eq("a negative count is read by its size", "0 1", Forms("nplurals=2; plural=n != 1;", -1, -2));
        Eq("an answer outside the list is held inside it", "1 1", Forms("nplurals=2; plural=n;", 1, 900));
        Eq("dividing by nothing is not the end", "0", Forms("nplurals=2; plural=n%0;", 4));

        foreach (var bad in (string[])["", "nplurals=2;", "plural=n;", "nplurals=2; plural=n +;", "nplurals=2; plural=system(1);",
                     "nplurals=0; plural=0;", "nplurals=2; plural=(n;", "nplurals=2; plural=n ? 1;", $"nplurals=2; plural={new string('(', 5000)}n;",
                     $"nplurals=2; plural={new string('!', 5000)}n;"])
        {
            Check($"not a rule: {(bad.Length > 40 ? bad[..40] + "…" : bad)}", PluralRule.Parse(bad) is null);
        }

        static string Forms(string rule, params long[] counts) =>
            string.Join(" ", counts.Select(n => PluralRule.Parse(rule)!.For(n).ToString(CultureInfo.InvariantCulture)));
    }

    private static void FileChecks()
    {
        Section("Reading and writing a translation file");

        // As Poedit saves it: long lines folded, its own headers, comments of every kind.
        const string FromPoedit = """
            # A note at the top.
            msgid ""
            msgstr ""
            "Project-Id-Version: Islet\n"
            "Language: hi\n"
            "Plural-Forms: nplurals=2; plural=(n==0 || n==1);\n"
            "X-Generator: Poedit 3.5\n"

            # Written by a person.
            #. Written by the tool.
            #: One.cs Two.xaml
            #, fuzzy, csharp-format
            #| msgid "What it was"
            msgid ""
            "A sentence that was too long for "
            "one line"
            msgstr ""
            "एक "
            "वाक्य"

            msgctxt "button"
            msgid "Say \"hello\"\tand C:\\path\n"
            msgstr "a\nb"

            msgid "{n} file"
            msgid_plural "{n} files"
            msgstr[0] "{n} फ़ाइल"
            msgstr[1] "{n} फ़ाइलें"

            #~ msgctxt "old"
            #~ msgid "Gone"
            #~ msgstr "गया"

            #~ msgid "Also gone"
            #~ msgstr "वह भी"
            """;

        var file = PoFile.Parse(new StringReader(FromPoedit));
        Eq("nothing is wrong with it", 0, file.Problems.Count);
        Eq("every sentence", 5, file.Entries.Count);
        Eq("a folded one is whole", "A sentence that was too long for one line", file.Entries[0].English);
        Eq("and its translation", "एक वाक्य", file.Entries[0].Forms[0]);
        Check("marked as needing a look", file.Entries[0].IsFuzzy && file.Entries[0].Before == "What it was");
        Check("with its notes, hints and places", file.Entries[0] is { Notes: ["Written by a person."], Hints: ["Written by the tool."], Places: ["One.cs", "Two.xaml"] });
        Check("a meaning, quotes, a tab and a backslash", file.Entries[1] is { Meaning: "button", English: "Say \"hello\"\tand C:\\path\n" });
        Eq("two forms", 2, file.Entries[2].Forms.Length);
        Check("two that are gone", file.Entries[3] is { IsObsolete: true, Meaning: "old", English: "Gone" } && file.Entries[4] is { IsObsolete: true, English: "Also gone", IsFuzzy: false });
        Check("the header", file["Language"] == "hi" && file["X-Generator"] == "Poedit 3.5" && file.Notes is ["A note at the top."]);

        var once = file.Write();
        Eq("written and read again it is the same", once, PoFile.Parse(new StringReader(once)).Write());
        Eq("and with Windows line endings", once, PoFile.Parse(new StringReader(once.ReplaceLineEndings("\r\n"))).Write());

        var quick = PoFile.Parse(new StringReader(FromPoedit), forPeople: false);
        Check("read for running, the comments are not kept", quick.Entries.Count == 5 && quick.Entries[0] is { Notes.Count: 0, Places.Count: 0, IsFuzzy: true });
        Eq("only the header, when that is all that is wanted", 0, PoFile.Parse(new StringReader(FromPoedit), headerOnly: true).Entries.Count);
    }

    /// <summary>These files can be edited by anybody. The worst one may do is be in English.</summary>
    private static void BrokenChecks()
    {
        Section("Files that are wrong");

        Write("hi", """
            #, fuzzy
            msgid "Reworded since"
            msgstr "पुराना"

            msgid "Not done"
            msgstr ""

            msgid "Lost {name}"
            msgstr "खो गया"

            msgid "Invented {name}"
            msgstr "{name} और {other}"

            msgid "Unclosed {name}"
            msgstr "{name"

            msgid "{n} file"
            msgid_plural "{n} files"
            msgstr[0] "{n} फ़ाइल"

            msgid "Good"
            msgstr "अच्छा"

            msgid "No quotes at the end
            msgstr "x"

            what is this
            """);

        LanguageChoice.Use("hi");
        var (name, n) = ("Ann", 2);
        Eq("one that is waiting to be looked at", "Reworded since", Tr("Reworded since"));
        Eq("an empty one", "Not done", Tr("Not done"));
        Eq("one that lost its value", "Lost Ann", Tr($"Lost {name}"));
        Eq("one that made a value up", "Invented Ann", Tr($"Invented {name}"));
        Eq("one with half a value", "Unclosed Ann", Tr($"Unclosed {name}"));
        Eq("one with too few forms", "2 files", Plural(n, $"{n} file", $"{n} files"));
        Eq("and the good one beside them still works", "अच्छा", Tr("Good"));

        foreach (var rubbish in (string[])["", "\0\0\0", "msgid", "msgstr \"a\"", "#", "#~", "#,", "\"\"", "msgid \"\\", "msgstr[x] \"\"", "msgstr[99999999999] \"\"", "msgctxt \"a\"", "#~ msgid \"a\"\nmsgid \"b\""])
        {
            Write("mr", "");
            File.WriteAllText(Path.Combine(Folder, "mr", "Test.po"), rubbish);
            var said = Attempt(() =>
            {
                LanguageChoice.Use("mr");
                return Tr("Good");
            });
            Eq($"a file holding {JsonSerializer.Serialize(rubbish)} is English", "Good", said);
        }

        Directory.Delete(Path.Combine(Folder, "mr"), recursive: true);
        LanguageChoice.Use("mr");
        Eq("a folder that is not there is English", "Good", Tr("Good"));

        Write("hi", "msgid \"Shared\"\nmsgstr \"पहला\"\n", file: "A.po");
        Write("hi", "msgid \"Shared\"\nmsgstr \"दूसरा\"\n", file: "B.po");
        LanguageChoice.Use("hi");
        Eq("the first file by name wins, whatever order the disk is in", "पहला", Tr("Shared"));
        File.Delete(Path.Combine(Folder, "hi", "A.po"));
        File.Delete(Path.Combine(Folder, "hi", "B.po"));
    }

    /// <summary>
    /// The language is words. Numbers and dates belong to the region, and what is in a file
    /// belongs to neither.
    /// </summary>
    private static void RegionChecks()
    {
        Section("Numbers, dates and files");

        var (culture, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        var when = new DateTime(2026, 12, 24, 16, 5, 0);
        Write("hi", "msgid \"{size} on {when}\"\nmsgstr \"{when} को {size}\"\n");

        try
        {
            foreach (var region in (string[])["en-IN", "en-US", "de-DE", "hi-IN", "ar-SA"])
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(region);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                var before = $"{1234567.891:n2} {when:d} {when:t} {-5} {0.5:p0}";

                foreach (var language in (string[])["en", "hi", PretendLanguage.Code])
                {
                    LanguageChoice.Use(language);
                    _ = Tr($"{1234567.891:n2} on {when:d}");

                    Check($"{region}, in {language}: a value reads as it always did",
                        Tr($"{1234567.891:n2} on {when:d}").Contains($"{1234567.891:n2}", StringComparison.Ordinal) &&
                        before == $"{1234567.891:n2} {when:d} {when:t} {-5} {0.5:p0}");
                    Check("  and neither culture has moved",
                        CultureInfo.CurrentCulture.Name == region && CultureInfo.CurrentUICulture.Name == "en-US" &&
                        CultureInfo.DefaultThreadCurrentCulture is null && CultureInfo.DefaultThreadCurrentUICulture is null);

                    var settings = new Settings { MenuBarHeight = 30.5, LastUpdateCheckUtc = when, IslandMargin = 1234.5 };
                    var text = JsonSerializer.Serialize(settings, SettingsText.Default.Settings);
                    var back = JsonSerializer.Deserialize(text, SettingsText.Default.Settings)!;
                    Check("  and a settings file is the same file",
                        text.Contains("30.5", StringComparison.Ordinal) && text.Contains("2026-12-24T16:05:00", StringComparison.Ordinal) &&
                        back.MenuBarHeight == 30.5 && back.IslandMargin == 1234.5 && back.LastUpdateCheckUtc == when);
                }
            }

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-IN");
            LanguageChoice.Use("hi");
            Eq("a month inside a sentence can be in the language", "दिसंबर", when.ToString("MMMM", LanguageChoice.Culture));
            LanguageChoice.Use("en");
            Eq("and in English is as it was", "December", when.ToString("MMMM", LanguageChoice.Culture));
            LanguageChoice.Use(PretendLanguage.Code);
            Eq("the made-up language has no months of its own", "en-IN", LanguageChoice.Culture.Name);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, ui);
        }
    }

    private static void ChoiceChecks()
    {
        Section("Choosing");

        AvailableLanguage[] there = [new("hi", "हिन्दी", false), new("pt-BR", "Português (Brasil)", true), new("fr", "Français", true), new("zh-Hant", "繁體中文", true)];
        string Of(string chosen, string windows) => LanguageChoice.Resolve(chosen, CultureInfo.GetCultureInfo(windows), there);

        Eq("Windows in English", "en", Of("", "en-IN"));
        Eq("Windows in a language that is ready", "fr", Of("", "fr-FR"));
        Eq("and in another country's version of it", "fr", Of("", "fr-CA"));
        Eq("exactly the one there is", "pt-BR", Of("", "pt-BR"));
        Eq("a near relation is not it", "en", Of("", "pt-PT"));
        Eq("Taiwan, through the script and not the country", "zh-Hant", Of("", "zh-TW"));
        Eq("a language with no files", "en", Of("", "ta-IN"));
        Eq("one that is not finished is not followed into", "en", Of("", "hi-IN"));
        Eq("and can be chosen", "hi", Of("hi", "en-IN"));
        Eq("English over a Windows that is not", "en", Of("en", "fr-FR"));
        Eq("a choice whose files have gone follows Windows", "fr", Of("ta", "fr-FR"));
        Eq("a choice written by hand", "pt-BR", Of("PT-br", "en-US"));
        Eq("the made-up one", PretendLanguage.Code, Of("qps-ploc", "en-US"));
        Eq("rubbish", "en", Of("..\\..\\x", "en-US"));

        Write("hi", "msgid \"Plain\"\nmsgstr \"सादा\"\n", file: LanguageChoice.AboutFile, about: "\"X-Islet-Name: हिन्दी\\n\"\n\"X-Islet-Status: draft\\n\"");
        Write("fr", "", file: LanguageChoice.AboutFile, about: "\"X-Islet-Status: ready\\n\"");
        Directory.CreateDirectory(Path.Combine(Folder, "template"));
        Directory.CreateDirectory(Path.Combine(Folder, "ta"));
        var found = LanguageChoice.Available();
        Check("the folders are read", found.Contains(new AvailableLanguage("hi", "हिन्दी", false)) && found.Contains(new AvailableLanguage("fr", "français", true)));
        Check("and not the ones with nothing in them, or that are no language", !found.Any(static l => l.Code is "template" or "ta"));

        LanguageChoice.Use("en");
        Eq("nothing is chosen to begin with", "", LanguageChoice.Chosen);
        LanguageChoice.Chosen = "hi";
        Eq("a choice is kept", "hi", LanguageChoice.Chosen);
        Eq("in a file of its own", "hi", JsonDocument.Parse(File.ReadAllText(LanguageChoice.FilePath)).RootElement.GetProperty("Language").GetString());
        Check("for the next start and not for now", LanguageChoice.Current == "en" && LanguageChoice.ChangesAtNextStart && Tr("Plain") == "Plain");
        LanguageChoice.Chosen = "en";
        Check("taking it back leaves nothing to restart for", !LanguageChoice.ChangesAtNextStart);

        foreach (var rubbish in (string[])["", "{", "[]", "{\"Language\":5}", "{\"Language\":null}", "null"])
        {
            File.WriteAllText(LanguageChoice.FilePath, rubbish);
            Eq($"a settings file holding {rubbish} follows Windows", "", Attempt(static () => LanguageChoice.Chosen));
        }

        File.Delete(LanguageChoice.FilePath);
    }

    private static void PretendChecks()
    {
        Section("The made-up language");

        LanguageChoice.Use(PretendLanguage.Code);
        var (n, name) = (25, "Ann");
        var said = Tr($"A {n}-minute break for {name}");
        Check("marked at both ends", said.StartsWith('[') && said.EndsWith("~]", StringComparison.Ordinal));
        Check("the values are untouched", said.Contains("25", StringComparison.Ordinal) && said.Contains("Ann", StringComparison.Ordinal));
        Check("no plain letter is left in the rest", !said.Replace("Ann", "", StringComparison.Ordinal).Any(char.IsAsciiLetter));
        Check("a good third longer", said.Length >= "A 25-minute break for Ann".Length * 4 / 3);
        Check("short words grow too", Tr("On").Length >= 6);
        Eq("said twice is said once", Tr("On"), Tr(Tr("On")));
        Check("counts use the right one of the two", Plural(1, $"{1} file", $"{1} files").Length < Plural(2, $"{2} file", $"{2} files").Length);
        Check("it is not on anybody's list", !LanguageChoice.Available().Any(static l => l.Code == PretendLanguage.Code));
    }

    // ------------------------------------------------------------------

    private static string Attempt(Func<string> what)
    {
        try
        {
            return what();
        }
        catch (Exception ex)
        {
            return $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) _passed++;
        else _failed++;
        Console.WriteLine($"  {(ok ? "ok   " : "FAIL ")} {what}");
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        var ok = EqualityComparer<T>.Default.Equals(expected, actual);
        Check(ok ? what : $"{what}: expected {expected}, got {actual}", ok);
    }
}

/// <summary>The shared settings, serialised the way Islet.Core does it, which keeps its own copy to itself.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsText : System.Text.Json.Serialization.JsonSerializerContext;
