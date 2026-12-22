// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>How full the drive is, for the sentence at the top of the page.</summary>
internal readonly record struct DriveFacts(string Name, long Total, long Free, bool Known)
{
    internal long Used => Known ? Math.Max(0, Total - Free) : 0;
}

/// <summary>
/// The disk survey: everything that is eating the drive, measured, in one list.
///
/// It is three different questions behind one page, and keeping them apart is what
/// makes the page honest:
///
///   * Folders Islet may clear. These go through <see cref="CleanupRunner"/> and
///     its allowlist, unchanged — the gate that already exists is the gate.
///   * Folders only Windows may clear, and folders nobody should. These are
///     measured and never touched; there is no allowlist involved because nothing
///     is going to be deleted. Measuring is not touching.
///   * Things found by looking rather than by being on a list: build output inside
///     working trees, and folders in AppData whose program appears to be gone.
///     These are the two that could do harm, so neither can be reached without a
///     person reading what was found and ticking it, build output cannot be
///     reached at all, and the leftover sweep offers only what a record on this
///     machine says is gone.
///
/// Nothing here runs on the UI thread, nothing here is ticked by default, and
/// every number is a walk rather than an estimate.
/// </summary>
internal sealed class SpaceSurvey
{
    private readonly CleanupRunner _runner;
    private readonly Allowlist _leftoverGate;
    private readonly IReadOnlyList<string> _containers;

    internal SpaceSurvey()
        : this(new CleanupRunner(), Allowlist.OfLeftoverContainers(), Allowlist.LeftoverContainers())
    {
    }

    internal SpaceSurvey(CleanupRunner runner, Allowlist leftoverGate, IReadOnlyList<string> containers)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(leftoverGate);
        ArgumentNullException.ThrowIfNull(containers);

        _runner = runner;
        _leftoverGate = leftoverGate;
        _containers = containers;
    }

    /// <summary>How much of the system drive is gone. Unknown rather than zero on failure.</summary>
    internal static DriveFacts Drive()
    {
        try
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var root = Path.GetPathRoot(windows);
            if (string.IsNullOrEmpty(root)) return new DriveFacts("", 0, 0, false);

            var drive = new DriveInfo(root);
            if (!drive.IsReady) return new DriveFacts(root, 0, 0, false);

            return new DriveFacts(root, drive.TotalSize, drive.AvailableFreeSpace, true);
        }
        catch (IOException) { return new DriveFacts("", 0, 0, false); }
        catch (UnauthorizedAccessException) { return new DriveFacts("", 0, 0, false); }
        catch (ArgumentException) { return new DriveFacts("", 0, 0, false); }
    }

    /// <summary>
    /// Walks everything and reports each row as it is answered, so the page fills
    /// in rather than appearing all at once after four minutes.
    /// </summary>
    /// <param name="onRow">Called with each finished row, off the UI thread.</param>
    /// <param name="onProgress">Called with the place being measured, for the status line.</param>
    internal IReadOnlyList<SpaceRow> Scan(
        Action<SpaceRow>? onRow = null,
        Action<string>? onProgress = null,
        CancellationToken cancel = default)
    {
        var rows = new List<SpaceRow>();

        void Emit(SpaceRow row)
        {
            rows.Add(row);
            onRow?.Invoke(row);
        }

        // 1. The folders Islet can clear, through the gate that already exists.
        foreach (var category in _runner.Categories)
        {
            cancel.ThrowIfCancellationRequested();
            onProgress?.Invoke(category.Label);

            Emit(FromCategory(_runner.ScanOne(category, cancel)));
        }

        // 2. The folders only Windows can clear, and the ones nobody should.
        foreach (var row in SpaceCatalog.Observed())
        {
            cancel.ThrowIfCancellationRequested();
            onProgress?.Invoke(row.Label);

            Measure(row, cancel);
            Emit(row);
        }

        // 3. Build output, reported and never removable.
        cancel.ThrowIfCancellationRequested();
        onProgress?.Invoke("Build output in your own folders");
        Emit(BuildOutputRow(onProgress, cancel));

        // 4. Folders whose program appears to be gone.
        cancel.ThrowIfCancellationRequested();
        onProgress?.Invoke("Folders left behind by programs that are gone");

        foreach (var row in LeftoverRows(onProgress, cancel)) Emit(row);

        rows.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
        return rows;
    }

    // ---- rows ----

    private static SpaceRow FromCategory(CategoryScan scan)
    {
        var category = scan.Category;

        return new SpaceRow
        {
            Key = category.Key,
            Label = category.Label,
            What = category.Why,
            Cost = category.Cost,
            Comeback = category.Comeback,
            Group = category.Group,
            Caution = category.Caution,

            // A category whose folders turned out to be out of reach, but which has
            // a command Windows would accept, stops being a thing Islet does and
            // becomes a thing Islet tells you how to do.
            Action = !scan.Available && category.ManualCommand is not null
                ? SpaceAction.WindowsTool
                : SpaceAction.Clear,
            ManualCommand = category.ManualCommand,
            Category = category,
            Bytes = scan.Bytes,
            Files = scan.Files,
            Unreadable = scan.Unreadable,
            Available = scan.Available,
            Present = scan.AnyRootExists,
            Reason = scan.Reason,
        };
    }

    private static void Measure(SpaceRow row, CancellationToken cancel)
    {
        var total = SizeResult.Empty;
        var present = 0;

        foreach (var path in row.MeasurePaths)
        {
            cancel.ThrowIfCancellationRequested();

            if (Directory.Exists(path))
            {
                present++;
                total = total.Plus(FolderSize.Measure(path, cancel));
                continue;
            }

            try
            {
                var file = new FileInfo(path);
                if (!file.Exists) continue;

                present++;
                total = total.Plus(new SizeResult(file.Length, 1, 0));
            }
            catch (IOException) { present++; total = total.Plus(new SizeResult(0, 0, 1)); }
            catch (UnauthorizedAccessException) { present++; total = total.Plus(new SizeResult(0, 0, 1)); }
        }

        row.Bytes = total.Bytes;
        row.Files = total.Files;
        row.Unreadable = total.Unreadable;
        row.Available = present > 0;
        row.Present = present > 0;

        if (!row.Available)
        {
            row.Reason = "Not on this machine, or not readable by this account.";
        }
        else if (total.Bytes == 0 && total.Unreadable > 0)
        {
            row.Reason = "This process may not read it, so there is no size to show. " +
                         "It is almost certainly not empty.";
        }
        else if (total.Unreadable > 0)
        {
            row.Reason = $"At least this much — {total.Unreadable} folder(s) could not be opened.";
        }
    }

    private static SpaceRow BuildOutputRow(Action<string>? onProgress, CancellationToken cancel)
    {
        var folders = BuildOutput.Find(
            profile: null,
            onFolder: path => onProgress?.Invoke(Path.GetFileName(Path.GetDirectoryName(path) ?? path)),
            cancel);

        var bytes = folders.Sum(f => f.Bytes);
        var files = folders.Sum(f => f.Files);

        var detail = new System.Text.StringBuilder();
        foreach (var folder in folders.Take(10))
        {
            detail.Append("•  ").Append(FolderSize.Describe(folder.Bytes)).Append("  ")
                  .Append(folder.Path).Append("  — ").Append(folder.Kind)
                  .Append(", proved by ").Append(folder.Evidence).Append('\n');
        }

        if (folders.Count > 10)
        {
            detail.Append("…and ").Append(folders.Count - 10)
                  .Append(" more, together ")
                  .Append(FolderSize.Describe(folders.Skip(10).Sum(f => f.Bytes)))
                  .Append('.');
        }

        return new SpaceRow
        {
            Key = "build-output",
            Label = $"Build output in your own folders ({folders.Count} folder(s))",
            What = "node_modules, bin, obj and target folders, each one proved by the project " +
                   "file sitting beside it. These are usually the single largest thing on a " +
                   "developer's drive and the hardest to see.",
            Cost = "Deleting one costs a restore or a rebuild of that project, and nothing else.",
            Comeback = "With the next install or build, in full.",
            Group = SpaceGroup.Leftovers,
            Action = SpaceAction.LookOnly,
            Caution = SpaceCaution.Careful,
            Bytes = bytes,
            Files = files,
            Available = folders.Count > 0,
            Present = folders.Count > 0,
            Reason = folders.Count > 0 ? null : "None found under your profile.",
            Detail = detail.Length > 0 ? detail.ToString().TrimEnd('\n') : null,
            SizeCaveat =
                "Islet will not delete any of this and there is no box on this row. Build " +
                "output lives inside working trees, and the allowlist refuses every folder " +
                "people keep code in — Projects, source, repos, git, dev, Documents, Desktop. " +
                "That refusal is the reason this module has never eaten anybody's work and it " +
                "is not being widened for a few gigabytes. Clear one yourself in a directory " +
                "you picked.",
            ManualCommand = "Remove-Item -Recurse -Force .\\node_modules",
        };
    }

    private List<SpaceRow> LeftoverRows(Action<string>? onProgress, CancellationToken cancel)
    {
        var installed = InstalledApps.List(cancel);
        var traces = OrphanSweep.DeadTraces(installed, cancel);

        // Everything the cache catalogue already measures, so a folder that has a
        // row of its own does not get a second one here.
        var accountedFor = _runner.Categories
            .SelectMany(c => c.Targets)
            .Select(t => t.Root)
            .ToList();

        var candidates = OrphanSweep.Run(
            installed,
            _containers,
            traces,
            DateTime.UtcNow,
            accountedFor,
            onFolder: path => onProgress?.Invoke(Path.GetFileName(path)),
            cancel);

        Log.Write(
            $"upkeep: disk survey judged {candidates.Count} AppData folder(s) — " +
            $"{candidates.Count(c => c.Verdict == OrphanVerdict.Recorded)} recorded, " +
            $"{candidates.Count(c => c.Verdict == OrphanVerdict.Dormant)} dormant, " +
            $"{candidates.Count(c => c.Verdict == OrphanVerdict.Ambiguous)} ambiguous");

        var rows = new List<SpaceRow>();

        foreach (var candidate in candidates)
        {
            // Only a folder a record says is gone gets a box. Dormant and ambiguous
            // rows are shown — the space is real and the person may know exactly
            // what the folder is — but Islet does not offer to remove them, because
            // Islet does not know.
            var offered = candidate.Verdict == OrphanVerdict.Recorded;

            rows.Add(new SpaceRow
            {
                Key = "leftover:" + candidate.Path,
                Label = candidate.Name,
                What = Describe(candidate),
                Cost = offered
                    ? "If the match is wrong, a trip to the Recycle Bin. Nothing here is deleted."
                    : "Islet will not remove this one. Remove it yourself only if you know what it is.",
                Comeback = "Not at all, unless you put the program back.",
                Group = SpaceGroup.Leftovers,
                Action = SpaceAction.LookOnly,
                Caution = SpaceCaution.Careful,
                Evidence = candidate.Ambiguity is null
                    ? candidate.Evidence
                    : candidate.Evidence + "\n" + candidate.Ambiguity,
                RecyclePaths = offered ? [candidate.Path] : [],
                Present = true,
                Bytes = candidate.Bytes,
                Files = candidate.Files,
                Detail = candidate.Path,
            });
        }

        return rows;
    }

    private static string Describe(OrphanCandidate candidate) => candidate.Verdict switch
    {
        OrphanVerdict.Recorded =>
            "A folder in AppData whose program this machine records as gone.",
        OrphanVerdict.Dormant =>
            "A folder in AppData that nothing installed answers to and nothing has touched in over a year.",
        _ => "A folder in AppData that nothing installed answers to.",
    };

    // ---- clearing ----

    /// <summary>
    /// Clears the rows that were ticked, and nothing else.
    ///
    /// Two routes, because there are two kinds of row: a catalogue category goes
    /// through <see cref="CleanupRunner"/> exactly as it always has, and a leftover
    /// folder goes to the Recycle Bin after the leftover gate has been asked again,
    /// here, immediately before it goes. Not once when the list was made — the list
    /// was made minutes ago and a folder can be a junction by now.
    /// </summary>
    internal IReadOnlyList<CleanOutcome> Clear(
        IReadOnlyList<SpaceRow> chosen,
        Action<CleanOutcome>? onEach = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(chosen);

        var outcomes = new List<CleanOutcome>();

        var keys = chosen
            .Where(r => r.Action == SpaceAction.Clear && r.Category is not null)
            .Select(r => r.Category!.Key)
            .ToList();

        if (keys.Count > 0)
        {
            foreach (var outcome in _runner.Clean(keys, onEach, cancel)) outcomes.Add(outcome);
        }

        foreach (var row in chosen.Where(r => r.RecyclePaths.Count > 0))
        {
            cancel.ThrowIfCancellationRequested();

            var outcome = Recycle(row);
            outcomes.Add(outcome);
            onEach?.Invoke(outcome);
        }

        return outcomes;
    }

    private CleanOutcome Recycle(SpaceRow row)
    {
        var allowed = new List<string>();
        var refused = 0;

        foreach (var path in row.RecyclePaths)
        {
            if (LeftoverHunt.IsALink(path))
            {
                refused++;
                Log.Write($"upkeep: disk survey refused a leftover that is now a link: {path}");
                continue;
            }

            if (!_leftoverGate.IsAllowed(path) || !Allowlist.IsSafeLeftoverCandidate(path))
            {
                refused++;
                Log.Write($"upkeep: disk survey refused a leftover at the moment of deleting: {path}");
                continue;
            }

            allowed.Add(path);
        }

        if (allowed.Count == 0)
        {
            return new CleanOutcome(row.Key, row.Label, row.Bytes, row.Bytes, 0, refused, true, Refused: true);
        }

        var accepted = Recycler.SendToRecycleBin(allowed);

        // What is still there, asked of the disk rather than of the shell's
        // return value. A folder something has open stays, and says so.
        var after = SizeResult.Empty;
        var left = 0;

        foreach (var path in allowed)
        {
            if (!Directory.Exists(path)) continue;

            left++;
            after = after.Plus(FolderSize.Measure(path, CancellationToken.None));
        }

        return new CleanOutcome(
            row.Key,
            row.Label,
            row.Bytes,
            after.Bytes,
            allowed.Count - left,
            refused + left,
            WentToRecycleBin: true,
            Refused: !accepted && left == allowed.Count);
    }
}
