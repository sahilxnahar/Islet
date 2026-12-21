// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What a sweep actually did, as opposed to what it meant to do.</summary>
internal sealed class SweepOutcome
{
    internal required MessagingFolder Folder { get; init; }

    /// <summary>Files verified gone from the disk afterwards. Nothing else is counted.</summary>
    internal List<MessagingFile> Removed { get; } = [];

    /// <summary>Files that are still there, with the reason, including ones the shell claimed to have taken.</summary>
    internal List<(MessagingFile File, SkipReason Reason)> Skipped { get; } = [];

    internal long BytesRemoved => Removed.Sum(f => f.Bytes);

    internal long BytesSkipped => Skipped.Sum(s => s.File.Bytes);

    /// <summary>True when the whole thing was refused before any file was touched.</summary>
    internal bool Blocked { get; init; }

    internal string? BlockedReason { get; init; }
}

/// <summary>
/// Carrying out a plan: the only code in this feature that removes anything.
///
/// Three promises, and the shape of the code is each of them:
///
///   * The Recycle Bin, or nothing. <see cref="Recycler.SendToRecycleBin"/> and no
///     other route. There is no fallback to <c>File.Delete</c> — not when the bin
///     refuses the file, not when the file is too large for the bin, not when the
///     shell returns an error nobody recognises. A file that cannot be recycled
///     stays where it is and is reported as skipped. This is the opposite of what
///     most cleaners do and it is the entire point: "I can get this back" has to
///     be true, or the box should not have been tickable.
///
///   * Everything is re-checked at the moment of removal. The plan was built
///     against a scan that may be minutes old; in between, a file can have been
///     replaced by a link, had its read-only bit set, or been opened. Each file is
///     stat'ed again and put through the same refusals before it is handed to the
///     shell.
///
///   * The report is what the disk says, not what the shell said. After the shell
///     has been through, every file is checked for existence, and only the ones
///     that are genuinely gone are counted as removed. A file the shell reported
///     success for and left behind is reported as still there — which is the one
///     failure mode this feature was told, in so many words, not to have.
/// </summary>
internal static class MessagingSweeper
{
    /// <summary>
    /// How many paths go into the shell in one call. One call for the lot is
    /// fastest, but one locked file aborts the whole operation, so a bad file in a
    /// batch of fifty thousand would leave fifty thousand untouched. Batching keeps
    /// the shell calls cheap and keeps the blast radius of one bad file small; a
    /// failed batch is then retried one file at a time so the rest still go.
    /// </summary>
    private const int BatchSize = 100;

    /// <summary>
    /// Removes what <paramref name="plan"/> says to remove, into the Recycle Bin.
    ///
    /// <paramref name="root"/> is the folder's resolved path. A null or empty root
    /// blocks the whole sweep: without a trustworthy root there is nothing to
    /// check "is this file still inside the folder" against, and a check that
    /// cannot be made is not a check that passes.
    /// </summary>
    internal static SweepOutcome Sweep(RetentionPlan plan, string? root, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var folder = plan.Folder;

        // The third lock. The catalogue says this folder is not sweepable, the page
        // offers no rule for it, the plan builder returns an empty plan for it, and
        // this refuses it as well. Three locks on a door that, if it ever opened,
        // would delete the only copy of somebody's messages.
        if (!folder.Sweepable)
        {
            return new SweepOutcome
            {
                Folder = folder,
                Blocked = true,
                BlockedReason = "This folder is the app's own data and is never swept.",
            };
        }

        if (string.IsNullOrEmpty(root))
        {
            return new SweepOutcome
            {
                Folder = folder,
                Blocked = true,
                BlockedReason = "The folder's real path could not be worked out, so nothing was touched.",
            };
        }

        var outcome = new SweepOutcome { Folder = folder };

        // Whatever the plan already knew it could not take comes straight across,
        // so the report is the whole story rather than only the part this method
        // dealt with.
        foreach (var skip in plan.Skipping) outcome.Skipped.Add(skip);

        var candidates = new List<MessagingFile>();

        foreach (var file in plan.Removing)
        {
            cancel.ThrowIfCancellationRequested();

            var (fresh, unreadable) = Restat(file);

            if (unreadable)
            {
                // The file is there and will not say what it is. A file whose
                // attributes cannot be read is a file whose read-only and reparse
                // bits cannot be checked, and those two checks are not optional.
                outcome.Skipped.Add((file, SkipReason.Refused));
                continue;
            }

            if (fresh is null)
            {
                // Gone between the scan and now. Not an error and not a removal:
                // somebody else got there first, so it is not ours to count.
                continue;
            }

            var refusal = Retention.Refuse(folder, root, fresh.Value);
            if (refusal != SkipReason.None)
            {
                outcome.Skipped.Add((fresh.Value, refusal));
                continue;
            }

            candidates.Add(fresh.Value);
        }

        if (candidates.Count == 0) return outcome;

        Recycle(candidates, cancel);
        Verify(candidates, outcome);

        Log.Write(
            $"upkeep: messaging sweep of {folder.Key} removed {outcome.Removed.Count} " +
            $"({FolderSize.Describe(outcome.BytesRemoved)}), left {outcome.Skipped.Count}");

        return outcome;
    }

    /// <summary>
    /// Hands the files to the shell in batches, falling back to one at a time for
    /// a batch the shell refused. Says nothing about what succeeded —
    /// <see cref="Verify"/> decides that by looking at the disk.
    /// </summary>
    private static void Recycle(List<MessagingFile> files, CancellationToken cancel)
    {
        for (var start = 0; start < files.Count; start += BatchSize)
        {
            cancel.ThrowIfCancellationRequested();

            var count = Math.Min(BatchSize, files.Count - start);
            var batch = new List<string>(count);
            for (var i = 0; i < count; i++) batch.Add(files[start + i].Path);

            if (Recycler.SendToRecycleBin(batch)) continue;

            // One of them was locked, or too large for the bin and the warning was
            // declined, or the shell simply said no. Which one is not knowable from
            // the return value, so each is offered on its own and the ones that can
            // go, go.
            foreach (var path in batch)
            {
                cancel.ThrowIfCancellationRequested();
                Recycler.SendToRecycleBin([path]);
            }
        }
    }

    /// <summary>
    /// Looks at the disk and decides what actually happened.
    ///
    /// This is the method that makes the report honest. The shell's return value is
    /// not consulted here at all: a file that is gone was removed, a file that is
    /// still there was not, and no amount of success reported upstream changes
    /// either answer.
    /// </summary>
    private static void Verify(List<MessagingFile> files, SweepOutcome outcome)
    {
        foreach (var file in files)
        {
            bool present;
            try { present = File.Exists(file.Path); }
            catch (IOException) { present = true; }
            catch (UnauthorizedAccessException) { present = true; }

            if (present) outcome.Skipped.Add((file, SkipReason.Refused));
            else outcome.Removed.Add(file);
        }
    }

    /// <summary>
    /// The file as it is right now. Re-read rather than trusted, because the plan
    /// the person approved was built against a scan and the disk has had time to
    /// change since.
    /// </summary>
    /// <returns>
    /// A null file with <c>Unreadable</c> false means it has gone; <c>Unreadable</c>
    /// true means it is there and would not say what it is, which the caller treats
    /// as a refusal rather than reaching for the stale attributes from the scan.
    /// </returns>
    private static (MessagingFile? File, bool Unreadable) Restat(MessagingFile file)
    {
        try
        {
            var info = new FileInfo(file.Path);
            if (!info.Exists) return (null, false);

            var stamp = info.LastWriteTime > info.CreationTime
                ? info.LastWriteTime
                : info.CreationTime;

            return (new MessagingFile(
                info.FullName,
                info.Length,
                stamp,
                Retention.KindOf(info.FullName),
                info.Attributes), false);
        }
        catch (IOException) { return (null, true); }
        catch (UnauthorizedAccessException) { return (null, true); }
        catch (System.Security.SecurityException) { return (null, true); }
        catch (ArgumentException) { return (null, false); }
    }
}
