// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What a scan found for one category.</summary>
internal sealed class CategoryScan
{
    internal required CleanupCategory Category { get; init; }

    /// <summary>The roots that exist, are writable, and are on the allowlist.</summary>
    internal required IReadOnlyList<string> UsableRoots { get; init; }

    internal long Bytes { get; set; }

    internal int Files { get; set; }

    /// <summary>Folders the walk could not open. A non-zero count makes the size a floor.</summary>
    internal int Unreadable { get; set; }

    /// <summary>
    /// Whether any of the category's folders is on the disk at all, whatever this
    /// process may do with it. Not the same as <see cref="Available"/>: the
    /// finished Windows Update downloads are three hundred megabytes that exist
    /// and that an ordinary account may not touch, and a page that says "not on
    /// this machine" about them is wrong rather than merely unhelpful.
    /// </summary>
    internal bool AnyRootExists { get; set; }

    /// <summary>False when there is nothing here to offer, with <see cref="Reason"/> saying why.</summary>
    internal bool Available => UsableRoots.Count > 0 || Category.IsRecycleBin;

    /// <summary>Why it is unavailable, or why the number is approximate. Shown as written.</summary>
    internal string? Reason { get; set; }
}

/// <summary>What a clean actually did, measured afterwards.</summary>
internal sealed record CleanOutcome(
    string Key,
    string Label,
    long BytesBefore,
    long BytesAfter,
    int EntriesRemoved,
    int EntriesSkipped,
    bool WentToRecycleBin,
    bool Refused)
{
    /// <summary>
    /// What left the folder. Not the same as what the disk got back when
    /// <see cref="WentToRecycleBin"/> is true — then the bytes are still on the disk,
    /// in the Recycle Bin, and the page says so instead of counting them as freed.
    /// </summary>
    internal long BytesRemoved => Math.Max(0, BytesBefore - BytesAfter);
}

/// <summary>
/// Scanning, then cleaning, in that order and never the other way round.
///
/// The order is the whole design. Nothing here has a "clean everything" entry point,
/// because there is no number to show before the deleting starts unless the
/// measuring has already happened — and a cleaner that deletes first and reports
/// afterwards has removed the only moment at which somebody could have said no.
///
/// Both numbers on the page are measured walks: the one before, and the one after.
/// Nothing is estimated and nothing is added up from what we meant to delete. If a
/// file was locked and stayed where it was, the second walk still finds it and the
/// reported figure goes down accordingly, with no help from us.
/// </summary>
internal sealed class CleanupRunner
{
    private readonly IReadOnlyList<CleanupCategory> _categories;
    private readonly Allowlist _allowlist;

    internal CleanupRunner()
        : this(CleanupCatalog.Build())
    {
    }

    internal CleanupRunner(IReadOnlyList<CleanupCategory> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);

        _categories = categories;
        _allowlist = CleanupCatalog.AllowlistFor(categories);
    }

    internal IReadOnlyList<CleanupCategory> Categories => _categories;

    internal Allowlist Allowlist => _allowlist;

    // ---- scanning ----

    /// <summary>
    /// Measures every category. Slow — it is a full walk of several large trees —
    /// so callers run it off the UI thread and report each result as it lands.
    /// </summary>
    internal IReadOnlyList<CategoryScan> Scan(
        Action<CategoryScan>? onEach = null,
        CancellationToken cancel = default)
    {
        var results = new List<CategoryScan>();

        foreach (var category in _categories)
        {
            cancel.ThrowIfCancellationRequested();

            var scan = ScanOne(category, cancel);
            results.Add(scan);
            onEach?.Invoke(scan);
        }

        return results;
    }

    internal CategoryScan ScanOne(CleanupCategory category, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(category);

        if (category.IsRecycleBin)
        {
            var bin = Recycler.Query();
            return new CategoryScan
            {
                Category = category,
                UsableRoots = [],
                Bytes = bin.Known ? bin.Bytes : 0,
                Files = bin.Known ? (int)Math.Min(int.MaxValue, bin.Items) : 0,
                Reason = bin.Known ? null : "Windows would not say what is in it.",
            };
        }

        var usable = new List<string>();
        var missing = 0;
        var refused = 0;
        var notWritable = 0;
        var exists = false;

        foreach (var target in category.Targets)
        {
            cancel.ThrowIfCancellationRequested();

            // Allowlist first, before the disk is touched at all. A target that is
            // not on the list is a bug in the catalogue and is logged as one.
            if (!_allowlist.IsAllowed(target.Root))
            {
                refused++;
                Log.Write($"upkeep: catalogue target refused by the allowlist: {target.Root}");
                continue;
            }

            if (!Directory.Exists(target.Root)) { missing++; continue; }

            exists = true;

            if (!IsWritable(target.Root)) { notWritable++; continue; }

            usable.Add(target.Root);
        }

        var scan = new CategoryScan
        {
            Category = category,
            UsableRoots = usable,
            AnyRootExists = exists || category.IsRecycleBin,
        };

        if (usable.Count == 0)
        {
            scan.Reason =
                notWritable > 0 ? "On this machine that folder needs administrator rights, which Islet does not ask for."
                : refused > 0 ? "Refused by the allowlist. That is a bug; it has been logged."
                : missing > 0 ? "Not on this machine."
                : "Nothing to look at.";
            return scan;
        }

        var total = SizeResult.Empty;
        foreach (var root in usable)
        {
            cancel.ThrowIfCancellationRequested();
            total = total.Plus(MeasureTarget(category, root, cancel));
        }

        scan.Bytes = total.Bytes;
        scan.Files = total.Files;
        scan.Unreadable = total.Unreadable;

        if (notWritable > 0)
        {
            scan.Reason = $"{notWritable} of these folders needs administrator rights and was left out.";
        }
        else if (total.Unreadable > 0)
        {
            // C:\Windows\Temp is the live example on this machine: an ordinary
            // account may write there and may not list it, so the folder is usable
            // and its size is unknowable. Saying "empty" would be a guess.
            scan.Reason = total.Bytes > 0
                ? $"At least this much — {total.Unreadable} folder(s) could not be opened."
                : $"Islet may write here but not read it, so there is no size to show. " +
                  $"{total.Unreadable} folder(s) refused to be listed.";
        }

        return scan;
    }

    private static SizeResult MeasureTarget(CleanupCategory category, string root, CancellationToken cancel)
    {
        var names = NamesFor(category, root);
        if (names is null) return FolderSize.Measure(root, cancel);

        // A name-limited target measures only the files it is allowed to take, so
        // the figure on the page is what this category would actually remove.
        var total = SizeResult.Empty;
        foreach (var path in MatchingEntries(root, names))
        {
            cancel.ThrowIfCancellationRequested();

            try
            {
                var file = new FileInfo(path);
                if (file.Exists) total = total.Plus(new SizeResult(file.Length, 1, 0));
            }
            catch (IOException) { total = total.Plus(new SizeResult(0, 0, 1)); }
            catch (UnauthorizedAccessException) { total = total.Plus(new SizeResult(0, 0, 1)); }
        }

        return total;
    }

    // ---- cleaning ----

    /// <summary>
    /// Cleans the categories whose keys are given, and nothing else. A key that is
    /// not in the catalogue is ignored rather than guessed at.
    /// </summary>
    internal IReadOnlyList<CleanOutcome> Clean(
        IReadOnlyCollection<string> keys,
        Action<CleanOutcome>? onEach = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(keys);

        var outcomes = new List<CleanOutcome>();

        foreach (var category in _categories)
        {
            cancel.ThrowIfCancellationRequested();
            if (!keys.Contains(category.Key)) continue;

            var outcome = CleanOne(category, cancel);
            outcomes.Add(outcome);
            onEach?.Invoke(outcome);
        }

        return outcomes;
    }

    private CleanOutcome CleanOne(CleanupCategory category, CancellationToken cancel)
    {
        if (category.IsRecycleBin) return EmptyRecycleBin(category);

        var scan = ScanOne(category, cancel);
        if (scan.UsableRoots.Count == 0)
        {
            return new CleanOutcome(category.Key, category.Label, 0, 0, 0, 0, false, Refused: true);
        }

        var before = scan.Bytes;
        var removed = 0;
        var skipped = 0;
        var refusedAnything = false;

        foreach (var root in scan.UsableRoots)
        {
            cancel.ThrowIfCancellationRequested();

            var names = NamesFor(category, root);
            var entries = names is null ? TopLevelEntries(root) : MatchingEntries(root, names);

            // Every single entry is checked against the allowlist again here, right
            // before it is removed. The root passed the check a moment ago, but the
            // entries under it have not been checked at all until now — and one of
            // them can be a junction out of the tree. This is the last gate and the
            // one that matters.
            var allowed = new List<string>();
            foreach (var entry in entries)
            {
                if (_allowlist.IsAllowed(entry))
                {
                    allowed.Add(entry);
                }
                else
                {
                    skipped++;
                    Log.Write($"upkeep: refused by the allowlist at delete time: {entry}");
                }
            }

            if (allowed.Count == 0) continue;

            if (category.Removal == Removal.Recycle)
            {
                if (!Recycler.SendToRecycleBin(allowed)) refusedAnything = true;
            }
            else
            {
                foreach (var entry in allowed)
                {
                    cancel.ThrowIfCancellationRequested();

                    if (Recycler.DeleteOutright(entry)) removed++;
                    else skipped++;
                }
            }
        }

        // The honest number: walk it again. Not "what we asked to delete", not
        // "what did not throw" — what is actually still there.
        var after = SizeResult.Empty;
        foreach (var root in scan.UsableRoots) after = after.Plus(MeasureTarget(category, root, cancel));

        if (category.Removal == Removal.Recycle)
        {
            // The per-entry count is not knowable for a batch the shell performed,
            // so it is derived from what is gone rather than invented.
            removed = Math.Max(0, scan.Files - after.Files);
            skipped += Math.Max(0, after.Files);
        }

        return new CleanOutcome(
            category.Key,
            category.Label,
            before,
            after.Bytes,
            removed,
            skipped,
            category.Removal == Removal.Recycle,
            refusedAnything);
    }

    private static CleanOutcome EmptyRecycleBin(CleanupCategory category)
    {
        var before = Recycler.Query();
        var ok = Recycler.Empty();
        var after = Recycler.Query();

        var removedItems = before.Known && after.Known
            ? (int)Math.Max(0, Math.Min(int.MaxValue, before.Items - after.Items))
            : 0;

        return new CleanOutcome(
            category.Key,
            category.Label,
            before.Known ? before.Bytes : 0,
            after.Known ? after.Bytes : 0,
            removedItems,
            0,
            WentToRecycleBin: false,
            Refused: !ok);
    }

    // ---- helpers ----

    private static IReadOnlyList<string>? NamesFor(CleanupCategory category, string root) =>
        category.Targets.FirstOrDefault(t =>
            string.Equals(t.Root, root, StringComparison.OrdinalIgnoreCase))?.FileNames;

    private static List<string> TopLevelEntries(string root)
    {
        try
        {
            return [.. Directory.EnumerateFileSystemEntries(root)];
        }
        catch (UnauthorizedAccessException) { return []; }
        catch (IOException) { return []; }
    }

    private static List<string> MatchingEntries(string root, IReadOnlyList<string> names)
    {
        var found = new List<string>();

        foreach (var name in names)
        {
            try
            {
                // Top level only. A pattern is a fixed name from the catalogue, not
                // something a person can type, and it never descends.
                found.AddRange(Directory.EnumerateFiles(root, name, SearchOption.TopDirectoryOnly));
            }
            catch (UnauthorizedAccessException) { /* nothing of that name we may see */ }
            catch (IOException) { /* ditto */ }
            catch (ArgumentException) { /* a pattern the catalogue got wrong */ }
        }

        return found;
    }

    /// <summary>
    /// Whether this process can write here, asked by writing.
    ///
    /// Reading the ACL and working it out gives the wrong answer often enough to be
    /// useless — inherited denies, virtualisation, and the several ways Windows can
    /// say yes and mean no. A probe file, made and removed, is the only answer that
    /// matches what the delete will do.
    /// </summary>
    internal static bool IsWritable(string root)
    {
        var probe = Path.Combine(root, $".islet-upkeep-probe-{Guid.NewGuid():N}");

        try
        {
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1,
                       FileOptions.DeleteOnClose))
            {
                return true;
            }
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return false; }
        catch (System.Security.SecurityException) { return false; }
        finally
        {
            // DeleteOnClose does the work; this is for the case where the handle was
            // closed by something else and the file outlived it.
            try { if (File.Exists(probe)) File.Delete(probe); }
            catch (IOException) { /* it will be collected with the rest of the folder */ }
            catch (UnauthorizedAccessException) { /* ditto */ }
        }
    }
}
