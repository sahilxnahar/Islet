// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Files;

/// <param name="Removed">In the Recycle Bin now.</param>
/// <param name="Kept">Ticked, and still where they were, each with why.</param>
internal sealed record RemovalResult(IReadOnlyList<DuplicateCopy> Removed, IReadOnlyList<(string Path, string Why)> Kept)
{
    internal long Freed => Removed.Sum(c => c.Frees);
}

/// <summary>
/// The gate in front of the Recycle Bin.
///
/// The page already stops every copy in a group being ticked. This does not trust it. A
/// file goes only if this scan found it, it is inside a folder that was picked, it is
/// exactly as it was when it was compared, and another copy of it has just been opened,
/// checked, and is being held open so that nothing can change or remove it meanwhile.
/// Whatever cannot be shown to be all of those stays.
/// </summary>
internal sealed class DuplicateRemoval(DuplicateReport report, Func<string, bool> isProtected)
{
    private const int BatchSize = 100;

    /// <summary>The checks replace these two; nothing else does.</summary>
    internal Func<IReadOnlyList<string>, IntPtr, IReadOnlyList<string?>> Send { get; init; } = Recycler.Send;

    internal Func<string, BinState> Bin { get; init; } = Recycler.StateOf;

    private sealed record Ready(DuplicateCopy Copy, SafeFileHandle Handle);

    /// <summary>Not for the UI thread. Stopping it stops before the next batch; what has gone is in the Recycle Bin.</summary>
    internal RemovalResult Remove(IReadOnlySet<string> ticked, IntPtr owner, IProgress<double>? progress, CancellationToken cancel)
    {
        var removed = new List<DuplicateCopy>();
        var kept = new List<(string, string)>();
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var groups = report.Groups
            .Select(g => (Group: g, Going: g.Copies.Where(c => ticked.Contains(c.Path)).ToList()))
            .Where(g => g.Going.Count > 0)
            .ToList();

        foreach (var (_, going) in groups) found.UnionWith(going.Select(c => c.Path));
        kept.AddRange(ticked.Where(p => !found.Contains(p)).Select(p => (p, "It was not in the results.")));

        kept.AddRange(NoRoom(groups, out var refusedVolumes));

        var handled = 0;
        var batch = new List<Ready>();
        var held = new List<SafeFileHandle>();
        try
        {
            foreach (var (group, going) in groups)
            {
                if (cancel.IsCancellationRequested)
                {
                    kept.AddRange(going.Select(c => (c.Path, "You stopped before it was its turn.")));
                    continue;
                }

                var able = going.Where(c => !refusedVolumes.Contains(Recycler.VolumeOf(c.Path) ?? string.Empty)).ToList();
                if (able.Count > 0) Prepare(group, going, able, batch, held, kept);

                if (batch.Count >= BatchSize)
                {
                    handled += batch.Count;
                    Go(batch, held, removed, kept, owner);
                    progress?.Report((double)handled / found.Count);
                }
            }

            Go(batch, held, removed, kept, owner);
        }
        finally
        {
            foreach (var handle in held) handle.Dispose();
            foreach (var ready in batch) ready.Handle.Dispose();
        }

        Log.Write($"files: {removed.Count} duplicates went to the Recycle Bin, {kept.Count} were left");
        return new RemovalResult(removed, kept);
    }

    /// <summary>Looked at for the whole of it, not file by file: a hundred small files can fill a bin as well as a big one.</summary>
    private List<(string, string)> NoRoom(
        List<(DuplicateGroup Group, List<DuplicateCopy> Going)> groups, out HashSet<string> refused)
    {
        refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var said = new List<(string, string)>();

        foreach (var volume in groups.SelectMany(g => g.Going).GroupBy(c => Recycler.VolumeOf(c.Path) ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            string? why;
            try
            {
                why = volume.Key.Length == 0 ? "Windows would not say which drive it is on."
                    : Bin(volume.Key).Refusal(volume.Sum(c => c.Facts.Length));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
            {
                why = "Islet could not check that the Recycle Bin would keep it.";
            }

            if (why is null) continue;
            refused.Add(volume.Key);
            said.AddRange(volume.Select(c => (c.Path, why)));
        }

        return said;
    }

    private void Prepare(DuplicateGroup group, List<DuplicateCopy> going, List<DuplicateCopy> able,
        List<Ready> batch, List<SafeFileHandle> held, List<(string, string)> kept)
    {
        if (going.Count >= group.Copies.Count)
        {
            kept.AddRange(able.Select(c => (c.Path, "Every copy was ticked, and one has to stay.")));
            return;
        }

        SafeFileHandle? keeper = null;
        foreach (var copy in group.Copies.Except(going))
        {
            // Sharing only reading: from here until the batch is done nobody can write to it, rename it or delete it.
            if (Check(copy, group, NativeMethods.ShareRead, out keeper) is null) break;
        }

        if (keeper is null)
        {
            kept.AddRange(able.Select(c => (c.Path, "No other copy could be checked just now, so this one stays.")));
            return;
        }

        held.Add(keeper);

        foreach (var copy in able)
        {
            // Sharing deleting as well, because that is what is about to happen to it.
            if (Refusal(copy) is { } why || (why = Check(copy, group, NativeMethods.ShareRead | NativeMethods.ShareDelete, out var handle)) is not null)
                kept.Add((copy.Path, why));
            else batch.Add(new Ready(copy, handle!));
        }
    }

    /// <summary>What can be said without opening the file.</summary>
    private string? Refusal(DuplicateCopy copy) =>
        !report.Folders.Any(f => Disk.IsWithin(copy.Path, f)) ? "It is not in a folder you picked."
        : isProtected(copy.Path) ? "It belongs to Windows or to a program."
        : NameCheck.Problem(Path.GetFileName(copy.Path)) is not null ? "Its name is one Windows does not allow."
        : null;

    /// <summary>
    /// Opens the file, holds it, and makes sure it is the one that was compared, with the
    /// same contents. Null when it is, and then the handle stays open.
    /// </summary>
    private static string? Check(DuplicateCopy copy, DuplicateGroup group, uint share, out SafeFileHandle? handle)
    {
        handle = null;
        var opened = Disk.OpenToRead(copy.Path, share);
        if (opened.IsInvalid)
        {
            var error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
            opened.Dispose();
            return $"It was left alone: {Disk.Explain(error)}.";
        }

        var why = Compare(opened, copy, group);
        if (why is null) handle = opened;
        else opened.Dispose();
        return why;
    }

    private static string? Compare(SafeFileHandle handle, DuplicateCopy copy, DuplicateGroup group)
    {
        const string Changed = "It has changed since the scan.";

        if (Disk.FactsOf(handle) is not { } now) return "Windows would not say whether it has changed.";
        if (Disk.IsCloudOnly(now.Attributes)) return "It is only in the cloud now.";
        if (now.Links != copy.Facts.Links || now.Links > 1) return "It has another name on this disk, so removing this one would free nothing.";
        if (!DuplicateScan.SameContents(now, copy.Facts) || !DuplicateScan.IsAt(handle, copy.Path, now)) return Changed;

        // The time of the last write can be set back by whoever writes. This one cannot, but
        // it also moves when nothing in the file has, so it only means "read it again".
        // Zero is a disk that does not keep it.
        if (now.Change == copy.Facts.Change && now.Change != 0) return null;
        return DuplicateScan.Hash(handle, CancellationToken.None) is { } hash && hash.AsSpan().SequenceEqual(group.Hash) ? null : Changed;
    }

    private void Go(List<Ready> batch, List<SafeFileHandle> held, List<DuplicateCopy> removed, List<(string, string)> kept, IntPtr owner)
    {
        if (batch.Count > 0)
        {
            var went = Send([.. batch.Select(r => r.Copy.Path)], owner);

            for (var i = 0; i < batch.Count; i++)
            {
                batch[i].Handle.Dispose();
                var copy = batch[i].Copy;

                // Going by what is on the disk, not by what the shell said it did.
                if (Disk.Exists(copy.Path)) kept.Add((copy.Path, "Windows did not move it to the Recycle Bin."));
                else if (went[i] is null) kept.Add((copy.Path, "It is gone, but Windows did not say it reached the Recycle Bin."));
                else removed.Add(copy);
            }
        }

        batch.Clear();
        foreach (var handle in held) handle.Dispose();
        held.Clear();
    }
}
