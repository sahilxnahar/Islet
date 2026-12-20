// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;
using Islet.Modules.TextReplace;

namespace Islet.Modules.TextReplace.Tests;

/// <summary>
/// Headless checks for the parts that can be wrong without looking wrong: CSV
/// round-tripping, word-boundary matching, case handling, and the Apple plist
/// import.
///
/// Ported from the standalone TextReplacements app's tests\Tests.cs. Run with
/// run-checks.ps1, or `dotnet run --project tests`. An optional CSV path on the
/// command line is additionally parsed and checked as real-world data.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length > 0 && args[0] == "--bench") return Bench.Run();
        if (args.Length > 0 && args[0] == "--bench-core") return Bench.RunCore();

        NativeChecks();
        CsvChecks();
        BoundaryChecks();
        CaseChecks();
        MatchChecks();
        StoreChecks();
        PlistChecks();
        PlistRoundTripChecks();
        MigrationChecks();
        RuleChecks();
        PlaceholderChecks();

        if (args.Length > 0) RealFileCheck(args[0]);

        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? $"All {_passed} checks passed."
            : $"{_passed} passed, {_failed} FAILED.");

        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------

    private static void NativeChecks()
    {
        Section("Native entry points");

        var unresolved = NativeEntryPoints.Unresolved();
        foreach (var failure in unresolved) Console.WriteLine("  " + failure);

        Eq("every P/Invoke resolves", 0, unresolved.Count);
    }


    /// <summary>
    /// The per-entry rules and phrase triggers. These are the parts where "it did
    /// nothing" is the failure mode, so each rule is checked for firing when it
    /// should AND staying quiet when it should not.
    /// </summary>
    private static void RuleChecks()
    {
        Section("Phrase triggers");

        var store = new ReplacementStore();
        store.SetAll([
            new Replacement("ty", "thank you"),
            new Replacement("ty so much", "thank you so very much"),
            new Replacement("see you soon", "See you soon!"),
            new Replacement("e.g", "for example"),
        ]);

        var match = ExpansionEngine.FindMatch(store, "see you soon", CaseMode.SmartCase, out var typed);
        Check("multi-word trigger matches", match?.Expansion == "See you soon!", typed);

        match = ExpansionEngine.FindMatch(store, "well see you soon", CaseMode.SmartCase, out typed);
        Check("multi-word trigger matches after other words", match?.Expansion == "See you soon!", typed);

        match = ExpansionEngine.FindMatch(store, "oversee you soon", CaseMode.SmartCase, out typed);
        Check("multi-word trigger does not fire mid-word", match is null, typed);

        match = ExpansionEngine.FindMatch(store, "e.g", CaseMode.SmartCase, out typed);
        Check("trigger containing punctuation matches", match?.Expansion == "for example", typed);

        match = ExpansionEngine.FindMatch(store, "ty so much", CaseMode.SmartCase, out typed);
        Check("longest trigger wins over its own prefix", match?.Expansion == "thank you so very much", typed);

        Check("short trigger is held back while a longer one is reachable",
            store.HasLongerTriggerStartingWith("ty "));
        Check("a complete long trigger holds nothing back",
            !store.HasLongerTriggerStartingWith("ty so much "));
        Check("an unrelated trigger holds nothing back",
            !store.HasLongerTriggerStartingWith("see you soon "));

        var shadows = store.FindPrefixShadows();
        Check("prefix shadow is reported", shadows.Contains("ty / ty so much"), string.Join(", ", shadows));
        Check("only real shadows are reported", shadows.Count == 1, string.Join(", ", shadows));

        // ---- rules ----

        Section("Per-entry rules");

        var ruled = new ReplacementStore();
        ruled.SetAll([
            new Replacement("off1", "never", Enabled: false),
            new Replacement("vb", "lower case", Case: CaseMode.Verbatim),
            new Replacement("arrow", "→", Mode: TriggerMode.Immediate),
            new Replacement("(c)", "©", Mode: TriggerMode.Anywhere),
            new Replacement("codeonly", "x", OnlyInApps: "code"),
            new Replacement("notepadnever", "y", NeverInApps: "notepad"),
        ]);

        match = ExpansionEngine.FindMatch(ruled, "off1", CaseMode.SmartCase, out typed);
        Check("a switched-off entry never matches", match is null, typed);

        match = ExpansionEngine.FindMatch(ruled, "arrow", CaseMode.SmartCase, out typed);
        Check("an instant entry is absent from the boundary index", match is null, typed);

        Check("instant entry is in the instant index",
            ruled.LookupInstant("arrow", CaseMode.SmartCase, atWordStart: true)?.Expansion == "→");
        Check("an Immediate entry needs a word start",
            ruled.LookupInstant("arrow", CaseMode.SmartCase, atWordStart: false) is null);
        Check("an Anywhere entry does not need a word start",
            ruled.LookupInstant("(c)", CaseMode.SmartCase, atWordStart: false)?.Expansion == "©");

        Eq("longest instant trigger is measured", 5, ruled.MaxInstantTriggerLength);
        Eq("boundary and instant lengths are kept apart", 12, ruled.MaxTriggerLength);

        // Per-entry case beats the global setting, in both directions.
        var verbatim = new Replacement("vb", "lower case", Case: CaseMode.Verbatim);
        Eq("per-entry Verbatim ignores typed capitals",
            "lower case", ExpansionEngine.ApplyCase("VB", verbatim, verbatim.Case!.Value));

        var smart = new Replacement("vb", "lower case", Case: CaseMode.SmartCase);
        Eq("per-entry SmartCase still capitalises",
            "LOWER CASE", ExpansionEngine.ApplyCase("VB", smart, smart.Case!.Value));

        // App scope.
        var onlyCode = new Replacement("x", "y", OnlyInApps: "code");
        Check("only-in allows the named app", onlyCode.AllowedIn("code"));
        Check("only-in allows it case-insensitively", onlyCode.AllowedIn("Code"));
        Check("only-in blocks another app", !onlyCode.AllowedIn("notepad"));
        Check("only-in blocks an unknown app", !onlyCode.AllowedIn(null));

        var notNotepad = new Replacement("x", "y", NeverInApps: "notepad; wordpad");
        Check("never-in blocks the named app", !notNotepad.AllowedIn("notepad"));
        Check("never-in blocks the second name too", !notNotepad.AllowedIn("wordpad"));
        Check("never-in allows another app", notNotepad.AllowedIn("code"));
        Check("never-in allows an unknown app", notNotepad.AllowedIn(null));

        Check("a .exe suffix is ignored",
            new Replacement("x", "y", OnlyInApps: "code.exe").AllowedIn("code"));

        Check("no scope means everywhere", new Replacement("x", "y").AllowedIn("anything"));

        // The filter lets a shorter unscoped trigger win where a longer scoped one
        // is not allowed here, rather than blocking the boundary altogether.
        var scoped = new ReplacementStore();
        scoped.SetAll([
            new Replacement("sig", "short signature"),
            new Replacement("my sig", "long signature", OnlyInApps: "outlook"),
        ]);

        match = ExpansionEngine.FindMatch(scoped, "my sig", CaseMode.SmartCase, out typed,
                                          r => r.AllowedIn("notepad"));
        Check("a scoped-out entry lets a shorter one win", match?.Expansion == "short signature", typed);

        match = ExpansionEngine.FindMatch(scoped, "my sig", CaseMode.SmartCase, out typed,
                                          r => r.AllowedIn("outlook"));
        Check("the scoped entry wins where it is allowed", match?.Expansion == "long signature", typed);

        // ---- CSV ----

        Section("Rules through CSV");

        var plain = CsvFile.Write([new Replacement("omw", "On my way!")]);
        Check("a plain list stays two columns",
            plain.StartsWith("shortcut,expands_to\r\n", StringComparison.Ordinal), plain);

        var withRules = new List<Replacement>
        {
            new("omw", "On my way!"),
            new("off1", "never", Enabled: false),
            new("arrow", "→", Mode: TriggerMode.Immediate),
            new("vb", "as stored", Case: CaseMode.Verbatim),
            new("scoped", "s", OnlyInApps: "code", NeverInApps: "notepad"),
        };

        var wide = CsvFile.Write(withRules);
        Check("one ruled entry widens the whole file",
            wide.StartsWith("shortcut,expands_to,enabled,case,mode,only_in,never_in\r\n", StringComparison.Ordinal),
            wide.Split('\n')[0]);

        var back = CsvFile.ReadReplacements(wide, out var skipped);
        Eq("every ruled row survives the round trip", withRules.Count, back.Count);
        Eq("no ruled row is skipped", 0, skipped);

        for (var i = 0; i < withRules.Count; i++)
        {
            Check($"row {i} round-trips exactly", back[i] == withRules[i],
                $"{back[i]} vs {withRules[i]}");
        }

        // An old two-column file, and anything the standalone app wrote, must still
        // load — with every rule at its default rather than at some parsed guess.
        var old = CsvFile.ReadReplacements("shortcut,expands_to\r\nomw,On my way!\r\n", out _);
        Eq("an old two-column file still loads", 1, old.Count);
        Check("an old row is enabled", old[0].Enabled);
        Check("an old row has no case opinion", old[0].Case is null);
        Check("an old row fires on a word boundary", old[0].Mode == TriggerMode.WordBoundary);
        Check("an old row has no app scope", old[0].OnlyInApps is null && old[0].NeverInApps is null);
        Check("an old row is plain", old[0].IsPlain);

        var headerless = CsvFile.ReadReplacements("omw,On my way!,no,verbatim,immediate,code,notepad\r\n", out _);
        Eq("a headerless wide row loads", 1, headerless.Count);
        Check("headerless enabled is read", !headerless[0].Enabled);
        Check("headerless case is read", headerless[0].Case == CaseMode.Verbatim);
        Check("headerless mode is read", headerless[0].Mode == TriggerMode.Immediate);

        // Columns are found by name, so a file whose columns are in another order
        // still reads correctly instead of silently loading rules into the wrong
        // fields.
        var reordered = CsvFile.ReadReplacements(
            "mode,shortcut,expands_to,enabled\r\nanywhere,(c),©,no\r\n", out _);
        Eq("a reordered header loads", 1, reordered.Count);
        Eq("reordered trigger is right", "(c)", reordered[0].Trigger);
        Eq("reordered expansion is right", "©", reordered[0].Expansion);
        Check("reordered mode is right", reordered[0].Mode == TriggerMode.Anywhere);
        Check("reordered enabled is right", !reordered[0].Enabled);

        Check("an unknown mode falls back to the word boundary",
            CsvFile.ReadReplacements("shortcut,expands_to,mode\r\nx,y,nonsense\r\n", out _)[0].Mode
                == TriggerMode.WordBoundary);

        Check("a blank case column means no opinion",
            CsvFile.ReadReplacements("shortcut,expands_to,case\r\nx,y,\r\n", out _)[0].Case is null);

        Check("an entry with rules is not plain", !withRules[1].IsPlain);
        Check("an entry without rules is plain", withRules[0].IsPlain);
    }
    private static void PlaceholderChecks()
    {
        Section("Placeholders");
        var today = DateTime.Now;
        var reads = 0;
        string Clip() { reads++; return "PASTED"; }

        Check("no brace means no work", !Placeholders.Any("plain text"));
        Check("a brace is noticed", Placeholders.Any("on {date}"));

        Eq("date uses the short date by default",
            "on " + today.ToString("d", CultureInfo.CurrentCulture),
            Placeholders.Expand("on {date}", Clip).Text);

        Eq("date takes a format",
            today.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture),
            Placeholders.Expand("{date:yyyy-MM-dd}", Clip).Text);

        Eq("date takes a positive day offset",
            today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.CurrentCulture),
            Placeholders.Expand("{date+1:yyyy-MM-dd}", Clip).Text);

        Eq("date takes a negative day offset",
            today.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.CurrentCulture),
            Placeholders.Expand("{date-7:yyyy-MM-dd}", Clip).Text);

        Eq("time takes a format",
            today.ToString("HH", CultureInfo.CurrentCulture),
            Placeholders.Expand("{time:HH}", Clip).Text);

        Eq("a bad format falls back instead of throwing",
            today.ToString("d", CultureInfo.CurrentCulture),
            Placeholders.Expand("{date:\"}", Clip).Text);

        // Case survives ApplyCase, which upper-cases the whole expansion when the
        // trigger was typed in capitals.
        Eq("placeholder names are case-insensitive",
            today.ToString("yyyy", CultureInfo.CurrentCulture),
            Placeholders.Expand("{DATE:yyyy}", Clip).Text);

        reads = 0;
        Eq("clipboard is substituted", "a PASTED b", Placeholders.Expand("a {clipboard} b", Clip).Text);
        Eq("clipboard is read once per expansion", 1, reads);

        reads = 0;
        _ = Placeholders.Expand("{clipboard} {clipboard}", Clip);
        Eq("clipboard is read once however often it appears", 1, reads);

        reads = 0;
        _ = Placeholders.Expand("no clipboard here {date}", Clip);
        Eq("clipboard is not read unless asked for", 0, reads);

        var cursor = Placeholders.Expand("Dear {cursor},\n\nRegards", Clip);
        Eq("cursor is removed from the text", "Dear ,\n\nRegards", cursor.Text);
        Eq("cursor counts back from the end", "Dear ,\n\nRegards".Length - 5, cursor.CaretFromEnd);

        Eq("cursor at the very end means no movement", 0,
            Placeholders.Expand("all done{cursor}", Clip).CaretFromEnd);

        Eq("only the first cursor counts", "ab".Length - 1,
            Placeholders.Expand("a{cursor}b{cursor}", Clip).CaretFromEnd);

        Eq("no cursor means no movement", 0, Placeholders.Expand("{date}", Clip).CaretFromEnd);

        Eq("a doubled brace is a literal brace", "{date}", Placeholders.Expand("{{date}", Clip).Text);
        Eq("an unknown placeholder is left alone", "x {wat} y", Placeholders.Expand("x {wat} y", Clip).Text);
        Eq("an unclosed brace is left alone", "50% of {x", Placeholders.Expand("50% of {x", Clip).Text);
        Eq("an empty placeholder is left alone", "{}", Placeholders.Expand("{}", Clip).Text);

        // JSON and code snippets are full of braces and must survive untouched.
        Eq("braces that are not placeholders survive",
            "function f() { return 1; }",
            Placeholders.Expand("function f() { return 1; }", Clip).Text);
    }

    private static void Check(string name, bool condition, string? detail = null)
    {
        if (condition) { _passed++; return; }

        _failed++;
        Console.WriteLine($"  FAIL  {name}{(string.IsNullOrEmpty(detail) ? "" : "  -> " + detail)}");
    }

    private static void Eq(string name, string? expected, string? actual) =>
        Check(name, string.Equals(expected, actual, StringComparison.Ordinal),
              $"expected [{Show(expected)}] got [{Show(actual)}]");

    private static void Eq(string name, int expected, int actual) =>
        Check(name, expected == actual, $"expected {expected} got {actual}");

    private static string Show(string? value) =>
        value is null
            ? "<null>"
            : value.Replace("\n", "\\n", StringComparison.Ordinal)
                   .Replace("\r", "\\r", StringComparison.Ordinal)
                   .Replace("\t", "\\t", StringComparison.Ordinal);

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
    }

    // ------------------------------------------------------------------

    private static void CsvChecks()
    {
        Section("CSV");

        var rows = CsvFile.Parse("a,b\r\nc,d\r\n");
        Eq("simple row count", 2, rows.Count);
        Eq("simple field", "d", rows[1][1]);

        // Quoted field containing a comma — the bank entries rely on this.
        rows = CsvFile.Parse("k,\"one, two\"\r\n");
        Eq("comma inside quotes", "one, two", rows[0][1]);

        // Embedded newline inside a quoted field — multi-line expansions.
        rows = CsvFile.Parse("k,\"line1\nline2\"\r\n");
        Eq("newline inside quotes", "line1\nline2", rows[0][1]);

        // CRLF inside a quoted field must normalise to LF.
        rows = CsvFile.Parse("k,\"line1\r\nline2\"\r\n");
        Eq("CRLF inside quotes normalised", "line1\nline2", rows[0][1]);

        rows = CsvFile.Parse("k,\"say \"\"hi\"\"\"\r\n");
        Eq("escaped quotes", "say \"hi\"", rows[0][1]);

        rows = CsvFile.Parse("a,b\r\n\r\nc,d\r\n");
        Eq("blank line skipped", 2, rows.Count);

        rows = CsvFile.Parse("a,b");
        Eq("no trailing newline", 1, rows.Count);

        // Round-trip, including every case that matters here.
        List<Replacement> original =
        [
            new("np", "No problem "),                    // trailing space
            new("multi", "a\nb\nc"),                     // newlines
            new("comma", "x, y, z"),                     // comma
            new("quote", "he said \"no\""),              // quotes
            new("uni", "∞ ₹ ✨ कहते"),
            new("kao", "(づ｡◕‿‿◕｡)づ"),
        ];

        var text = CsvFile.Write(original);
        var back = CsvFile.ReadReplacements(text, out var skipped);

        Eq("round-trip count", original.Count, back.Count);
        Eq("round-trip skipped", 0, skipped);

        for (var i = 0; i < original.Count; i++)
        {
            Eq($"round-trip trigger {i}", original[i].Trigger, back[i].Trigger);
            Eq($"round-trip expansion {i}", original[i].Expansion, back[i].Expansion);
        }

        // Trailing space specifically: easy to lose, and depended on.
        Check("trailing space preserved", back[0].Expansion.EndsWith(' '),
              $"got [{Show(back[0].Expansion)}]");

        var headerA = CsvFile.ReadReplacements("shortcut,expands_to\r\nomw,On my way!\r\n", out _);
        Eq("header shortcut/expands_to skipped", 1, headerA.Count);
        Eq("header value", "omw", headerA[0].Trigger);

        var headerB = CsvFile.ReadReplacements("Replace,With\r\nomw,On my way!\r\n", out _);
        Eq("header Replace/With skipped", 1, headerB.Count);

        var noHeader = CsvFile.ReadReplacements("omw,On my way!\r\n", out _);
        Eq("no header", 1, noHeader.Count);
        Eq("no header trigger", "omw", noHeader[0].Trigger);
    }

    private static void BoundaryChecks()
    {
        Section("Boundaries");

        Check("space is boundary", ExpansionEngine.IsBoundaryChar(' '));
        Check("return is boundary", ExpansionEngine.IsBoundaryChar('\n'));
        Check("tab is boundary", ExpansionEngine.IsBoundaryChar('\t'));
        Check("period is boundary", ExpansionEngine.IsBoundaryChar('.'));
        Check("question is boundary", ExpansionEngine.IsBoundaryChar('?'));
        Check("letter is not boundary", !ExpansionEngine.IsBoundaryChar('a'));
        Check("digit is not boundary", !ExpansionEngine.IsBoundaryChar('7'));

        // '@' must NOT be a boundary, or the "@@" trigger could never accumulate.
        Check("at sign is not boundary", !ExpansionEngine.IsBoundaryChar('@'),
              "the @@ trigger depends on this");
        Check("hash is not boundary", !ExpansionEngine.IsBoundaryChar('#'));

        Check("space starts a word", ExpansionEngine.IsStartBoundary(' '));
        Check("letter does not start a word", !ExpansionEngine.IsStartBoundary('a'));
        Check("digit does not start a word", !ExpansionEngine.IsStartBoundary('5'));
        Check("underscore does not start a word", !ExpansionEngine.IsStartBoundary('_'));
        Check("at sign starts a word", ExpansionEngine.IsStartBoundary('@'));
    }

    private static void CaseChecks()
    {
        Section("Case handling");

        var omw = new Replacement("omw", "On my way!");

        Eq("exact stays verbatim", "On my way!",
           ExpansionEngine.ApplyCase("omw", omw, CaseMode.SmartCase));
        Eq("ALL CAPS uppercases", "ON MY WAY!",
           ExpansionEngine.ApplyCase("OMW", omw, CaseMode.SmartCase));
        Eq("Title case capitalises first letter", "On my way!",
           ExpansionEngine.ApplyCase("Omw", omw, CaseMode.SmartCase));

        var email = new Replacement("eml", "sahil@example.com");
        Eq("title case on lowercase expansion", "Sahil@example.com",
           ExpansionEngine.ApplyCase("Eml", email, CaseMode.SmartCase));
        Eq("all caps on email", "SAHIL@EXAMPLE.COM",
           ExpansionEngine.ApplyCase("EML", email, CaseMode.SmartCase));

        // Verbatim ignores how it was typed — true macOS behaviour.
        Eq("verbatim ignores caps", "On my way!",
           ExpansionEngine.ApplyCase("OMW", omw, CaseMode.Verbatim));

        // A single-letter trigger typed capitalised is Title, not ALL CAPS.
        var single = new Replacement("i", "ice cream");
        Eq("single letter is title case", "Ice cream",
           ExpansionEngine.ApplyCase("I", single, CaseMode.SmartCase));

        // An expansion with no letters must survive the transform untouched.
        var rupee = new Replacement("inr", "₹");
        Eq("symbol expansion unchanged by caps", "₹",
           ExpansionEngine.ApplyCase("INR", rupee, CaseMode.SmartCase));

        // Non-Latin expansion: uppercasing must not corrupt it.
        var hindi = new Replacement("sd", "कहते हैं");
        Eq("devanagari survives uppercase", "कहते हैं",
           ExpansionEngine.ApplyCase("SD", hindi, CaseMode.SmartCase));
    }

    private static void MatchChecks()
    {
        Section("Matching");

        var store = new ReplacementStore();
        store.SetAll(
        [
            new("omw", "On my way!"),
            new("rl", "Running late"),
            new("@@", "me@example.com"),
            new("sah", "Sahil"),
            new("sahcoctag", "#QJG2UQUGJ"),
            new("INR", "rupee-upper"),
            new("inr", "rupee-lower"),
        ]);

        // Plain match at the start of the buffer.
        var match = ExpansionEngine.FindMatch(store, "omw", CaseMode.SmartCase, out var typed);
        Check("matches at buffer start", match is not null && match.Expansion == "On my way!");
        Eq("typed text captured", "omw", typed);

        match = ExpansionEngine.FindMatch(store, "hello omw", CaseMode.SmartCase, out typed);
        Check("matches after space", match is not null);

        // The critical negative: must NOT fire inside a word.
        match = ExpansionEngine.FindMatch(store, "curl", CaseMode.SmartCase, out typed);
        Check("does not fire inside a word (curl / rl)", match is null, typed);

        match = ExpansionEngine.FindMatch(store, "homw", CaseMode.SmartCase, out typed);
        Check("does not fire mid-word (homw / omw)", match is null, typed);

        // Longest match wins.
        ExpansionEngine.FindMatch(store, "sahcoctag", CaseMode.SmartCase, out typed);
        Eq("longest match wins", "sahcoctag", typed);

        match = ExpansionEngine.FindMatch(store, "hi @@", CaseMode.SmartCase, out typed);
        Check("@@ matches after space", match is not null && match.Expansion == "me@example.com",
              match?.Expansion ?? "no match");

        // @@ must not fire glued to the end of a word — a real email address.
        match = ExpansionEngine.FindMatch(store, "sahil@@", CaseMode.SmartCase, out typed);
        Check("@@ does not fire inside an address", match is null, typed);

        // Exact case wins over the case-insensitive fallback.
        match = ExpansionEngine.FindMatch(store, "INR", CaseMode.SmartCase, out typed);
        Eq("exact-case match preferred (INR)", "rupee-upper", match?.Expansion);
        match = ExpansionEngine.FindMatch(store, "inr", CaseMode.SmartCase, out typed);
        Eq("exact-case match preferred (inr)", "rupee-lower", match?.Expansion);

        // The fallback still works for a trigger with no exact twin.
        match = ExpansionEngine.FindMatch(store, "OMW", CaseMode.SmartCase, out typed);
        Check("case-insensitive fallback", match is not null);

        // ExactOnly refuses the fallback.
        match = ExpansionEngine.FindMatch(store, "OMW", CaseMode.ExactOnly, out typed);
        Check("ExactOnly refuses case-insensitive match", match is null, typed);
        match = ExpansionEngine.FindMatch(store, "omw", CaseMode.ExactOnly, out typed);
        Check("ExactOnly still matches exact", match is not null);

        match = ExpansionEngine.FindMatch(store, "zzz", CaseMode.SmartCase, out typed);
        Check("no match for unknown text", match is null);

        match = ExpansionEngine.FindMatch(store, "", CaseMode.SmartCase, out typed);
        Check("no match for empty buffer", match is null);

        // After punctuation, a trigger is at a word start.
        match = ExpansionEngine.FindMatch(store, "(omw", CaseMode.SmartCase, out typed);
        Check("matches after an opening bracket", match is not null);
    }

    private static void StoreChecks()
    {
        Section("Store");

        var store = new ReplacementStore();
        List<Replacement> items = [new("a", "1"), new("bb", "2"), new("cccccc", "3")];
        store.SetAll(items);

        Eq("count", 3, store.Count);
        Eq("max trigger length", 6, store.MaxTriggerLength);

        Check("TriggerExists finds existing", store.TriggerExists("bb", null));
        Check("TriggerExists ignores self", !store.TriggerExists("bb", items[1]));
        Check("TriggerExists is case sensitive", !store.TriggerExists("BB", null));

        // Merge: add new, keep existing.
        List<Replacement> incoming =
        [
            new("a", "CHANGED"),
            new("new", "9"),
            new("bb", "2"),          // identical
        ];

        store.Merge(incoming, overwriteExisting: false, out var added, out var updated, out var unchanged);
        Eq("merge added", 1, added);
        Eq("merge updated (no overwrite)", 0, updated);
        Eq("merge unchanged", 2, unchanged);
        Eq("merge kept original value", "1", store.Lookup("a", CaseMode.SmartCase)?.Expansion);

        store.Merge(incoming, overwriteExisting: true, out added, out updated, out unchanged);
        Eq("merge overwrite added", 0, added);
        Eq("merge overwrite updated", 1, updated);
        Eq("merge overwrote value", "CHANGED", store.Lookup("a", CaseMode.SmartCase)?.Expansion);

        // Add / Replace / Remove keep the index in step.
        var fresh = new ReplacementStore();
        var first = new Replacement("one", "1");
        fresh.Add(first);
        Eq("add indexes the trigger", "1", fresh.Lookup("one", CaseMode.SmartCase)?.Expansion);

        fresh.Replace(first, new Replacement("one", "ONE"));
        Eq("replace reindexes", "ONE", fresh.Lookup("one", CaseMode.SmartCase)?.Expansion);
        Eq("replace keeps the count", 1, fresh.Count);

        // Two rows with identical content: removing one must leave the other.
        var twin = new Replacement("dup", "same");
        var otherTwin = new Replacement("dup", "same");
        fresh.Add(twin);
        fresh.Add(otherTwin);
        fresh.Remove(twin);
        Eq("remove takes exactly one of two identical rows", 2, fresh.Count);
        Check("remove left the other twin", fresh.Lookup("dup", CaseMode.SmartCase) is not null);

        // Case collisions.
        var collide = new ReplacementStore();
        collide.SetAll([new("INR", "x"), new("inr", "y"), new("omw", "z")]);
        Eq("case collisions detected", 1, collide.FindCaseCollisions().Count);
    }

    private static void PlistChecks()
    {
        Section("Apple plist import");

        const string Xml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<plist version=\"1.0\"><dict><key>NSUserDictionaryReplacementItems</key><array>\n" +
            "  <dict><key>on</key><integer>1</integer><key>replace</key><string>omw</string>" +
            "<key>with</key><string>On my way!</string></dict>\n" +
            "  <dict><key>on</key><integer>1</integer><key>replace</key><string>inr</string>" +
            "<key>with</key><string>₹</string></dict>\n" +
            "  <dict><key>on</key><integer>0</integer><key>replace</key><string>off</string>" +
            "<key>with</key><string>disabled</string></dict>\n" +
            "  <dict><key>shortcut</key><string>alt</string><key>phrase</key>" +
            "<string>alternate keys</string></dict>\n" +
            "</array></dict></plist>";

        var path = Path.Combine(Path.GetTempPath(), $"islet-tr-check-{Guid.NewGuid():N}.plist");

        try
        {
            File.WriteAllText(path, Xml, new UTF8Encoding(false));
            var items = ApplePlist.ReadFile(path, out var skipped);

            Eq("plist imported count", 3, items.Count);
            Eq("plist disabled row skipped", 1, skipped);

            Check("plist replace/with pair read",
                  items.Exists(r => r.Trigger == "omw" && r.Expansion == "On my way!"));
            Check("plist unicode read",
                  items.Exists(r => r.Trigger == "inr" && r.Expansion == "₹"));
            Check("plist shortcut/phrase spelling read",
                  items.Exists(r => r.Trigger == "alt" && r.Expansion == "alternate keys"));

            Check("xml plist is not reported as binary", !ApplePlist.IsBinaryPlist(path));
            Check("xml plist looks like a plist", ApplePlist.LooksLikePlist(path));
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Export is new here — the original only imported — so what it writes has to
    /// come back in unchanged.
    /// </summary>
    private static void PlistRoundTripChecks()
    {
        Section("Apple plist export");

        List<Replacement> original =
        [
            new("omw", "On my way!"),
            new("amp", "Ben & Jerry's"),           // & must be escaped
            new("tag", "a <b> c"),                 // angle brackets must be escaped
            new("multi", "line1\nline2"),
            new("uni", "₹ कहते"),
        ];

        var path = Path.Combine(Path.GetTempPath(), $"islet-tr-check-{Guid.NewGuid():N}.plist");

        try
        {
            File.WriteAllText(path, ApplePlist.Write(original), new UTF8Encoding(false));
            var back = ApplePlist.ReadFile(path, out var skipped);

            Eq("plist export round-trip count", original.Count, back.Count);
            Eq("plist export skipped", 0, skipped);

            for (var i = 0; i < original.Count && i < back.Count; i++)
            {
                Eq($"plist export trigger {i}", original[i].Trigger, back[i].Trigger);
                Eq($"plist export expansion {i}", original[i].Expansion, back[i].Expansion);
            }
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    /// <summary>
    /// The one-time copy from the standalone app. The rule that matters most is
    /// negative: that app may be running right now, so its file must come back
    /// byte-for-byte unchanged.
    /// </summary>
    private static void MigrationChecks()
    {
        Section("Copying the old app's list");

        var legacy = Path.Combine(Path.GetTempPath(), $"islet-tr-legacy-{Guid.NewGuid():N}.csv");

        try
        {
            File.WriteAllText(legacy,
                "shortcut,expands_to\r\nomw,On my way!\r\nnp,\"No problem \"\r\n",
                new UTF8Encoding(true));

            var before = File.ReadAllBytes(legacy);
            var writtenAt = File.GetLastWriteTimeUtc(legacy);

            Eq("counts what the old list holds", 2, LegacyList.Count(legacy));

            var options = new TextReplaceOptions();
            var store = new ReplacementStore();

            Check("offered on a first run with an empty list",
                  LegacyList.ShouldOffer(options, store, legacy));

            Check("not offered when the file is not there",
                  !LegacyList.ShouldOffer(options, store, legacy + ".missing"));

            // Copy in, and keep anything already on this side.
            store.SetAll([new("np", "mine, not theirs")]);

            Check("not offered once there is a list here",
                  !LegacyList.ShouldOffer(options, store, legacy));

            Eq("copies only what is new", 1, LegacyList.CopyInto(store, legacy));
            Eq("the copy does not overwrite what is here", "mine, not theirs",
               store.Lookup("np", CaseMode.SmartCase)?.Expansion);
            Eq("the copy brings the rest across", "On my way!",
               store.Lookup("omw", CaseMode.SmartCase)?.Expansion);

            // Running it twice must be a no-op, not a duplicate.
            Eq("copying again adds nothing", 0, LegacyList.CopyInto(store, legacy));
            Eq("copying again does not duplicate rows", 2, store.Count);

            Check("the old app's file is byte-for-byte unchanged",
                  File.ReadAllBytes(legacy).AsSpan().SequenceEqual(before));
            Check("the old app's file was not even re-stamped",
                  File.GetLastWriteTimeUtc(legacy) == writtenAt);

            options.MigrationOffered = true;
            Check("asked once and then never again",
                  !LegacyList.ShouldOffer(options, new ReplacementStore(), legacy));
        }
        finally
        {
            try { File.Delete(legacy); } catch (IOException) { }
        }
    }

    /// <summary>Parses a real exported file, if one is given on the command line.</summary>
    private static void RealFileCheck(string path)
    {
        Section($"Real export: {Path.GetFileName(path)}");

        if (!File.Exists(path)) { Check("file exists", false, path); return; }

        var items = CsvFile.ReadFile(path, out var skipped);
        Console.WriteLine($"  parsed {items.Count} rows, skipped {skipped}");
        Check("parsed some rows", items.Count > 0);
        Eq("nothing skipped", 0, skipped);

        int multiline = 0, nonAscii = 0, trailingSpace = 0, longest = 0;

        foreach (var item in items)
        {
            if (item.Expansion.Contains('\n', StringComparison.Ordinal)) multiline++;
            if (item.Expansion.Any(c => c > 127)) nonAscii++;
            if (item.Expansion.EndsWith(' ')) trailingSpace++;
            if (item.Expansion.Length > longest) longest = item.Expansion.Length;

            // Only a trailing boundary character makes a word-boundary trigger
            // unreachable. One in the middle is what a phrase trigger is made of.
            Check($"trigger can finish being typed: {item.Trigger}",
                  item.Mode != TriggerMode.WordBoundary
                  || !ExpansionEngine.IsBoundaryChar(item.Trigger[^1]),
                  "a trigger ending in a boundary character could never fire");
        }

        Console.WriteLine($"  multi-line: {multiline}, non-ASCII: {nonAscii}, " +
                          $"trailing space: {trailingSpace}, longest expansion: {longest} chars");

        // Does enabling "prefer longer triggers" change how this real list behaves?
        // If any trigger begins another, a short one that fires today would start
        // waiting instead, and that is worth knowing before it is the default.
        var real = new ReplacementStore();
        real.SetAll(items);
        var shadows = real.FindPrefixShadows();

        Console.WriteLine(shadows.Count == 0
            ? "  no prefix shadows: deferral changes nothing for this list"
            : $"  prefix shadows ({shadows.Count}): {string.Join(", ", shadows.Take(10))}");


        // Round-trip the real data through write and read.
        var back = CsvFile.ReadReplacements(CsvFile.Write(items), out _);
        Eq("real file round-trip count", items.Count, back.Count);

        var mismatches = 0;
        for (var i = 0; i < items.Count && i < back.Count; i++)
        {
            if (!string.Equals(items[i].Trigger, back[i].Trigger, StringComparison.Ordinal)
                || !string.Equals(items[i].Expansion, back[i].Expansion, StringComparison.Ordinal))
            {
                mismatches++;
            }
        }

        Eq("real file round-trip mismatches", 0, mismatches);

        // Every trigger must actually be reachable by the matcher.
        var store = new ReplacementStore();
        store.SetAll(items);

        var unreachable = 0;
        foreach (var item in items)
        {
            var match = ExpansionEngine.FindMatch(store, "x " + item.Trigger, CaseMode.SmartCase, out var typed);
            if (match is null || !string.Equals(typed, item.Trigger, StringComparison.Ordinal)) unreachable++;
        }

        Eq("every real trigger is reachable", 0, unreachable);
    }
}
