// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.DynamicIsland;

/// <summary>One look at one file: everything the detector is allowed to know about it.</summary>
internal readonly record struct FileSnapshot(string Path, long Length, DateTime WriteTimeUtc);

/// <summary>
/// Decides when a file in the watched folder has finished arriving.
///
/// All of the difficulty in this feature is in the word "finished", and none of it
/// is in the watching. A browser writes <c>something.zip.crdownload</c> and renames
/// it at the end; a large file grows for minutes; a FileSystemWatcher fires several
/// times for one write and drops events entirely when its buffer overruns. Any of
/// those, taken at face value, announces a half-written file — which is the one
/// outcome worth designing against, because a notice that arrives early is worse
/// than one that arrives late, and much worse than one that never arrives.
///
/// So this class is a state machine over snapshots, and the plumbing that produces
/// the snapshots is somebody else's problem (<see cref="DownloadWatcher"/>). That
/// split is the only reason the rules below can be checked without downloading
/// anything.
///
/// A file is announced when all three of these hold:
///
///   1. Its name is not one of the partial-download markers below. This is cheap and
///      catches the common case before anything else runs.
///   2. Its length and last-write time are the same as they were at least one settle
///      period ago. A file that is still growing never passes this.
///   3. It can be opened for reading with no sharing at all. This is the test that
///      actually decides: a browser holds its output file open for the whole
///      download, so while anyone else has a handle, this fails. The caller supplies
///      the predicate, so the rule can be checked without a real file.
///
/// Size settling without (3) is not enough — a stalled download has a size that does
/// not move. (3) without (2) is not enough either: a browser closes and reopens its
/// handle between chunks, and a check landing in that gap would see a file nobody has
/// open and announce it mid-download. Both, and the gap has to be at least a settle
/// period wide, which no chunk boundary is.
///
/// Nothing that was in the folder when watching began is ever announced. Turning the
/// feature on should not replay a year of downloads.
/// </summary>
internal sealed class DownloadDetector
{
    /// <summary>
    /// The extensions browsers and download managers use for a file still being
    /// written. Checked case-insensitively, against the last extension only, so
    /// <c>report.pdf.crdownload</c> is skipped and <c>report.crdownload.pdf</c> —
    /// a real file somebody named oddly — is not.
    ///
    /// Chrome, Edge, Brave and every other Chromium browser use .crdownload.
    /// Firefox uses .part. Internet Explorer and pre-Chromium Edge used .partial.
    /// Opera uses .opdownload. .download is Safari's, which matters for nobody on
    /// Windows but costs one string. The rest are download managers and torrent
    /// clients, which were not tested here and are in the list because leaving a
    /// known marker out can only produce a wrong announcement.
    /// </summary>
    private static readonly HashSet<string> PartialExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".partial", ".opdownload", ".download",
        ".tmp", ".temp", ".!ut", ".bc!", ".aria2", ".dctmp", ".pstmp",
    };

    private readonly TimeSpan _settle;

    /// <summary>What was already in the folder when watching began. Never announced.</summary>
    private readonly HashSet<string> _baseline = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What has been announced, so it is not announced twice.</summary>
    private readonly HashSet<string> _announced = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Candidate> _candidates = new(StringComparer.OrdinalIgnoreCase);

    internal DownloadDetector(TimeSpan settle) => _settle = settle;

    /// <summary>How many files are being watched towards completion right now.</summary>
    internal int Pending => _candidates.Count;

    /// <summary>
    /// Whether anything is worth looking at soon: either a file is part-way through
    /// or a partial-download marker is sitting in the folder. The watcher uses this
    /// to decide between looking every couple of seconds and leaving the folder
    /// alone, which is the difference between a timer that sleeps and one that does
    /// not.
    /// </summary>
    internal bool Busy { get; private set; }

    /// <summary>Everything already in the folder, which is from now on invisible.</summary>
    internal void Seed(IEnumerable<FileSnapshot> existing)
    {
        ArgumentNullException.ThrowIfNull(existing);

        foreach (var file in existing) _baseline.Add(file.Path);
    }

    /// <summary>
    /// One pass over the folder. Returns whatever finished arriving since the last
    /// pass, which is nearly always nothing.
    /// </summary>
    /// <param name="now">Every file in the folder, as it looks this instant.</param>
    /// <param name="utcNow">The clock, handed in so the rules can be checked.</param>
    /// <param name="canOpenExclusively">
    /// Whether the file can be opened with no sharing. Called at most once per file
    /// per pass, and only for files that have already settled, because it is the
    /// expensive part and most files never get that far.
    /// </param>
    internal List<FileSnapshot> Examine(
        IReadOnlyList<FileSnapshot> now,
        DateTime utcNow,
        Func<string, bool> canOpenExclusively)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(canOpenExclusively);

        var finished = new List<FileSnapshot>();
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var busy = false;

        foreach (var file in now)
        {
            present.Add(file.Path);

            if (_baseline.Contains(file.Path)) continue;

            // A partial-download marker is not a candidate, but it does mean the
            // folder is in use: a .crdownload sitting there is a download in flight,
            // and the watcher should keep looking until it turns into something.
            if (IsPartial(file.Path)) { busy = true; continue; }

            if (_announced.Contains(file.Path)) continue;

            if (!_candidates.TryGetValue(file.Path, out var candidate))
            {
                _candidates[file.Path] = new Candidate(file.Length, file.WriteTimeUtc, utcNow);
                busy = true;
                continue;
            }

            if (candidate.Length != file.Length || candidate.WriteTimeUtc != file.WriteTimeUtc)
            {
                // Still moving. The clock restarts from this change, not from when
                // the file was first noticed, or a file that grows for ten minutes
                // would be announced after the first settle period.
                _candidates[file.Path] = new Candidate(file.Length, file.WriteTimeUtc, utcNow);
                busy = true;
                continue;
            }

            if (utcNow - candidate.StillSince < _settle) { busy = true; continue; }

            if (!canOpenExclusively(file.Path))
            {
                // Settled, but somebody still has it open. That is a download whose
                // writer has paused, or an antivirus scanner reading it, and neither
                // is a reason to announce. Nothing re-arms here: when the handle
                // goes, the next pass finds it settled and announces it then.
                busy = true;
                continue;
            }

            _announced.Add(file.Path);
            _candidates.Remove(file.Path);
            finished.Add(file);
        }

        Forget(present);
        Busy = busy;
        return finished;
    }

    /// <summary>
    /// Drops everything about files that are no longer there.
    ///
    /// The announced set has to be forgotten along with the rest. A file that is
    /// deleted and downloaded again is a new arrival and should be said so; keeping
    /// its name for the life of the process would silently swallow the second one.
    /// The cost is bounded by the folder, not by the session.
    /// </summary>
    private void Forget(HashSet<string> present)
    {
        _candidates.Keys.Where(k => !present.Contains(k)).ToList().ForEach(k => _candidates.Remove(k));
        _announced.RemoveWhere(k => !present.Contains(k));
        _baseline.RemoveWhere(k => !present.Contains(k));
    }

    /// <summary>
    /// Whether a name is one a browser gives a file it has not finished writing.
    ///
    /// The leading-dot and leading-tilde cases are here because Firefox and some
    /// office applications write a hidden working file beside the real one, and a
    /// name that starts with a dot has no extension at all as far as
    /// <see cref="Path.GetExtension"/> is concerned.
    /// </summary>
    internal static bool IsPartial(string path)
    {
        var name = Path.GetFileName(path);
        if (name.Length == 0) return true;
        if (name[0] is '.' or '~') return true;

        return PartialExtensions.Contains(Path.GetExtension(name));
    }

    private readonly record struct Candidate(long Length, DateTime WriteTimeUtc, DateTime StillSince);
}
