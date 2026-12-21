// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep;

/// <summary>One band of ages, and what falls in it.</summary>
/// <param name="Label">How the page names it.</param>
/// <param name="Files">How many.</param>
/// <param name="Bytes">How much.</param>
internal readonly record struct AgeBucket(string Label, int Files, long Bytes);

/// <summary>What one folder turned out to hold.</summary>
internal sealed class MessagingScan
{
    internal required MessagingFolder Folder { get; init; }

    /// <summary>False when the folder is not there, which is the normal case for an app nobody installed.</summary>
    internal required bool Exists { get; init; }

    /// <summary>
    /// The folder's path with every link along it resolved, or null when it could
    /// not be resolved. Null means nothing may be removed from it: the sweep has no
    /// trustworthy root to compare against.
    /// </summary>
    internal string? ResolvedRoot { get; init; }

    internal List<MessagingFile> Files { get; } = [];

    /// <summary>Folders inside it that could not be read. The totals are "at least this much".</summary>
    internal int Unreadable { get; set; }

    /// <summary>Links found and stepped over, counted so the page can say the walk did not follow them.</summary>
    internal int LinksSkipped { get; set; }

    /// <summary>True when the walk stopped at <see cref="MessagingScanner.FileLimit"/>.</summary>
    internal bool Truncated { get; set; }

    internal long Bytes => Files.Sum(f => f.Bytes);

    internal int Count => Files.Count;

    internal long BytesOf(MediaKind kind) => Files.Where(f => f.Kind == kind).Sum(f => f.Bytes);

    internal int CountOf(MediaKind kind) => Files.Count(f => f.Kind == kind);
}

/// <summary>
/// Walking a messaging folder and writing down what is in it. Nothing here removes
/// anything; this is the whole of step one.
///
/// The walk is the same shape as <see cref="FolderSize"/>'s and for the same
/// reasons — explicit stack, every folder its own try, reparse points stepped over
/// rather than followed — with one addition: it keeps each file rather than only
/// adding up bytes, because every number this feature prints has to be traceable
/// to a list of names it will show you before it touches one of them.
/// </summary>
internal static class MessagingScanner
{
    /// <summary>
    /// How many files one folder's listing may hold.
    ///
    /// A downloads folder with a quarter of a million files in it is not a thought
    /// experiment — it is what six years of a busy group chat looks like — and
    /// holding a record per file is what lets the page show the plan. At the limit
    /// the scan stops and says so, rather than growing until the machine swaps.
    /// A truncated scan still measures and still previews; it just says the real
    /// total is larger.
    /// </summary>
    internal const int FileLimit = 200_000;

    /// <summary>The age bands the page shows, in days. Each is an upper bound.</summary>
    private static readonly int[] BucketDays = [7, 30, 90, 365];

    private static readonly string[] BucketLabels =
    [
        "In the last week",
        "A week to a month old",
        "One to three months old",
        "Three months to a year old",
        "Over a year old",
    ];

    /// <summary>
    /// Measures one folder. A folder that is not there is not an error and not a
    /// warning: it is an app that is not installed, which is most of this list on
    /// most machines.
    /// </summary>
    internal static MessagingScan Measure(MessagingFolder folder, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(folder);

        var resolved = Allowlist.Resolve(folder.Path);

        bool exists;
        try { exists = Directory.Exists(folder.Path); }
        catch (IOException) { exists = false; }
        catch (UnauthorizedAccessException) { exists = false; }

        var scan = new MessagingScan
        {
            Folder = folder,
            Exists = exists,
            ResolvedRoot = resolved,
        };

        if (!exists) return scan;

        // The folder itself being a link is a refusal, not something to resolve and
        // carry on with. A downloads folder that has become a junction to somewhere
        // else is either a deliberate redirection — in which case the target is a
        // folder this list never checked — or something has gone wrong; neither is
        // a thing to start deleting out of.
        try
        {
            var info = new DirectoryInfo(folder.Path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                scan.LinksSkipped++;
                return scan;
            }
        }
        catch (IOException) { return scan; }
        catch (UnauthorizedAccessException) { return scan; }

        Walk(folder.Path, scan, cancel);
        return scan;
    }

    /// <summary>The age bands for a scan, newest first, with the empty ones dropped.</summary>
    internal static IReadOnlyList<AgeBucket> Buckets(IEnumerable<MessagingFile> files, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(files);

        var counts = new int[BucketLabels.Length];
        var bytes = new long[BucketLabels.Length];

        var futureFiles = 0;
        long futureBytes = 0;

        foreach (var file in files)
        {
            if (file.IsFutureDated(now))
            {
                futureFiles++;
                futureBytes += file.Bytes;
                continue;
            }

            var age = file.AgeDays(now);

            // The same boundary the rules use: a file exactly seven days old is in
            // the first band, not the second, because "older than seven days" is
            // strictly older. If these two ever disagree, the page shows a file in
            // a band the rule will not take, which is exactly the sort of quiet
            // wrongness this feature cannot afford.
            var index = BucketLabels.Length - 1;
            for (var i = 0; i < BucketDays.Length; i++)
            {
                if (age <= BucketDays[i]) { index = i; break; }
            }

            counts[index]++;
            bytes[index] += file.Bytes;
        }

        var list = new List<AgeBucket>();
        for (var i = 0; i < BucketLabels.Length; i++)
        {
            if (counts[i] > 0) list.Add(new AgeBucket(BucketLabels[i], counts[i], bytes[i]));
        }

        if (futureFiles > 0)
        {
            list.Add(new AgeBucket("Dated in the future", futureFiles, futureBytes));
        }

        return list;
    }

    /// <summary>
    /// How much of a scan is older than a given number of days — the number the
    /// page puts next to the retention box as you move it, before any rule is on.
    /// Uses the same strictly-older comparison as everything else.
    /// </summary>
    internal static (int Files, long Bytes) OlderThan(
        IEnumerable<MessagingFile> files, int days, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(files);

        var count = 0;
        long bytes = 0;

        foreach (var file in files)
        {
            if (file.AgeDays(now) <= days) continue;
            count++;
            bytes += file.Bytes;
        }

        return (count, bytes);
    }

    private static void Walk(string root, MessagingScan scan, CancellationToken cancel)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (pending.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();

            var folder = pending.Pop();
            if (!seen.Add(folder)) continue;

            IEnumerable<FileSystemInfo> entries;
            try
            {
                var info = new DirectoryInfo(folder);
                if (!info.Exists) continue;

                entries = info.EnumerateFileSystemInfos();
            }
            catch (UnauthorizedAccessException) { scan.Unreadable++; continue; }
            catch (IOException) { scan.Unreadable++; continue; }
            catch (System.Security.SecurityException) { scan.Unreadable++; continue; }

            // Driven by hand rather than foreach: the enumerator throws part-way
            // through on a folder whose permissions change under the walk, and a
            // foreach there loses everything already found in that folder.
            using var walker = entries.GetEnumerator();
            while (true)
            {
                cancel.ThrowIfCancellationRequested();

                FileSystemInfo entry;
                try
                {
                    if (!walker.MoveNext()) break;
                    entry = walker.Current;
                }
                catch (UnauthorizedAccessException) { scan.Unreadable++; break; }
                catch (IOException) { scan.Unreadable++; break; }

                try
                {
                    var attributes = entry.Attributes;

                    // Not followed and not listed. A junction pointing back up the
                    // tree would otherwise be walked for ever, and one pointing at
                    // somebody's pictures would put their pictures in a preview of
                    // what is about to be deleted.
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        scan.LinksSkipped++;
                        continue;
                    }

                    if (entry is DirectoryInfo directory)
                    {
                        pending.Push(directory.FullName);
                        continue;
                    }

                    if (entry is not FileInfo file) continue;

                    if (scan.Files.Count >= FileLimit)
                    {
                        scan.Truncated = true;
                        return;
                    }

                    var stamp = file.LastWriteTime > file.CreationTime
                        ? file.LastWriteTime
                        : file.CreationTime;

                    scan.Files.Add(new MessagingFile(
                        file.FullName,
                        file.Length,
                        stamp,
                        Retention.KindOf(file.FullName),
                        attributes));
                }
                catch (UnauthorizedAccessException) { scan.Unreadable++; }
                catch (IOException) { scan.Unreadable++; }
            }
        }
    }
}
