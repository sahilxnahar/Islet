// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep.Tests;

/// <summary>
/// Checks for the disk survey: the classification and the arithmetic.
///
/// Everything here works in a throwaway folder under %TEMP% that this file makes
/// and removes. Nothing points at a real AppData folder, nothing deletes anything
/// outside the throwaway folder, and nothing needs the machine to be in a
/// particular state.
///
/// Two kinds of thing are being proved, and they are the two kinds of thing that
/// go wrong in a disk cleaner:
///
///   * The classification. A folder that holds a program must never be called a
///     leftover, however good the other evidence looks, because that is the
///     portable application somebody runs every day. A folder named <c>bin</c>
///     must never be called build output unless a project file is sitting beside
///     it, because otherwise it is the <c>~\bin</c> of scripts everybody has.
///   * The arithmetic. A size is a sum of file lengths and nothing else; a total
///     is a sum of sizes and nothing else. Every cleaner that has ever reported a
///     fictional "47 GB freed" got there by adding up what it meant to delete.
/// </summary>
internal static partial class Checks
{
    /// <summary>A fixed "now" so the dormancy rule is a rule and not a calendar.</summary>
    private static readonly DateTime SurveyNow = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    // ---- build output: the name is never enough ----

    private static void BuildOutputChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Disk survey — what counts as build output");

        Eq("node_modules beside a package.json is npm",
            "npm", BuildOutput.KindOf("node_modules", ["package.json", "index.js"])?.Kind);

        Check("node_modules with nothing beside it is not claimed",
            BuildOutput.KindOf("node_modules", ["readme.txt"]) is null);

        Eq("bin beside a .csproj is .NET",
            ".NET", BuildOutput.KindOf("bin", ["Thing.csproj"])?.Kind);

        Eq("obj beside a .slnx is .NET",
            ".NET", BuildOutput.KindOf("obj", ["Islet.slnx"])?.Kind);

        // The one that matters. Everybody has a ~\bin of scripts, and a cleaner
        // that matched on the folder name would offer to delete it.
        Check("a bin of scripts, with no project file, is not build output",
            BuildOutput.KindOf("bin", ["backup.ps1", "notes.md"]) is null);

        Check("an obj folder with no project file is not build output",
            BuildOutput.KindOf("obj", ["model.obj"]) is null);

        Eq("target beside a Cargo.toml is Cargo",
            "Cargo", BuildOutput.KindOf("target", ["Cargo.toml"])?.Kind);

        Eq("target beside a pom.xml is Maven",
            "Maven", BuildOutput.KindOf("target", ["pom.xml"])?.Kind);

        // "target" is a word people use. Without one of those two files it is
        // somebody's folder, and the sweep does not get an opinion about it.
        Check("a target folder with no build file is not build output",
            BuildOutput.KindOf("target", ["january.csv"]) is null);

        Eq("the evidence is the file that proved it, by name",
            "package.json", BuildOutput.KindOf("node_modules", ["package.json"])?.Evidence);

        Eq("case does not matter to either side",
            "npm", BuildOutput.KindOf("Node_Modules", ["Package.JSON"])?.Kind);

        Check("a folder with an ordinary name is never build output",
            BuildOutput.KindOf("Invoices", ["package.json"]) is null);
    }

    private static void BuildOutputWalkChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Disk survey — walking for build output");

        var sandbox = Path.Combine(Path.GetTempPath(), "islet-space-build-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            // A real project: a manifest, and output beside it.
            var project = Path.Combine(sandbox, "someproject");
            Directory.CreateDirectory(project);
            File.WriteAllText(Path.Combine(project, "package.json"), "{}");
            Fill(Path.Combine(project, "node_modules"), 4096);

            // Not a project: the same folder name, no manifest.
            Fill(Path.Combine(sandbox, "scripts", "node_modules"), 8192);

            // A bin of scripts. The trap this whole rule exists for.
            Fill(Path.Combine(sandbox, "mytools", "bin"), 16384);
            File.WriteAllText(Path.Combine(sandbox, "mytools", "run.ps1"), "echo hi");

            var found = BuildOutput.Find(sandbox, onFolder: null, CancellationToken.None);

            Eq("only the folder with a manifest beside it was found", 1, found.Count);
            Eq("and it was measured, not estimated", 4096L, found.Count == 1 ? found[0].Bytes : -1);
            Check("the bin of scripts was left out",
                !found.Any(f => f.Path.Contains("mytools", StringComparison.OrdinalIgnoreCase)));
            Check("the node_modules with no manifest was left out",
                !found.Any(f => f.Path.Contains("scripts", StringComparison.OrdinalIgnoreCase)));

            // A node_modules inside a node_modules is inside the first one's total
            // already. Counting it again would double the number on the page.
            var inner = Path.Combine(project, "node_modules", "thing");
            Directory.CreateDirectory(inner);
            File.WriteAllText(Path.Combine(inner, "package.json"), "{}");
            Fill(Path.Combine(inner, "node_modules"), 2048);

            var again = BuildOutput.Find(sandbox, onFolder: null, CancellationToken.None);
            Eq("a nested node_modules is not a second row", 1, again.Count);
            // 4096 outer, 2048 inner, and the two-byte manifest that proved the
            // inner one — all of it inside the outer folder, counted once.
            Eq("it is counted once, inside the outer total", 4096L + 2048L + 2L, again[0].Bytes);
        }
        finally
        {
            Scrub(sandbox);
        }
    }

    // ---- the arithmetic ----

    private static void SizeArithmeticChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Disk survey — arithmetic");

        var sandbox = Path.Combine(Path.GetTempPath(), "islet-space-size-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            Directory.CreateDirectory(sandbox);
            File.WriteAllBytes(Path.Combine(sandbox, "a.bin"), new byte[1000]);
            Directory.CreateDirectory(Path.Combine(sandbox, "deep"));
            File.WriteAllBytes(Path.Combine(sandbox, "deep", "b.bin"), new byte[2000]);
            File.WriteAllBytes(Path.Combine(sandbox, "deep", "c.bin"), new byte[3]);

            var facts = FolderSize.Inspect(sandbox, CancellationToken.None);

            Eq("a folder's size is the sum of its files' lengths", 3003L, facts.Bytes);
            Eq("and the file count is the count of them", 3, facts.Files);
            Eq("nothing was refused", 0, facts.Unreadable);
            Check("there is no program in it", !facts.HoldsProgram);
            Check("the newest write is a real time", facts.NewestWrite > new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            Eq("Measure is Inspect with the extras dropped", facts.Size, FolderSize.Measure(sandbox));

            File.WriteAllBytes(Path.Combine(sandbox, "deep", "thing.exe"), new byte[7]);
            Check("an .exe anywhere inside makes it a folder with a program in it",
                FolderSize.Inspect(sandbox, CancellationToken.None).HoldsProgram);

            Eq("and the new file is in the total", 3010L, FolderSize.Inspect(sandbox).Bytes);

            Check(".exe counts as a program", FolderSize.IsProgram("setup.exe"));
            Check(".dll counts", FolderSize.IsProgram("thing.DLL"));
            Check(".json does not", !FolderSize.IsProgram("package.json"));
            Check("a file with no extension does not", !FolderSize.IsProgram("README"));

            var empty = Path.Combine(sandbox, "nothing-here");
            Directory.CreateDirectory(empty);
            Eq("an empty folder is zero, not an error", 0L, FolderSize.Inspect(empty).Bytes);
            Eq("and has no date to report", DateTime.MinValue, FolderSize.Inspect(empty).NewestWrite);

            Eq("a folder that is not there is zero", 0L, FolderSize.Measure(Path.Combine(sandbox, "no")).Bytes);
        }
        finally
        {
            Scrub(sandbox);
        }

        // Adding two walks together adds all three of their numbers.
        var left = new SizeResult(100, 2, 1);
        var right = new SizeResult(50, 3, 4);
        Eq("sizes add", new SizeResult(150, 5, 5), left.Plus(right));
        Eq("and Empty is the identity", left, left.Plus(SizeResult.Empty));

        // Every number the page prints goes through this.
        Eq("nothing reads as nothing", "nothing", FolderSize.Describe(0));
        Eq("one byte reads as one byte", "1 byte", FolderSize.Describe(1));
        Eq("a kilobyte", "1.0 KB", FolderSize.Describe(1024));
        Eq("one and a half", "1.5 KB", FolderSize.Describe(1536));
        Eq("ten loses the decimal", "10 KB", FolderSize.Describe(10 * 1024));
        Eq("a gigabyte", "1.0 GB", FolderSize.Describe(1024L * 1024 * 1024));
        Eq("a negative size is a dash, not a number", "\u2014", FolderSize.Describe(-1));
    }

    // ---- what the page may tick ----

    private static void SpaceRowChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Disk survey — what gets a box");

        Check("a clearable row with something in it can be ticked",
            Row(SpaceAction.Clear, SpaceCaution.Safe, SpaceGroup.Windows, 10).CanTick);

        Check("and the safe button takes it",
            Row(SpaceAction.Clear, SpaceCaution.Safe, SpaceGroup.Windows, 10).IsObviouslySafe);

        Check("an empty row has no box",
            !Row(SpaceAction.Clear, SpaceCaution.Safe, SpaceGroup.Windows, 0).CanTick);

        Check("a row that needs Windows' own tool has no box",
            !Row(SpaceAction.WindowsTool, SpaceCaution.Safe, SpaceGroup.Windows, 10).CanTick);

        Check("a look-only row with nothing to recycle has no box",
            !Row(SpaceAction.LookOnly, SpaceCaution.Safe, SpaceGroup.Leftovers, 10).CanTick);

        // The Recycle Bin is final and the safe button must never reach it.
        Check("the safe button never takes the Recycle Bin",
            !Row(SpaceAction.Clear, SpaceCaution.Safe, SpaceGroup.Bin, 10).IsObviouslySafe);

        Check("the safe button never takes anything that costs something",
            !Row(SpaceAction.Clear, SpaceCaution.Consider, SpaceGroup.Developer, 10).IsObviouslySafe);

        Check("the safe button never takes a careful row",
            !Row(SpaceAction.Clear, SpaceCaution.Careful, SpaceGroup.Developer, 10).IsObviouslySafe);

        var leftover = new SpaceRow
        {
            Key = "leftover:x",
            Label = "Thing",
            What = "",
            Cost = "",
            Comeback = "",
            Group = SpaceGroup.Leftovers,
            Action = SpaceAction.LookOnly,
            Caution = SpaceCaution.Careful,
            RecyclePaths = ["C:\\Users\\someone\\AppData\\Roaming\\Thing"],
            Bytes = 10,
        };

        Check("a leftover the sweep offered can be ticked", leftover.CanTick);
        Check("but the safe button never takes a leftover", !leftover.IsObviouslySafe);
    }

    private static SpaceRow Row(SpaceAction action, SpaceCaution caution, SpaceGroup group, long bytes) => new()
    {
        Key = "k",
        Label = "l",
        What = "",
        Cost = "",
        Comeback = "",
        Group = group,
        Action = action,
        Caution = caution,
        Bytes = bytes,
    };

    // ---- the catalogue itself ----

    private static void SpaceCatalogChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Disk survey — the catalogue");

        var categories = CleanupCatalog.Build();

        Check("every category says what clearing it costs",
            categories.All(c => !string.IsNullOrWhiteSpace(c.Cost)));

        Check("every category says whether it comes back",
            categories.All(c => !string.IsNullOrWhiteSpace(c.Comeback)));

        Check("no two categories share a key",
            categories.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() == categories.Count);

        // The Store-app rule, as a property of the catalogue rather than a comment.
        // LocalState is where a Store app keeps the things you would miss.
        Check("nothing in the catalogue points at a Store app's LocalState",
            categories.SelectMany(c => c.Targets).All(t =>
                !t.Root.Contains("\\LocalState", StringComparison.OrdinalIgnoreCase)));

        var store = categories.First(c => c.Key == "store-caches");
        Check("the Store app targets are only the three throwaway folders",
            store.Targets.All(t =>
                t.Root.EndsWith("\\TempState", StringComparison.OrdinalIgnoreCase)
                || t.Root.EndsWith("\\AC\\Temp", StringComparison.OrdinalIgnoreCase)
                || t.Root.EndsWith("\\AC\\INetCache", StringComparison.OrdinalIgnoreCase)));

        // The allowlist is built from these roots and from nothing else, so a root
        // the allowlist would refuse is a root that can never be cleared — which is
        // safe, but means the row is a lie about what the button does.
        var gate = CleanupCatalog.AllowlistFor(categories);
        foreach (var category in categories.Where(c => !c.IsRecycleBin))
        {
            var present = category.Targets.Where(t => Directory.Exists(t.Root)).ToList();
            if (present.Count == 0) continue;

            // One line per category rather than per target: store-caches alone has
            // three targets per installed Store app, and ninety identical ok lines
            // is a wall nobody reads.
            Check($"{category.Key}: the allowlist admits all {present.Count} folder(s) that are here",
                present.All(t => gate.IsAllowed(t.Root)));
        }

        var observed = SpaceCatalog.Observed();

        Check("every measured-only row says what it is and what it would cost",
            observed.All(r => !string.IsNullOrWhiteSpace(r.What) && !string.IsNullOrWhiteSpace(r.Cost)));

        Check("every row that needs Windows' own tool prints the command",
            observed.Where(r => r.Action == SpaceAction.WindowsTool)
                    .All(r => !string.IsNullOrWhiteSpace(r.ManualCommand)));

        Check("no measured-only row can ever be ticked",
            observed.All(r => r.Action != SpaceAction.Clear && r.RecyclePaths.Count == 0));

        var winsxs = observed.First(r => r.Key == "component-store");
        Check("the component store row admits its figure is inflated by hard links",
            winsxs.SizeCaveat is not null
            && winsxs.SizeCaveat.Contains("hard-linked", StringComparison.Ordinal));
    }

    // ---- the leftover sweep ----

    private static void OrphanChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Disk survey — folders whose program may be gone");

        var sandbox = Path.Combine(Path.GetTempPath(), "islet-space-orphan-" + Guid.NewGuid().ToString("N")[..8]);
        var container = Path.Combine(sandbox, "appdata");

        try
        {
            Directory.CreateDirectory(container);

            var installed = new[]
            {
                App("Zephyrine Notetaker", "Vendorly"),
                new InstalledApp
                {
                    Name = "Quillmark",
                    Publisher = "Quillworks",
                    InstallLocation = Path.Combine(sandbox, "installed", "Quillmark Studio"),
                },
            };

            Directory.CreateDirectory(Path.Combine(sandbox, "installed", "Quillmark Studio"));

            var traces = new[]
            {
                new DeadTrace("Thundersnipe", "A Start menu shortcut points at a file that is gone."),
                new DeadTrace("Pennywhistler", "Windows still lists it, but its folder is gone."),
            };

            // Claimed, three ways.
            Fill(Path.Combine(container, "Zephyrine Notetaker"), 2 * 1024 * 1024);
            Fill(Path.Combine(container, "Vendorly"), 2 * 1024 * 1024);
            Fill(Path.Combine(container, "Quillmark Studio"), 2 * 1024 * 1024);

            // Recorded: a trace names it and there is no program inside.
            Fill(Path.Combine(container, "Thundersnipe"), 2 * 1024 * 1024);

            // The trap: a trace names it, but it holds a program. A portable app
            // and its data look exactly like this.
            var portable = Path.Combine(container, "Pennywhistler");
            Fill(portable, 2 * 1024 * 1024);
            File.WriteAllBytes(Path.Combine(portable, "pennywhistler.exe"), new byte[64]);

            // Dormant: nothing claims it, no program, nothing written in years.
            var dormant = Path.Combine(container, "Marblehouse");
            Fill(dormant, 2 * 1024 * 1024);
            Directory.SetLastWriteTimeUtc(dormant, SurveyNow.AddDays(-900));
            File.SetLastWriteTimeUtc(Path.Combine(dormant, "data.bin"), SurveyNow.AddDays(-900));

            // Ambiguous: nothing claims it, but it was written to last week.
            var recent = Path.Combine(container, "Glasswing");
            Fill(recent, 2 * 1024 * 1024);
            File.SetLastWriteTimeUtc(Path.Combine(recent, "data.bin"), SurveyNow.AddDays(-7));

            // Ambiguous: the name is an ordinary word.
            Fill(Path.Combine(container, "Backup"), 2 * 1024 * 1024);

            // Never a leftover, whatever else is true of it.
            Fill(Path.Combine(container, "Microsoft"), 2 * 1024 * 1024);

            // Under the floor: real, tiny, not worth a row.
            Fill(Path.Combine(container, "Featherlight"), 16);

            var found = OrphanSweep.Run(installed, [container], traces, SurveyNow);

            Check("a folder an installed app answers to is not offered",
                !found.Any(c => c.Name == "Zephyrine Notetaker"));
            Check("nor one named for an installed app's publisher",
                !found.Any(c => c.Name == "Vendorly"));
            Check("nor one named for the folder an installer recorded",
                !found.Any(c => c.Name == "Quillmark Studio"));

            Eq("a folder a record says is gone is Recorded",
                OrphanVerdict.Recorded, Verdict(found, "Thundersnipe"));

            // The single most important check in this file.
            Eq("a folder with a program in it is never Recorded, however good the record",
                OrphanVerdict.Ambiguous, Verdict(found, "Pennywhistler"));

            Check("and it says so in the row",
                found.First(c => c.Name == "Pennywhistler").Ambiguity?
                     .Contains("portable", StringComparison.OrdinalIgnoreCase) == true);

            Eq("a folder untouched for years with nothing claiming it is Dormant",
                OrphanVerdict.Dormant, Verdict(found, "Marblehouse"));

            Check("and the row says that is three facts and not a record",
                found.First(c => c.Name == "Marblehouse").Ambiguity is not null);

            Eq("a folder written to last week is Ambiguous",
                OrphanVerdict.Ambiguous, Verdict(found, "Glasswing"));

            Eq("a folder with an ordinary name is Ambiguous whatever else is true",
                OrphanVerdict.Ambiguous, Verdict(found, "Backup"));

            Check("a name on the never-a-leftover list is not reported at all",
                !found.Any(c => c.Name == "Microsoft"));

            Check("a folder under the floor is not reported",
                !found.Any(c => c.Name == "Featherlight"));

            Check("nothing is Claimed in the result; claimed folders are dropped",
                !found.Any(c => c.Verdict == OrphanVerdict.Claimed));

            Check("the list is biggest first",
                found.Zip(found.Skip(1)).All(pair => pair.First.Bytes >= pair.Second.Bytes));

            // Exactly one row would get a box, and it is the Recorded one.
            Eq("only one folder is offered for removal",
                1, found.Count(c => c.Verdict == OrphanVerdict.Recorded));
        }
        finally
        {
            Scrub(sandbox);
        }
    }

    private static void OrphanGateChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Disk survey — what the sweep refuses to look at");

        var sandbox = Path.Combine(Path.GetTempPath(), "islet-space-gate-" + Guid.NewGuid().ToString("N")[..8]);
        var container = Path.Combine(sandbox, "appdata");
        var outside = Path.Combine(sandbox, "work");

        try
        {
            Directory.CreateDirectory(container);
            Fill(outside, 2 * 1024 * 1024);

            var link = Path.Combine(container, "Thundersnipe");

            if (!TryMakeLink(link, outside))
            {
                Skip("a junction in a container is never judged (could not make one)");
            }
            else
            {
                var traces = new[] { new DeadTrace("Thundersnipe", "gone") };
                var found = OrphanSweep.Run([], [container], traces, SurveyNow);

                Check("a junction is not judged, however well its name matches", found.Count == 0);
                Check("and the thing it points at is still there", Directory.Exists(outside));
            }

            // A folder that already has a row of its own. Counting the npm cache as
            // both a cache and a leftover is how a survey's total stops meaning
            // anything, and it is what the real machine did before this rule.
            var cache = Path.Combine(container, "Thundersnipe-cache");
            Fill(cache, 2 * 1024 * 1024);

            Check("a folder the cache catalogue already measures is not a leftover too",
                OrphanSweep.Judge(cache, [], [], SurveyNow, [cache]) is null);

            Check("nor one that holds a folder the catalogue measures",
                OrphanSweep.Judge(cache, [], [], SurveyNow,
                    [Path.Combine(cache, "inner")]) is null);

            Check("and a folder nothing else covers still gets judged",
                OrphanSweep.Judge(cache, [], [], SurveyNow,
                    [Path.Combine(container, "something-else")]) is not null);

            // Two below the drive root is the floor everywhere else in this module
            // and it is the floor here. A container directly on the drive would put
            // its children one below the root.
            Check("a candidate too shallow to be anything is refused",
                OrphanSweep.Judge("C:\\Thing", [], [], SurveyNow) is null);
        }
        finally
        {
            Scrub(sandbox);
        }
    }

    private static OrphanVerdict? Verdict(IReadOnlyList<OrphanCandidate> found, string name) =>
        found.FirstOrDefault(c => c.Name == name)?.Verdict;

    // ---- the one that touches the real machine ----

    /// <summary>
    /// That the survey's own removal route really sends a folder to the Recycle
    /// Bin, through the real gate, and reports a figure it measured afterwards.
    ///
    /// Off without <c>--live</c>, because it leaves one folder in the Recycle Bin —
    /// which is outside the throwaway folder, and the rest of this file promises
    /// not to go there. The folder it makes is its own, four kilobytes, named so
    /// it is obvious what it was.
    ///
    /// It is worth doing for real because the two things that could be wrong here
    /// cannot be proved any other way: that the shell accepts the batch, and that
    /// the figure on the page is a second measurement rather than a total of what
    /// was asked for.
    /// </summary>
    private static void SurveyRemovalLiveCheck()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
        {
            Skip("the disk survey really recycles a leftover (no LocalAppData)");
            return;
        }

        // Directly inside a real container, because that is the only place the
        // leftover gate admits — a folder under %TEMP% would be refused and the
        // check would prove nothing.
        var folder = Path.Combine(local, "Islet-space-check-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            Fill(folder, 4096);

            var row = new SpaceRow
            {
                Key = "leftover:" + folder,
                Label = Path.GetFileName(folder),
                What = "",
                Cost = "",
                Comeback = "",
                Group = SpaceGroup.Leftovers,
                Action = SpaceAction.LookOnly,
                Caution = SpaceCaution.Careful,
                RecyclePaths = [folder],
                Bytes = 4096,
            };

            var outcomes = new SpaceSurvey().Clear([row]);

            Eq("the survey reported on exactly the one row", 1, outcomes.Count);
            Check("it went to the Recycle Bin, not to nowhere", outcomes[0].WentToRecycleBin);
            Check("the folder is gone from where it was", !Directory.Exists(folder));
            Eq("nothing was left behind to measure", 0L, outcomes[0].BytesAfter);
            Eq("and the freed figure is what was in it", 4096L, outcomes[0].BytesRemoved);
            Check("it was not refused", !outcomes[0].Refused);

            Console.WriteLine($"        (left in the Recycle Bin: {Path.GetFileName(folder)}, 4 KB)");
        }
        finally
        {
            Scrub(folder);
        }
    }

    /// <summary>Removes a throwaway folder, link or no link, without complaining.</summary>
    private static void Scrub(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (IOException) { /* a link inside it; the next reboot's temp sweep gets it */ }
        catch (UnauthorizedAccessException) { /* ditto */ }
    }
}
