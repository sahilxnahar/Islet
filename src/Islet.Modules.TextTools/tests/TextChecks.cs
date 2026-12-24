// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;

namespace Islet.Modules.TextTools.Tests;

/// <summary>What is done to text, before anybody's program is involved.</summary>
internal static partial class Checks
{
    private static void CaseChecks()
    {
        Is("upper", TextOps.Upper("straße, naïve 3rd"), "STRAßE, NAÏVE 3RD");
        Is("lower", TextOps.Lower("NAÏVE Text"), "naïve text");
        Is("title, with names that have capitals of their own", TextOps.Title("the iPhone and NASA's don't-care state"), "The iPhone And NASA's Don't-Care State");
        Is("title, from text that was shouted", TextOps.Title("THE QUICK BROWN FOX"), "The Quick Brown Fox");
        Is("sentence", TextOps.Sentence("THIS IS LOUD. I'M SURE! IS IT? YES"), "This is loud. I'm sure! Is it? Yes");
        Is("sentence, where some words mean their capitals", TextOps.Sentence("hello world. my iPhone works.\nnew line"), "Hello world. My iPhone works.\nNew line");
        Is("a full stop inside a word ends nothing", TextOps.Sentence("see example.com for it"), "See example.com for it");
        Is("Hindi has no capitals, and nothing is lost", TextOps.Title("दो सखियाँ लखनऊ में"), "दो सखियाँ लखनऊ में");
        Is("line breaks of every sort survive", TextOps.Upper("a\r\nb\rc\nd"), "A\r\nB\rC\nD");
        Is("nothing gives nothing", TextOps.Sentence("") + TextOps.Title(""), "");
    }

    private static void SpaceChecks()
    {
        Is("spaces", TextOps.TidySpaces("  too   many \t spaces \r\n\r\n\r\n\r\nhere  "), "too many spaces\n\nhere");
        Is("the spaces that a web page brings", TextOps.TidySpaces("a\u00A0\u00A0b\u200B c\uFEFF"), "a b c");
        Is("the joiners of Hindi stay", TextOps.TidySpaces("क्\u200Dष  शक्\u200Cति"), "क्\u200Dष शक्\u200Cति");
        Is("broken lines", TextOps.JoinLines("This is a para-\r\ngraph from\r\na PDF.\r\n\r\nAnd another\r\none."), "This is a paragraph from a PDF.\n\nAnd another one.");
        Is("a list stays a list", TextOps.JoinLines("Buy:\n- milk\n- eggs and\nbread\n1. one\n2) two"), "Buy:\n- milk\n- eggs and bread\n1. one\n2) two");
        Is("a word that has its hyphen keeps it", TextOps.JoinLines("well-\nKnown"), "well- Known");
        Is("a soft hyphen goes", TextOps.JoinLines("para\u00AD\ngraph"), "paragraph");
        Is("quotes go around the words and not the spaces", TextOps.Wrap(" word \r\n", "\"", "\""), " \"word\" \r\n");
        Is("brackets", TextOps.Wrap("a b", "(", ")"), "(a b)");
        Is("around nothing goes nothing", TextOps.Wrap("  ", "(", ")"), "  ");
        Is("plain text has one sort of line break and no pictures", TextOps.Plain("a\r\nb\rc\vd\u2028e\uFFFC"), "a\nb\nc\nd\ne");
    }

    private static void CountChecks()
    {
        Is("words, characters and lines", TextOps.Count("Hello, big world.\r\nTwo lines"), new TextOps.Counts(5, 26, 23, 2));
        Is("a dash is no word", TextOps.Count("one - two — three").Words, 3);
        Is("कि is one character, and so is a flag", TextOps.Count("कि🇮🇳").Characters, 2);
        Is("nothing", TextOps.Count("  "), new TextOps.Counts(0, 2, 0, 1));
        var began = Stopwatch.GetTimestamp();
        var book = string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", Grabber.Longest / 45));
        _ = (TextOps.Count(book), TextOps.Sentence(book), TextOps.JoinLines(book), TextOps.TidySpaces(book));
        var took = Stopwatch.GetElapsedTime(began);
        Check("the longest text there may be is counted and changed in a moment", took.TotalSeconds < 5, $"{took.TotalSeconds:0.0} s");
    }

    private static void LinkChecks()
    {
        Is("a link", Links.Page("https://example.com/a?b=c"), "https://example.com/a?b=c");
        Is("one in a sentence, without its full stop", Links.Page("see www.example.com/x."), "https://www.example.com/x");
        Is("in brackets", Links.Page("(https://en.wikipedia.org/wiki/Bar_(unit))"), "https://en.wikipedia.org/wiki/Bar_(unit)");
        Is("without https", Links.Page("example.co.uk/path"), "https://example.co.uk/path");
        Is("two links are not one", Links.Page("https://a.com https://b.com"), null);
        Is("the same one twice is", Links.Page("https://a.com/ https://a.com/"), "https://a.com/");
        foreach (var no in (string[])["notes.txt", "end.Then", "file:///C:/x.exe", "javascript:alert(1)", "ms-settings:speech", "https://bank.com@evil.example/", "3.14", "someone@example.com"])
            Is($"no link in {no}", Links.Page(no), null);
        Is("an address", Links.Email("Write to jane.doe+x@example.co.in, please"), "jane.doe+x@example.co.in");
        Is("two addresses are not one", Links.Email("a@b.com c@d.com"), null);
        Is("an address cannot bring a subject or a copy with it", Links.MailTo("a&cc=b@example.com"), "mailto:a%26cc%3Db@example.com");
        Is("a search", Links.Search("cats & dogs\r\n#1", "duckduckgo"), "https://duckduckgo.com/?q=cats%20%26%20dogs%20%231");
        Is("a site that is not in the list is the first one", Links.Search("x", "nonsense"), "https://www.google.com/search?q=x");
        Check("a long text is cut between words", Links.Search(string.Concat(Enumerable.Repeat("word ", 1000)), "google") is { Length: < 700 } cut && cut.EndsWith("word", StringComparison.Ordinal));
        var began = Stopwatch.GetTimestamp();
        _ = (Links.Page(new string('a', 4000)), Links.Email(new string('a', 4000)), Links.Page(string.Concat(Enumerable.Repeat("a.", 2000))), Links.Email(string.Concat(Enumerable.Repeat("a@a-", 1000))));
        Check("text that is made to be slow is not", Stopwatch.GetElapsedTime(began).TotalSeconds < 1.5);
    }

    private static void ActionChecks()
    {
        static string Fits(string text) => string.Join(' ', TextActions.All.Where(a => a.Suits(text)).Select(a => a.Id));
        Is("plain words", Fits("hello big world"), "search copy read upper title sentence count quotes brackets");
        Is("a link", Fits("https://example.com/").Split(' ')[0], "link");
        Is("an address", Fits("a@example.com").Split(' ')[0], "email");
        Is("Hindi is not offered another case", Fits("दो सखियाँ"), "search copy read count quotes brackets");
        Check("spaces are tidied only where they are untidy, and lines joined only where there are some",
            Fits("a  b").Contains("spaces", StringComparison.Ordinal) && !Fits("a  b").Contains("lines", StringComparison.Ordinal) && Fits("a\r\nb").Contains("lines", StringComparison.Ordinal));
        Check("only another sort of line break is not a change", !Fits("One.\r\n\r\nTwo.").Contains("spaces", StringComparison.Ordinal));
        Check("each action has its own name, id and sign", new[] { TextActions.All.Select(a => a.Id), TextActions.All.Select(a => a.Name()), TextActions.All.Select(a => a.Command()), TextActions.All.Select(a => a.Sign) }.All(l => l.Distinct().Count() == TextActions.All.Length));
    }

    private static void OptionChecks()
    {
        Check("the data folder is a throwaway one", Core.Log.Directory.Contains("islet-checks", StringComparison.Ordinal));
        var first = TextToolsOptions.Load();
        Check("with no file: every action, and the bar does not come by itself", first.Chosen.Count() == TextActions.All.Length && first is { ShowByItself: false, Speed: 1, SearchWith: "google" });
        first.Move("count", -1);
        first.Switch("search", false);
        first.Voices["en"] = "somebody";
        (first.ShowByItself, first.Speed) = (true, 1.5);
        first.Save();
        var again = TextToolsOptions.Load();
        Check("the choices come back", again.Actions.SequenceEqual(first.Actions) && again is { ShowByItself: true, Speed: 1.5 } && again.Voices["en"] == "somebody" && again.Chosen.All(a => a.Id != "search"));
        Check("the first cannot go up, nor the last down", !again.Move("link", -1) && !again.Move("brackets", 1) && !again.Move("nothing", 1));
        var odd = TextToolsOptions.Parse("""{ "Actions": [ { "Id": "count", "On": true }, null, { "Id": "gone", "On": true }, { "Id": "count", "On": false } ], "Voices": null, "Speed": 40, "SearchWith": "x" }""");
        Check("a file that somebody has edited is put right, and new actions come at the end", odd.Actions.Count == TextActions.All.Length && odd.Actions[0] is { Id: "count", On: true } && odd is { Speed: 1, SearchWith: "google", Voices.Count: 0 });
        File.WriteAllText(TextToolsOptions.FilePath, "{ nonsense");
        Check("a damaged file gives the defaults", TextToolsOptions.Load() is { ShowByItself: false } mended && mended.Chosen.Count() == TextActions.All.Length);
        File.Delete(TextToolsOptions.FilePath);
        first.Reset();
        Check("starting again brings all of them back", first.Chosen.Select(a => a.Id).SequenceEqual(TextActions.All.Select(a => a.Id)));
    }
}
