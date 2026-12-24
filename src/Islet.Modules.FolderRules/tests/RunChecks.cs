// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.FolderRules.Tests;

/// <summary>Doing it, undoing it, and everything that can happen in between.</summary>
internal static partial class Checks
{
    private static void BetweenChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Box("out"));
        var rule = new FolderRule { Folder = folder, To = to };
        foreach (var name in new[] { "1.txt", "2.txt", "3.txt", "4.txt" }) Make(folder, name);

        // While the first is moved, somebody works on the others.
        world.Between = i =>
        {
            if (i != 0) return;
            File.WriteAllText(Path.Combine(folder, "2.txt"), "somebody is still writing this");
            File.Delete(Path.Combine(folder, "3.txt"));
            File.Move(Path.Combine(folder, "4.txt"), Path.Combine(folder, "5.txt"));
            Make(folder, "4.txt", "some text");
        };
        var run = world.Do(rule);
        Is("changed, gone, or another file by that name: not touched", (In(to), In(folder)), ("1.txt", "2.txt, 4.txt, 5.txt"));
        Is("and the history says so", string.Join(", ", run!.Files.Select(static f => f.State)), "Done, NotDone, NotDone, NotDone");

        using var stop = new CancellationTokenSource();
        var other = Box();
        foreach (var name in new[] { "1.txt", "2.txt", "3.txt" }) Make(other, name);
        var plan = world.Plan(rule with { Id = Guid.NewGuid(), Folder = other });
        world.Between = i => { if (i == 1) stop.Cancel(); };
        run = world.Runner.Do(rule, plan.Steps, asked: false, stop.Token);
        Is("stopped half way, the one in hand is finished and no more", (run!.Done, In(other)), (2, "3.txt"));
    }

    private static void CircleChecks()
    {
        var (a, b, c) = (Box("a"), Box("b"), Box("c"));
        FolderRule Rule(string name, string from, string to, SubFolder sub = SubFolder.None) => new() { Name = name, Folder = from, To = to, Sub = sub };
        var (ab, ba, bc, ca) = (Rule("ab", a, b), Rule("ba", b, a), Rule("bc", b, c), Rule("ca", c, a));

        using (var world = new World(ab))
        {
            Is("there and back again", world.Planner.GoesRound(ba, world.Store.Rules)?.Name, "ab");
            Is("one after the other is fine", world.Planner.GoesRound(bc, world.Store.Rules), null);
            Plan? seen = null;
            world.Keeper.Preview(ba, p => seen = p, default);
            Check("the page says so before it can be switched on", seen?.Refused?.Contains("ab", StringComparison.Ordinal) == true, seen?.Refused);
        }

        using (var world = new World(ab, bc))
        {
            Is("three in a circle", world.Planner.GoesRound(ca, world.Store.Rules)?.Name, "bc");
            Directory.CreateDirectory(Path.Combine(a, "2026-01"));
            Is("a month's folder that is tidied itself", world.Planner.GoesRound(Rule("m", Path.Combine(a, "2026-01"), c), [Rule("x", c, a, SubFolder.Month)])?.Name, "x");
        }

        // Switched on in a file, or made into a circle by a link later on.
        using (var world = new World(ab, ba))
        {
            Make(a, "one.txt");
            Make(b, "two.txt");
            world.Keeper.Start();
            for (var i = 0; i < 10; i++) world.Pace.Pass(TimeSpan.FromMinutes(2));
            Is("the second of them never runs", (In(a), In(b)), ("", "one.txt, two.txt"));
            Check("and says why", world.Keeper.LatelyOf(ba.Id)?.Refused?.Contains("ab", StringComparison.Ordinal) == true, world.Keeper.LatelyOf(ba.Id)?.Refused);
        }
    }

    private static void OnceChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Box("out"));
        var rule = new FolderRule { Folder = folder, To = to };
        world.Switch(rule);
        Make(folder, "a.txt");
        world.Do(rule);
        File.Move(Path.Combine(to, "a.txt"), Path.Combine(folder, "a.txt"));
        Is("carried back by hand, it stays there", Left(world.Plan(rule)), "Handled 1");
        Is("another rule still may", Names(world.Plan(rule with { Id = Guid.NewGuid(), To = Box("other") })), "a.txt");

        var first = new FolderRule { Folder = folder, Words = ["bill"], To = Box("bills") };
        var second = new FolderRule { Folder = folder, To = Box("rest") };
        using var two = new World(first, second);
        Make(folder, "bill.txt");
        var plan = two.Plan(second);
        Is("a file goes to the first rule it fits", (Names(plan), plan.TakenByOthers), ("a.txt", 1));
        two.Do(first);
        File.Move(Path.Combine(first.To, "bill.txt"), Path.Combine(folder, "bill.txt"));
        Is("one the first rule is done with is free for the next", Names(two.Plan(second)), "a.txt, bill.txt");
    }

    private static void RecycleChecks()
    {
        using var world = new World();
        var folder = Box();
        var rule = new FolderRule { Folder = folder, Do = Deed.Recycle, Days = 30 };
        var path = Make(folder, "old.txt", "still wanted");
        Is("not before its time", Names(world.Plan(rule)), "");
        world.Pace.Ahead = TimeSpan.FromDays(31);
        Is("then it is", (Names(world.Plan(rule)), world.Plan(rule).Steps[0].To), ("old.txt", ""));

        world.Bin.Why = "full";
        Is("a bin that would delete is not given anything", (world.Do(rule)!.Done, world.Bin.Sent.Count, In(folder)), (0, 0, "old.txt"));
        world.Bin.Why = null;
        var run = world.Do(rule);
        Is("into the bin", (run!.Done, In(folder)), (1, ""));

        var (after, not) = world.Runner.Undo(run);
        Is("and out of it again", (not.Count, after.Done, File.ReadAllText(path)), (0, 0, "still wanted"));
        Is("where it stays from now on", Left(world.Plan(rule)), "Handled 1");
    }

    private static void UndoChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Path.Combine(Box("up"), "made"));
        Make(folder, "a.jpg", "A");
        Make(folder, "b.txt", "B");
        var rule = new FolderRule { Folder = folder, To = to, Sub = SubFolder.Type };
        world.Switch(rule);
        var run = world.Do(rule)!;
        Is("done", (In(folder), In(to)), ("", @"Documents\b.txt, Pictures\a.jpg"));

        // Islet is closed and opened again in between.
        var again = History.Load();
        var runner = new Runner(again, world.Bin, () => world.Pace.UtcNow);
        var (after, not) = runner.Undo(again.Runs[^1]);
        Is("undone after a restart", (In(folder), not.Count, after.Files.Count(static f => f.State == EntryState.Undone)), ("a.jpg, b.txt", 0, 2));
        Is("the folders that were made for it are gone as well", Directory.Exists(to), false);
        var planner = new Planner(OurPlaces(), () => world.Pace.UtcNow);
        Is("the rule does not do it all again", Left(planner.Make(rule, [], [rule], again.IsHandled, default)), "Handled 2");
        Is("twice is once", runner.Undo(after).Not.Count, 0);
        Is("the run is still listed, as undone", (History.Load().Runs[^1].Id, History.Load().Runs[^1].Done), (run.Id, 0));

        // A folder with something of somebody else's in it stays.
        var third = rule with { Id = Guid.NewGuid() };
        run = world.Do(third)!;
        Make(to, @"Pictures\mine.jpg");
        world.Runner.Undo(run);
        Is("a folder somebody uses by now stays", In(to), @"Pictures\mine.jpg");

        var names = Box();
        Make(names, "one.txt");
        run = world.Do(new FolderRule { Folder = names, Do = Deed.Rename, Pattern = "{name} x" })!;
        world.Runner.Undo(run);
        Is("a name is given back", In(names), "one.txt");

        // Worked on since. The work is kept, and the place given back.
        run = world.Do(new FolderRule { Folder = names, Do = Deed.Rename, Pattern = "{name} y" })!;
        File.AppendAllText(Path.Combine(names, "one y.txt"), ", and more");
        world.Runner.Undo(run);
        Is("what was written since is kept", File.ReadAllText(Path.Combine(names, "one.txt")), "some text, and more");
    }

    private static void NoUndoChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Box("out"));
        foreach (var name in new[] { "gone.txt", "replaced.txt", "taken.txt", "open.txt", "fine.txt" }) Make(folder, name);
        var run = world.Do(new FolderRule { Folder = folder, To = to })!;
        File.Delete(Path.Combine(to, "gone.txt"));
        File.Delete(Path.Combine(to, "replaced.txt"));
        Make(to, "replaced.txt", "another one");
        Make(folder, "taken.txt", "a new one");

        Is("what can still be undone is known beforehand", string.Join(", ", run.Files.Select(static f => $"{Path.GetFileNameWithoutExtension(f.From)} {Runner.CanPutBack(f)?.ToString() ?? "yes"}")),
            "fine yes, gone Gone, open yes, replaced Replaced, taken NameTaken");
        using (new FileStream(Path.Combine(to, "open.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var (after, not) = world.Runner.Undo(run);
            Is("each that cannot, with its reason", string.Join(", ", not.Select(static n => n.Why).Order()), "Gone, Replaced, NameTaken, InUse");
            Is("the rest is put back", In(folder), "fine.txt, taken.txt");
            run = after;
        }

        Is("nothing was replaced on the way", (File.ReadAllText(Path.Combine(folder, "taken.txt")), File.ReadAllText(Path.Combine(to, "replaced.txt"))), ("a new one", "another one"));
        world.Runner.Undo(run);
        Is("closed by then, the last one goes back too", In(folder), "fine.txt, open.txt, taken.txt");

        var lost = Box();
        Make(lost, "x.txt");
        run = world.Do(new FolderRule { Folder = lost, To = to })!;
        Directory.Delete(lost);
        Is("its folder is gone", world.Runner.Undo(run).Not[0].Why, NoUndo.NoFolder);
        foreach (var why in Enum.GetValues<NoUndo>()) Check($"{why} has words", Wording.Of(why).Length > 10);
    }

    private static void PowerCutChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Box("out"));
        foreach (var name in new[] { "1.txt", "2.txt", "3.txt" }) Make(folder, name);
        var rule = new FolderRule { Folder = folder, To = to };
        world.Between = i => { if (i == 2) throw new InvalidOperationException("the power is gone"); };
        try { world.Do(rule); }
        catch (InvalidOperationException) { }

        Is("two were moved and nobody was told", (In(to), History.Load().Runs.Count), ("1.txt, 2.txt", 1));
        var history = History.Load();
        Is("the next start finds out which", string.Join(", ", history.Runs[0].Files.Select(static f => f.State)), "Done, Done, NotDone");
        new Runner(history, world.Bin, () => world.Pace.UtcNow).Undo(history.Runs[0]);
        Is("and they can be undone", In(folder), "1.txt, 2.txt, 3.txt");

        // The history cannot be written: a folder has its name.
        world.Between = null;
        File.Delete(History.FilePath);
        Directory.CreateDirectory(History.FilePath);
        Make(folder, "4.txt");
        var run = world.Do(rule with { Id = Guid.NewGuid() });
        Is("what cannot be written down is not done", (run is null, In(to), In(folder)), (true, "", "1.txt, 2.txt, 3.txt, 4.txt"));
        Directory.Delete(History.FilePath);
    }

    private static void HistoryChecks()
    {
        using var world = new World();
        var rule = Guid.NewGuid();
        for (var i = 0; i < History.MostRuns + 20; i++) world.History.Put(new Run { Rule = rule, Utc = DateTime.UtcNow, Files = [new Entry { From = "a", To = "b", File = "c", State = EntryState.NotDone }] });
        Is("no more runs than it keeps", world.History.Runs.Count, History.MostRuns);
        world.History.Put(new Run { Rule = rule, Utc = DateTime.UtcNow.AddDays(91) });
        Is("and none older than ninety days", world.History.Runs.Count, 1);

        for (var i = 0; i < History.MostHandled + 5; i++) world.History.Handled(rule, $"1-0-{i:x}");
        Is("the oldest of the files it remembers go first", (world.History.IsHandled(rule, new FileId(1, 4, 0)), world.History.IsHandled(rule, new FileId(1, 5, 0))), (false, true));
        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        world.History.Save();
        var took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        Check("a full one is written in no time", took < 500, $"{took:0} ms");
        world.History.Clear();
        Is("forgotten, except which files to leave alone", (History.Load().Runs.Count, History.Load().IsHandled(rule, new FileId(1, 5, 0))), (0, true));
    }

    private static void LimitChecks()
    {
        var (folder, to) = (Box(), Box("out"));
        var rule = new FolderRule { Folder = folder, To = to, Endings = ["txt"] };
        using var world = new World(rule);
        world.Store.Limit = 10;
        var (asked, told) = (new List<int>(), new List<int>());
        world.Keeper.Asks += (_, count) => asked.Add(count);
        world.Keeper.Tidied += (_, run) => told.Add(run.Done);
        for (var i = 0; i < 11; i++) Make(folder, $"{i:00}.txt");
        world.Keeper.Start();
        world.Pace.Pass(Keeper.AfterChange);
        Is("one more than it may: nothing is done, and it asks", (In(to), string.Join(",", asked), told.Count), ("", "11", 0));
        world.Pace.Watched[folder]();
        world.Pace.Pass(Keeper.AfterChange);
        Is("it asks once", asked.Count, 1);

        File.Delete(Path.Combine(folder, "00.txt"));
        world.Pace.Watched[folder]();
        world.Pace.Pass(Keeper.AfterChange);
        Is("as many as it may: done", string.Join(",", told), "10");
        Make(folder, "one more.txt");
        world.Pace.Watched[folder]();
        world.Pace.Pass(Keeper.AfterChange);
        Is("a few at a time is not a way round it", (asked.Count, In(folder)), (2, "one more.txt"));
        world.Pace.Pass(TimeSpan.FromHours(1));
        world.Pace.Watched[folder]();
        world.Pace.Pass(Keeper.AfterChange);
        Is("an hour later it may again", In(folder), "");
    }

    private static void AllowChecks()
    {
        var (folder, to) = (Box(), Box("out"));
        Make(folder, "a.txt");
        var rule = new FolderRule { Name = "Mine", Folder = folder, To = to };
        using var world = new World(rule);
        Is("switched on here, it runs", world.Store.Active().Count, 1);
        var saved = File.ReadAllText(RuleStore.FilePath);
        Is("also after a restart", RuleStore.Load().Active().Count, 1);

        Is("another name changes nothing", With(s => s.Replace("\"Mine\"", "\"Yours\"", StringComparison.Ordinal)), (1, 1));
        Is("another folder in the file: it waits", With(s => s.Replace(Json(to), Json(folder + "2"), StringComparison.Ordinal)), (1, 0));
        Is("from a backup, which leaves the marks out: it waits", With(static s => Without(s)), (1, 0));
        var other = new string('A', 300);
        Is("with a key from another PC: it waits", With(s => System.Text.RegularExpressions.Regex.Replace(s, "\"seenKey\": \"[^\"]*\"", $"\"seenKey\": \"{other}\"")), (1, 0));

        // What waits really does nothing.
        File.WriteAllText(RuleStore.FilePath, Without(saved));
        using (var keeper = new Keeper(RuleStore.Load(), world.History, OurPlaces(), world.Bin, world.Pace))
        {
            keeper.Start();
            for (var i = 0; i < 5; i++) world.Pace.Pass(TimeSpan.FromHours(3));
            keeper.LookNow();
            Is("and does nothing, however long", (In(folder), keeper.Watching), ("a.txt", 0));
        }

        File.WriteAllText(RuleStore.FilePath, saved);
        var store = RuleStore.Load();
        store.Put(rule.Tidied() with { On = false });
        var marks = File.ReadAllText(RuleStore.FilePath);
        File.WriteAllText(RuleStore.FilePath, marks.Replace("\"on\": false", "\"on\": true", StringComparison.Ordinal));
        Is("switched off here, a file that says on does not switch it on", RuleStore.Load().Active().Count, 0);

        (int Rules, int Active) With(Func<string, string> change)
        {
            var changed = change(saved);
            if (changed == saved) return (-1, -1);
            File.WriteAllText(RuleStore.FilePath, changed);
            var loaded = RuleStore.Load();
            return (loaded.Rules.Count, loaded.Active().Count);
        }

        static string Json(string text) => text.Replace(@"\", @"\\", StringComparison.Ordinal);
        static string Without(string text) => System.Text.RegularExpressions.Regex.Replace(text, "\"seen\": \\[[^\\]]*\\],\\s*\"seenKey\": \"[^\"]*\"", "\"seen\": null, \"seenKey\": null");
    }

    private static void DamagedChecks()
    {
        var (folder, to) = (Box(), Box("out"));
        var rule = new FolderRule { Folder = folder, To = to };
        using var world = new World(rule);
        world.Store.Put(new FolderRule { Folder = folder, To = to, Name = "Second" });

        File.WriteAllText(RuleStore.FilePath, File.ReadAllText(RuleStore.FilePath)[..^40]);
        var store = RuleStore.Load();
        Is("a damaged file: the copy before it, all switched off", (store.Rules.Count, store.Active().Count, store.Rules.Any(static r => r.On), store.Trouble is not null), (1, 0, false, true));
        Check("and it is kept", File.Exists(RuleStore.FilePath + ".unreadable"));

        world.Store.Save();
        var text = File.ReadAllText(RuleStore.FilePath);
        File.WriteAllText(RuleStore.FilePath, text.Replace("\"do\": \"Move\"", "\"do\": \"Shred\"", StringComparison.Ordinal));
        store = RuleStore.Load();
        Is("a rule from a later Islet is left out, and said", (store.Rules.Count, store.Trouble is not null), (0, true));

        // Without its history, a rule that renames would do it all again.
        world.Store.Save();
        File.WriteAllText(History.FilePath, "{ \"runs\": [ nonsense");
        using (var module = Module(world)) Is("a damaged history switches the rules off", (module.Store.Active().Count, module.Store.Trouble is not null), (0, true));
        world.Switch(rule);
        File.Delete(History.FilePath);
        using (var module = Module(world)) Is("and so does one that is gone", module.Store.Active().Count, 0);
    }

    private static FolderRulesModule Module(World world, List<string>? notices = null) => new()
    {
        OpenPlaces = static () => OurPlaces(),
        OpenPace = () => world.Pace,
        Recycler = world.Bin,
        ShowNotice = text => notices?.Add(text),
    };
}
