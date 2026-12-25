// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using static Islet.Modules.Files.Tests.Checks;

namespace Islet.Modules.Files.Tests;

internal static class RenameChecks
{
    internal static void Run()
    {
        Rules();
        Names();
        Plans();
        Swaps();
        FailsHalfway();
        KilledHalfway();
        ReallyKilled();
        UndoLater();
        JournalFile();
        Collecting();
    }

    private static string Apply(RenameRules rules, string name, int index = 0, DateTime? date = null) =>
        rules.Compile()(name, index, date);

    private static void Rules()
    {
        Section("New names from old ones");
        Eq("plain text", "trip 1.jpg", Apply(new() { Find = "IMG_", Replace = "trip " }, "IMG_1.jpg"));
        Eq("without case", "b.jpg", Apply(new() { Find = "aA", Replace = "b" }, "Aa.jpg"));
        Eq("with case, not found", "Aa.jpg", Apply(new() { Find = "aA", Replace = "b", MatchCase = true }, "Aa.jpg"));
        Eq("the extension is not searched", "photo.jpg", Apply(new() { Find = "jpg", Replace = "png" }, "photo.jpg"));
        Eq("plain text does not mean a pattern", "a-b.txt", Apply(new() { Find = ".", Replace = "-" }, "a.b.txt"));
        Eq("a plain replacement keeps its dollar", "$1.txt", Apply(new() { Find = "x", Replace = "$1" }, "x.txt"));
        Eq("a pattern with groups", "2024 report.txt",
            Apply(new() { Find = @"(\w+) (\d+)", Replace = "$2 $1", UsePattern = true }, "report 2024.txt"));
        Eq("title case", "My Holiday Photo.JPG", Apply(new() { Case = LetterCase.Title }, "MY holiday PHOTO.JPG"));
        Eq("sentence case past an underscore", "_My photo.jpg", Apply(new() { Case = LetterCase.Sentence }, "_MY PHOTO.jpg"));
        Eq("lower case leaves the extension", "abc.JPG", Apply(new() { Case = LetterCase.Lower }, "ABC.JPG"));
        Eq("extension to lower case", "ABC.jpg", Apply(new() { Extension = ExtensionChange.Lower }, "ABC.JPG"));
        Eq("a new extension, with or without its dot", "a.md", Apply(new() { Extension = ExtensionChange.Replace, NewExtension = ".md" }, "a.txt"));
        Eq("no extension at all", "a", Apply(new() { Extension = ExtensionChange.Replace, NewExtension = "" }, "a.txt"));
        Eq("only the last part is the extension", "a.tar.zip", Apply(new() { Extension = ExtensionChange.Replace, NewExtension = "zip" }, "a.tar.gz"));
        Eq("a name that is all extension is a name", ".gitignore 001", Apply(new() { Number = Place.After }, ".gitignore"));
        Eq("numbers", "012 a.txt", Apply(new() { Number = Place.Before, NumberFrom = 10 }, "a.txt", 2));
        Eq("in steps", "a-0030.txt", Apply(new() { Number = Place.After, NumberFrom = 10, NumberStep = 10, NumberDigits = 4, Separator = "-" }, "a.txt", 2));
        Eq("a new name and a number", "Holiday 007.jpg", Apply(new() { NewName = "Holiday", Number = Place.After }, "x.jpg", 6));
        Eq("a date before", "2024-02-29_a.txt", Apply(new() { Date = Place.Before, Separator = "_" }, "a.txt", 0, new DateTime(2024, 2, 29)));
        Eq("a date and a number", "a 20240229 001.txt",
            Apply(new() { Date = Place.After, DateFormat = "yyyyMMdd", Number = Place.After }, "a.txt", 0, new DateTime(2024, 2, 29)));
        Ok("a broken pattern is explained", new RenameRules { Find = "(", UsePattern = true }.PatternProblem() is not null);
        Ok("and is only a pattern when it is one", new RenameRules { Find = "(" }.PatternProblem() is null);
    }

    private static void Names()
    {
        Section("Names Windows does not allow");
        foreach (var bad in new[]
        {
            "", "a<b", "a>b", "a:b", "a\"b", "a/b", "a\\b", "a|b", "a?b", "a*b", "a\tb", "a\0b", "a.", "a ", ".", "..",
            "CON", "con.txt", "Nul", "NUL .txt", "com1.log", "LPT9", "COM\u00B2.txt", "conout$", "aux.tar.gz", "a\uD83D.txt", new string('a', 256),
        })
        {
            Ok($"[{(bad.Length > 20 ? "256 letters" : bad.Replace("\0", "\\0", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal).Replace("\uD83D", "half a pair", StringComparison.Ordinal))}]", NameCheck.Problem(bad) is not null);
        }

        foreach (var good in new[] { "a", ".gitignore", "a.b.c", "console.txt", "com10.txt", "com0", "null", "a b", " a", "\uD83D\uDE00.txt", "été.txt", new string('a', 255) })
            Ok($"allowed: [{(good.Length > 20 ? "255 letters" : good)}]", NameCheck.Problem(good) is null, NameCheck.Problem(good));
    }

    // ---- plans -------------------------------------------------------------

    private static RenameItem Item(string path) => new(path, File.GetLastWriteTime(path), File.GetCreationTime(path));

    private static RenamePlan PlanFor(Sandbox box, RenameRules rules, params string[] names) =>
        RenamePlan.Build([.. names.Select(n => Item(box.At(n)))], rules);

    /// <summary>A plan with exactly these names, for shapes no rule makes by itself. Built through the real checks.</summary>
    private static RenamePlan Exactly(Sandbox box, params (string From, string To)[] names)
    {
        // A pattern cannot say "a to b and b to a", so each file is given its name by number.
        var items = names.Select(n => Item(box.At(n.From))).ToList();
        var rows = items.Zip(names, (i, n) => new RenameRow(i, n.To, RowState.Ready, null)).ToList();
        return new RenamePlan(rows, null);
    }

    private static void Plans()
    {
        Section("Every new name is checked before anything happens");
        using var box = new Sandbox();
        foreach (var name in new[] { "a.txt", "b.txt", "C.txt", "photo1.jpg", "photo2.jpg", "keep.txt" }) box.File(name);
        Directory.CreateDirectory(box.At("folder.txt"));
        var before = box.Picture();

        var same = PlanFor(box, new() { NewName = "x" }, "a.txt", "b.txt");
        Ok("two files, one name: both refused", same is { Refused: 2, CanRun: false });

        var there = PlanFor(box, new() { Find = "a", Replace = "KEEP" }, "a.txt");
        Ok("a file already there, in other case", there is { Refused: 1, CanRun: false });

        Ok("a folder already there counts", PlanFor(box, new() { Find = "a", Replace = "folder" }, "a.txt").Refused == 1);

        var unmoved = PlanFor(box, new() { Find = "a", Replace = "b" }, "a.txt", "b.txt");
        Ok("a file in the list that is not changing counts", unmoved.Rows[0].State == RowState.Refused && unmoved.Rows[1].State == RowState.Same);

        var shift = PlanFor(box, new() { Find = @"photo1", Replace = "photo2" }, "photo1.jpg");
        Ok("the next one along is in the way when it is not in the list", shift.Refused == 1);
        var chain = PlanFor(box, new() { NewName = "photo", Number = Place.After, Separator = "", NumberDigits = 1, NumberFrom = 2 }, "photo1.jpg", "photo2.jpg");
        Ok("and not when it is moving along too", chain is { Ready: 2, CanRun: true });

        Ok("only the case", PlanFor(box, new() { Case = LetterCase.Lower }, "C.txt") is { Ready: 1, CanRun: true });
        Ok("nothing to do is not something to run", PlanFor(box, new(), "a.txt") is { Ready: 0, CanRun: false });
        Ok("a name that is not allowed", PlanFor(box, new() { Find = "a", Replace = "a?" }, "a.txt").Refused == 1);
        Ok("nothing left of the name", PlanFor(box, new() { Find = "a", Replace = "", Extension = ExtensionChange.Replace }, "a.txt").Refused == 1);
        Ok("no date taken is refused, not guessed", PlanFor(box, new() { Date = Place.Before, DateFrom = DateSource.Taken }, "a.txt").Refused == 1);
        Ok("unless asked to", PlanFor(box, new() { Date = Place.Before, DateFrom = DateSource.TakenOrChanged }, "a.txt").Ready == 1);
        Ok("one bad row stops them all", PlanFor(box, new() { Find = "a", Replace = "a?" }, "a.txt", "b.txt").CanRun == false);

        var watch = Stopwatch.StartNew();
        var runaway = RenamePlan.Build([Item(box.File(new string('a', 60) + "!.txt"))], new() { Find = "^(a+)+$", UsePattern = true });
        Ok($"a pattern that never ends is stopped ({watch.ElapsedMilliseconds} ms)", runaway is { Problem: not null, CanRun: false });
        File.Delete(box.At(new string('a', 60) + "!.txt"));

        var deep = box.At(string.Join('\\', Enumerable.Repeat(new string('d', 40), 5)));
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "a.txt"), "deep");
        Ok("longer than other programs can open", RenamePlan.Build([Item(Path.Combine(deep, "a.txt"))], new() { NewName = new string('n', 100) }).Refused == 1);

        Eq("and after all that nothing has moved", before, box.Picture());
    }

    // ---- doing it ----------------------------------------------------------

    private static void Swaps()
    {
        Section("Changing places, and changing only the case");
        using var box = new Sandbox();
        box.File("a", "A"); box.File("b", "B"); box.File("c", "C"); box.File("d", "D"); box.File("Case.TXT", "x");
        var before = box.Picture();
        using var records = new Sandbox();
        var journal = new RenameJournal(records.At("undo"));
        var runner = new RenameRunner(journal);
        var result = runner.Run(Exactly(box, ("a", "b"), ("b", "a"), ("c", "d"), ("d", "e"), ("Case.TXT", "case.txt")));
        Ok("it worked", result is { Worked: true, Changed: 5 }, result.Problem);
        Eq("a and b swapped, c and d moved along, and the case", "a=B | b=A | case.txt=x | d=C | e=D", box.Picture());

        var undone = runner.Undo();
        Ok("undone", undone is { Worked: true, Changed: 5 }, undone.Problem);
        Eq("exactly as it was", before, box.Picture());
        Ok("and there is nothing more to undo", journal.Read() is null && !runner.Undo().Worked);

        // Round a circle of three, one of them only in other case.
        runner.Run(Exactly(box, ("a", "B"), ("b", "C"), ("c", "A")));
        Eq("a circle of three", "A=C | B=A | C=B | Case.TXT=x | d=D", box.Picture());
        runner.Undo();
        Eq("and back", before, box.Picture());

        Section("A plan that is out of date");
        var late = new RenameRunner(journal);
        var plan = Exactly(box, ("a", "new"), ("c", "newer"));
        box.File("newer", "came later");
        Ok("a file that has turned up since is not replaced", late.Run(plan) is { Worked: false, Changed: 0, Unfinished: false });
        Eq("its contents are its own", "came later", File.ReadAllText(box.At("newer")));
        Ok("and nothing else moved", File.Exists(box.At("a")) && !File.Exists(box.At("new")));
        Ok("Windows itself refuses as well", Disk.Move(box.At("a"), box.At("newer")) != 0 && File.ReadAllText(box.At("newer")) == "came later");
        File.Delete(box.At("newer"));
        File.Delete(box.At("c"));
        Ok("a file that has gone since stops it first", late.Run(plan) is { Worked: false, Changed: 0 } && File.Exists(box.At("a")));
        Ok("no record is left of a rename that did nothing", journal.Read() is null);
    }

    private static readonly (string, string)[] Awkward = [("a", "b"), ("b", "a"), ("c", "d"), ("d", "e"), ("f", "F"), ("g", "h")];

    private static void Awkwards(Sandbox box)
    {
        foreach (var name in new[] { "a", "b", "c", "d", "f", "g" }) box.File(name, name.ToUpperInvariant());
    }

    private static void FailsHalfway()
    {
        Section("Failing at every step in turn");
        using var box = new Sandbox();
        using var work = new Sandbox();
        Awkwards(work);
        var before = work.Picture();
        var journal = new RenameJournal(box.At("undo"));

        // Three files go by way of another name, so nine steps in all.
        var good = 0;
        for (var fail = 0; fail < 9; fail++)
        {
            var at = 0;
            var result = new RenameRunner(journal, (from, to) => at++ == fail ? 32 : Disk.Move(from, to)).Run(Exactly(work, Awkward));
            if (result is { Worked: false, Changed: 0, Unfinished: false } && work.Picture() == before && journal.Read() is null) good++;
            else Console.WriteLine($"        step {fail}: {result.Problem} {work.Picture()}");
        }

        Eq("all nine put everything back by themselves", 9, good);

        // The disk goes away: the step fails, and so does everything after it.
        var steps = 0;
        var stuck = new RenameRunner(journal, (from, to) => steps++ >= 5 ? 5 : Disk.Move(from, to)).Run(Exactly(work, Awkward));
        Ok("when it cannot put them back it says so", stuck is { Worked: false, Unfinished: true, Changed: > 0 });
        Ok("and will not start another until that is settled", new RenameRunner(journal).Run(Exactly(work, ("g", "z"))) is { Worked: false, Unfinished: true });
        Ok("undo then works", new RenameRunner(journal).Undo().Worked);
        Eq("and everything is back", before, work.Picture());

        // A real failure rather than a pretend one.
        using (new FileStream(work.At("d"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = new RenameRunner(journal).Run(Exactly(work, Awkward));
            Ok("a file another program has open", result is { Worked: false, Changed: 0 } && result.Problem!.Contains("another program has it open", StringComparison.Ordinal), result.Problem);
            Eq("names the file", work.At("d"), result.ProblemPath ?? "");
        }

        Eq("nothing changed", before, work.Picture());

        // The rename before a failed one is still there to undo.
        var runner = new RenameRunner(journal);
        runner.Run(Exactly(work, ("g", "h")));
        new RenameRunner(journal, (_, _) => 5).Run(Exactly(work, ("a", "z")));
        runner.Undo();
        Eq("a failed rename does not use up the undo of the one before", before, work.Picture());
    }

    private static void KilledHalfway()
    {
        Section("Islet stopping dead after every step in turn");
        using var box = new Sandbox();
        using var work = new Sandbox();
        Awkwards(work);
        var before = work.Picture();
        var journal = new RenameJournal(box.At("undo"));
        int good = 0, lost = 0, notes = 0;

        for (var dies = 0; dies <= 9; dies++)
        {
            foreach (var loseLastNote in new[] { false, true })
            {
                var at = 0;
                try
                {
                    new RenameRunner(journal, (from, to) => at++ == dies ? throw new InvalidOperationException("dead") : Disk.Move(from, to))
                        .Run(Exactly(work, Awkward));
                }
                catch (InvalidOperationException) { }

                if (loseLastNote)
                {
                    var lines = File.ReadAllLines(box.At("undo"));
                    if (lines.Length > 1) { File.WriteAllLines(box.At("undo"), lines[..^1]); notes++; }
                }

                var state = journal.Read();
                var result = new RenameRunner(journal).Undo();
                var back = work.Picture() == before && journal.Read() is null && (state!.StillRenamed == 0 || result.Worked);
                if (!back) Console.WriteLine($"        died at {dies}, last note lost {loseLastNote}: {result.Problem} {work.Picture()}");
                if (back && loseLastNote) lost++;
                else if (back) good++;
            }
        }

        Eq("undo puts every name back, wherever it died", 10, good);
        Eq($"and when the last note never reached the disk ({notes} of them)", 10, lost);

        // Dying in the undo is dying in a rename.
        var recovered = 0;
        for (var dies = 0; dies < 9; dies++)
        {
            new RenameRunner(journal).Run(Exactly(work, Awkward));
            var at = 0;
            try { new RenameRunner(journal, (from, to) => at++ == dies ? throw new InvalidOperationException("dead") : Disk.Move(from, to)).Undo(); }
            catch (InvalidOperationException) { }
            if (new RenameRunner(journal).Undo().Worked && work.Picture() == before) recovered++;
        }

        Eq("an undo that dies can be done again", 9, recovered);
    }

    private static void ReallyKilled()
    {
        Section("A process renaming 200 files, ended from outside");
        using var box = new Sandbox();
        using var work = new Sandbox();
        for (var i = 0; i < 200; i++) work.File($"f{i:000}.txt", $"{i}");
        var before = work.Picture();

        using var child = Helpers.Start("--rename-slowly", work.Root, box.At("undo"));
        child.StandardOutput.ReadLine();

        // Until some have a new name, however long a slow machine takes to begin.
        SpinWait.SpinUntil(() => { Thread.Sleep(5); return Directory.GetFiles(work.Root).Count(static f => Path.GetFileName(f)[0] != 'f') >= 5; }, TimeSpan.FromSeconds(30));
        child.Kill();
        child.WaitForExit();

        var journal = new RenameJournal(box.At("undo"));
        var state = journal.Read();
        var changed = work.Picture() != before;
        Ok($"it was in the middle ({state?.StillRenamed} of 200)", changed && state is { Finished: false, StillRenamed: > 0 and < 200 });
        Ok("undo from a new process", new RenameRunner(journal).Undo().Worked);
        Eq("every name back", before, work.Picture());
    }

    private static void UndoLater()
    {
        Section("Undoing after things have changed");
        using var box = new Sandbox();
        using var work = new Sandbox();
        Awkwards(work);
        var journal = new RenameJournal(box.At("undo"));
        var runner = new RenameRunner(journal);

        runner.Run(Exactly(work, Awkward));
        File.Delete(work.At("e"));
        work.File("g", "a new g");
        var result = runner.Undo();
        Ok("what can go back goes back, and the rest is named", result is { Worked: true, LeftAlone.Count: 2 }, string.Join(" ", result.LeftAlone ?? []));
        Eq("the new file is untouched and the old one keeps its new name", "a=A | b=B | c=C | f=F | g=a new g | h=G", work.Picture());

        File.Delete(work.At("g"));
        Ok("once the name is free, undo again", runner.Undo() is { Worked: true, Changed: 1 });
        Eq("and it is back", "a=A | b=B | c=C | f=F | g=G", work.Picture());

        // Stopped with a file under a temporary name, and its old name taken since.
        var at = 0;
        try { new RenameRunner(journal, (f, t) => at++ == 1 ? throw new InvalidOperationException() : Disk.Move(f, t)).Run(Exactly(work, ("a", "b"), ("b", "a"))); }
        catch (InvalidOperationException) { }
        work.File("a", "another a");
        result = runner.Undo();
        Ok("a file is never left under a temporary name", !work.Picture().Contains("islet-renaming", StringComparison.Ordinal), work.Picture());
        Eq("it gets the nearest free one", "a=another a | a (2)=A | b=B | c=C | f=F | g=G", work.Picture());
        Ok("and that does not stand in the way of the next rename", runner.Run(Exactly(work, ("c", "z"))).Worked);
        runner.Undo();

        // Everything gone.
        runner.Run(Exactly(work, ("c", "z")));
        File.Delete(work.At("z"));
        Ok("nothing left to undo is said, not thrown", !runner.Undo().Worked && journal.Read() is null);
    }

    private static void JournalFile()
    {
        Section("The undo record");
        using var box = new Sandbox();
        var path = box.At("undo");
        var journal = new RenameJournal(path);
        Ok("none", journal.Read() is null);

        foreach (var (what, text) in new[]
        {
            ("empty", ""), ("not JSON", "{oops"), ("nothing in it", "{}"), ("null", "null"),
            ("a name that climbs out of its folder", """{"whenUtc":"2026-01-01T00:00:00Z","files":[{"folder":"C:\\x","original":"..\\..\\evil","new":"b","now":"a","id":""}],"steps":[]}"""),
            ("a step for a file that is not there", """{"whenUtc":"2026-01-01T00:00:00Z","files":[],"steps":[{"file":3,"from":"a","to":"b"}]}"""),
            ("a folder that is not a full path", """{"whenUtc":"2026-01-01T00:00:00Z","files":[{"folder":"x","original":"a","new":"b","now":"a","id":""}],"steps":[]}"""),
        })
        {
            File.WriteAllText(path, text);
            Ok($"damaged: {what}", journal.Read() is null);
        }

        // Nowhere to write the record means no rename.
        using var work = new Sandbox();
        work.File("a", "A");
        Directory.CreateDirectory(box.At("undo2"));
        var result = new RenameRunner(new RenameJournal(box.At("undo2"))).Run(Exactly(work, ("a", "b")));
        Ok("no record, no rename", result is { Worked: false, Changed: 0 } && File.Exists(work.At("a")), result.Problem);
    }

    private static void Collecting()
    {
        Section("What goes in the list");
        using var box = new Sandbox();
        using var other = new Sandbox();
        box.File("in\\10.txt"); box.File("in\\2.txt"); box.File("in\\below\\deep.txt");
        File.SetAttributes(box.File("in\\hidden.txt"), FileAttributes.Hidden);
        other.File("outside.txt");
        Sandbox.Junction(box.At("in\\link"), other.Root);

        Ok("the junction was made", Directory.Exists(box.At("in\\link")));
        Eq("a folder: its files, not hidden ones, not below", 2, RenameList.Collect([box.At("in")], false, []).Items.Count);
        var all = RenameList.Collect([box.At("in")], true, []).Items;
        Eq("below as well, but not through a junction", 3, all.Count);
        Eq("the same file twice is once", 1, RenameList.Collect([box.At("in\\2.txt"), box.At("in\\2.TXT")], false, []).Items.Count);
        Eq("already in the list", 0, RenameList.Collect([box.At("in\\2.txt")], false, [box.At("in\\2.txt")]).Items.Count);
        Eq("2 comes before 10", "2.txt", RenameList.Sort(RenameList.Collect([box.At("in")], false, []).Items, ListOrder.Name)[0].Name);
    }
}
