// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Files;

internal sealed record DuplicateOptions
{
    internal required IReadOnlyList<string> Folders { get; init; }

    /// <summary>Empty files are all alike and give nothing back, so never less than one byte.</summary>
    internal long SmallestBytes { get; init; } = 1;

    /// <summary>The checks replace this: their test files are in AppData, which is one of the protected places.</summary>
    internal Func<string, bool> IsProtected { get; init; } = ProtectedPlaces.Covers;
}

/// <summary>One file among others exactly like it.</summary>
/// <param name="AlsoAt">Other names of this same file that were found: hard links, not copies.</param>
internal sealed record DuplicateCopy(string Path, FileFacts Facts, IReadOnlyList<string> AlsoAt)
{
    /// <summary>A file with a second name stays on the disk when one of the names goes.</summary>
    internal bool HasOtherNames => Facts.Links > 1;

    /// <summary>
    /// What removing it gives back. A compressed file takes less room than its size; a tiny one is
    /// given a little more, and promising 8 bytes for a file of 4 only looks like a mistake.
    /// </summary>
    internal long Frees => HasOtherNames ? 0 : Math.Min(Facts.Allocated, Facts.Length);
}

internal sealed record DuplicateGroup(long Length, byte[] Hash, IReadOnlyList<DuplicateCopy> Copies)
{
    /// <summary>The most that could come back while one copy stays.</summary>
    internal long CouldFree { get; } = Most(Copies);

    private static long Most(IReadOnlyList<DuplicateCopy> copies)
    {
        // A copy that cannot go is the one that stays, and then all the others can go.
        var total = copies.Sum(c => c.Frees);
        return copies.Any(c => c.HasOtherNames) ? total : total - copies.Min(c => c.Frees);
    }
}

/// <summary>What was passed over, so that "no duplicates" is never said about files nobody looked at.</summary>
internal sealed record DuplicateSkips(int CloudOnly, int Links, int Protected, int Unreadable, int Changed);

internal sealed record DuplicateReport(
    IReadOnlyList<string> Folders, IReadOnlyList<DuplicateGroup> Groups, int FilesSeen, DuplicateSkips Skipped, TimeSpan Took)
{
    internal long CouldFree { get; } = Groups.Sum(g => g.CouldFree);
}

internal enum ScanStage { Listing, Beginnings, Contents }

/// <param name="Fraction">Null while the total is not known.</param>
internal readonly record struct ScanProgress(ScanStage Stage, int Files, long Bytes, long OfBytes, double? Fraction);

internal sealed class DuplicateFolderException(string message) : Exception(message);

/// <summary>
/// Finds files with the same contents, reading as little as it can.
///
/// Files of different sizes cannot be the same, so the list alone rules out most of them.
/// Of those left, the first and last few kilobytes rule out most of the rest. Only what
/// still looks the same is read from end to end, and only that makes a group.
/// </summary>
internal sealed class DuplicateScan(DuplicateOptions options, IProgress<ScanProgress>? progress, CancellationToken cancel)
{
    private const int EndBytes = 16 * 1024;
    private const int BufferBytes = 1024 * 1024;

    private int _seen, _cloud, _links, _protected, _unreadable, _changed;
    private long _lastReport;

    private sealed record Found(string Folder, string Name)
    {
        internal string Path => System.IO.Path.Combine(Folder, Name);
    }

    internal static Task<DuplicateReport> RunAsync(
        DuplicateOptions options, IProgress<ScanProgress>? progress, CancellationToken cancel) =>
        Task.Factory.StartNew(() => new DuplicateScan(options, progress, cancel).Run(),
            cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private DuplicateReport Run()
    {
        var began = Stopwatch.GetTimestamp();
        var folders = RealFolders(options);

        var bySize = new Dictionary<long, List<Found>>();
        foreach (var folder in folders) List(folder, bySize);

        var candidates = bySize.Where(s => s.Value.Count > 1).OrderByDescending(s => s.Key).ToList();
        var groups = Contents(Beginnings(candidates));

        return new DuplicateReport(folders, [.. groups.OrderByDescending(g => g.CouldFree)], _seen,
            new DuplicateSkips(_cloud, _links, _protected, _unreadable, _changed), Stopwatch.GetElapsedTime(began));
    }

    /// <summary>
    /// Where the picked folders really are. One inside another is searched once. Throws
    /// <see cref="DuplicateFolderException"/> for one that must not be searched.
    /// </summary>
    internal static IReadOnlyList<string> RealFolders(DuplicateOptions options)
    {
        var real = new List<string>();
        foreach (var folder in options.Folders)
        {
            var path = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder));
            var info = new DirectoryInfo(path);

            // Named rather than left out: a scan of three folders out of four looks like a scan of four.
            if (!info.Exists) throw new DuplicateFolderException($"\u201c{folder}\u201d is not there any more.");
            if (Disk.IsLink(path, info.Attributes))
                throw new DuplicateFolderException($"\u201c{folder}\u201d is a link to another folder. Pick the folder it leads to.");
            if (Disk.RealFolder(path) is not { } at)
                throw new DuplicateFolderException($"Windows would not say where \u201c{folder}\u201d really is, so it was not searched.");
            if (options.IsProtected(at))
                throw new DuplicateFolderException($"\u201c{folder}\u201d belongs to Windows or to a program, and those need their own copies.");

            real.Add(at);
        }

        return [.. real.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f => !real.Any(other => !other.Equals(f, StringComparison.OrdinalIgnoreCase) && Disk.IsWithin(f, other)))];
    }

    // ---- one: every file, by size ------------------------------------------

    private void List(string root, Dictionary<long, List<Found>> bySize)
    {
        var waiting = new Stack<string>([root]);
        while (waiting.TryPop(out var folder))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                foreach (var (name, length, attributes) in Entries(folder))
                {
                    cancel.ThrowIfCancellationRequested();
                    var path = System.IO.Path.Combine(folder, name);
                    var isFolder = (attributes & FileAttributes.Directory) != 0;

                    // Windows' own small files, such as the one holding a folder's icon.
                    if ((attributes & FileAttributes.System) != 0) { _protected++; continue; }
                    if (Disk.IsLink(path, attributes)) { _links++; continue; }

                    if (isFolder)
                    {
                        if (Disk.IsCloudOnlyFolder(attributes)) _cloud++;
                        else if (options.IsProtected(path)) _protected++;
                        else waiting.Push(path);
                        continue;
                    }

                    _seen++;
                    if (Disk.IsCloudOnly(attributes)) { _cloud++; continue; }
                    if (length < Math.Max(1, options.SmallestBytes)) continue;

                    // Nothing could be done about a copy with such a name: the Recycle Bin would be given another file.
                    if (NameCheck.Problem(name) is not null) { _unreadable++; continue; }

                    if (!bySize.TryGetValue(length, out var same)) bySize[length] = same = [];
                    same.Add(new Found(folder, name));
                    Report(ScanStage.Listing, _seen, 0, 0);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _unreadable++;
            }
        }
    }

    private static FileSystemEnumerable<(string Name, long Length, FileAttributes Attributes)> Entries(string folder) =>
        new(folder, static (ref FileSystemEntry e) => (e.FileName.ToString(), e.Length, e.Attributes),
            new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false });

    // ---- two: the beginning and the end ------------------------------------

    private List<(long Length, List<DuplicateCopy> Copies)> Beginnings(List<KeyValuePair<long, List<Found>>> candidates)
    {
        var alike = new List<(long, List<DuplicateCopy>)>();
        int total = candidates.Sum(c => c.Value.Count), at = 0;
        var buffer = new byte[EndBytes * 2];

        foreach (var (length, files) in candidates)
        {
            var byId = new Dictionary<FileId, (DuplicateCopy Copy, List<string> Names)>();
            var byEnds = new Dictionary<string, List<DuplicateCopy>>(StringComparer.Ordinal);

            foreach (var file in files)
            {
                cancel.ThrowIfCancellationRequested();
                Report(ScanStage.Beginnings, ++at, 0, 0, (double)at / total);

                using var handle = Open(file.Path, length, out var facts);
                if (handle is null) continue;

                // The same file under a second name is one file. Counting it as a copy
                // would offer to free space that would not come back.
                if (facts.Id.IsKnown && byId.TryGetValue(facts.Id, out var known))
                {
                    known.Names.Add(file.Path);
                    continue;
                }

                if (ReadEnds(handle, length, buffer) is not { } ends) { _unreadable++; continue; }

                var names = new List<string>();
                var copy = new DuplicateCopy(file.Path, facts, names);
                if (facts.Id.IsKnown) byId[facts.Id] = (copy, names);

                if (!byEnds.TryGetValue(ends, out var same)) byEnds[ends] = same = [];
                same.Add(copy);
            }

            alike.AddRange(byEnds.Values.Where(s => s.Count > 1).Select(s => (length, s)));
        }

        return alike;
    }

    private static string? ReadEnds(SafeFileHandle handle, long length, byte[] buffer)
    {
        try
        {
            var first = (int)Math.Min(length, buffer.Length);
            if (length <= buffer.Length) return ReadFully(handle, buffer.AsSpan(0, first), 0) ? Print(buffer.AsSpan(0, first)) : null;

            return ReadFully(handle, buffer.AsSpan(0, EndBytes), 0) && ReadFully(handle, buffer.AsSpan(EndBytes, EndBytes), length - EndBytes)
                ? Print(buffer) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Print(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool ReadFully(SafeFileHandle handle, Span<byte> into, long at)
    {
        while (into.Length > 0)
        {
            var read = RandomAccess.Read(handle, into, at);
            if (read == 0) return false;
            into = into[read..];
            at += read;
        }

        return true;
    }

    // ---- three: all of it --------------------------------------------------

    private List<DuplicateGroup> Contents(List<(long Length, List<DuplicateCopy> Copies)> alike)
    {
        var groups = new List<DuplicateGroup>();
        long total = alike.Sum(a => a.Length * a.Copies.Count), done = 0;
        var files = 0;

        foreach (var (length, copies) in alike)
        {
            var byHash = new Dictionary<string, (byte[] Hash, List<DuplicateCopy> Copies)>(StringComparer.Ordinal);
            foreach (var copy in copies)
            {
                var before = done;
                files++;

                using var handle = Open(copy.Path, length, out var facts);
                if (handle is not null)
                {
                    var hash = facts.Id == copy.Facts.Id ? Hash(handle, cancel, read =>
                    {
                        done += read;
                        Report(ScanStage.Contents, files, done, total, total == 0 ? 1 : (double)done / total);
                    }) : null;

                    if (hash is null) _unreadable++;
                    // Written to while it was being read: what was read is not what is there.
                    else if (Disk.FactsOf(handle) is not { } after || !SameContents(facts, after)) _changed++;
                    else
                    {
                        var key = Convert.ToHexString(hash);
                        if (!byHash.TryGetValue(key, out var same)) byHash[key] = same = (hash, []);
                        same.Copies.Add(copy with { Facts = after });
                    }
                }

                done = before + length;
            }

            groups.AddRange(byHash.Values.Where(s => s.Copies.Count > 1)
                .Select(s => new DuplicateGroup(length, s.Hash,
                    [.. s.Copies.OrderBy(c => c.Path, StringComparer.CurrentCultureIgnoreCase)])));
        }

        return groups;
    }

    internal static bool SameContents(FileFacts a, FileFacts b) =>
        a.Id == b.Id && a.Length == b.Length && a.LastWrite == b.LastWrite;

    /// <summary>The whole file, or null when it could not be read to its end.</summary>
    internal static byte[]? Hash(SafeFileHandle handle, CancellationToken cancel, Action<int>? read = null)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferBytes);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long at = 0;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                var got = RandomAccess.Read(handle, buffer, at);
                if (got == 0) return hash.GetHashAndReset();
                hash.AppendData(buffer, 0, got);
                at += got;
                read?.Invoke(got);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Opens a file and looks at it again before a byte of it is read: still here and not
    /// somewhere a link leads, still the size it was, and still on this computer.
    /// </summary>
    private SafeFileHandle? Open(string path, long length, out FileFacts facts)
    {
        facts = default;
        var handle = Disk.OpenToRead(path);

        if (handle.IsInvalid) _unreadable++;
        else if (Disk.FactsOf(handle) is not { } now) _unreadable++;
        else if (Disk.IsCloudOnly(now.Attributes)) _cloud++;
        else if (now.Length != length) _changed++;
        else if (!IsAt(handle, path, now)) _links++;
        else
        {
            facts = now;
            return handle;
        }

        handle.Dispose();
        return null;
    }

    /// <summary>
    /// Whether the open file is really at this path, so that a folder swapped for a link
    /// since it was listed is noticed. Windows may answer with any name of a file that has several.
    /// </summary>
    internal static bool IsAt(SafeFileHandle handle, string path, FileFacts facts) =>
        facts.Links > 1 || string.Equals(Disk.RealPathOf(handle), path, StringComparison.OrdinalIgnoreCase);

    /// <summary>Ten times a second is more often than anybody reads it.</summary>
    private void Report(ScanStage stage, int files, long bytes, long of, double? fraction = null)
    {
        if (progress is null || Stopwatch.GetElapsedTime(_lastReport).TotalMilliseconds < 100) return;
        _lastReport = Stopwatch.GetTimestamp();
        progress.Report(new ScanProgress(stage, files, bytes, of, fraction));
    }
}
