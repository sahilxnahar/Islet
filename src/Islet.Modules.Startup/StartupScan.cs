// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;

namespace Islet.Modules.Startup;

/// <summary>An entry with everything that could be measured about it.</summary>
/// <param name="Launch">How long Windows took to start it at the latest sign-in. Null when Windows did not record it.</param>
/// <param name="Earlier">The same figure for sign-ins before that, oldest first.</param>
/// <param name="AlsoAt">Another entry that starts the same program. The running figures are the same ones twice.</param>
internal sealed record MeasuredEntry(
    StartupEntry Entry, RunningCost? Running, LaunchRecord? Launch, IReadOnlyList<LaunchRecord> Earlier,
    StartupEntry? AlsoAt);

/// <param name="Queue">Every command Windows timed at the latest sign-in, in the order it started them.</param>
/// <param name="LogWasRead">False when Windows' log could not be opened, so an absent time means nothing.</param>
internal sealed record StartupReport(
    DateTime TakenUtc, DateTime? SignedInUtc, IReadOnlyList<MeasuredEntry> Entries,
    IReadOnlyList<LaunchRecord> Queue, bool LogWasRead, IReadOnlyList<string> Problems, TimeSpan Took);

internal static class StartupScan
{
    /// <summary>
    /// Read everything on a thread of its own, which ends when the answer is ready.
    ///
    /// Not the thread pool: the shortcut and task readers are old COM objects that want
    /// a single-threaded apartment, and handed a pool thread they make a hidden one that
    /// lives as long as Islet does.
    /// </summary>
    internal static Task<StartupReport> RunAsync(CancellationToken cancel)
    {
        var done = new TaskCompletionSource<StartupReport>(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                done.TrySetResult(Run(cancel));
            }
            catch (OperationCanceledException)
            {
                done.TrySetCanceled(CancellationToken.None);
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Islet startup scan",
            Priority = ThreadPriority.BelowNormal,
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static StartupReport Run(CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        var reader = new StartupReader();
        var entries = reader.Read(cancel);

        var (session, signedIn) = ProcessTable.SignIn();
        var events = LaunchLog.Read(StartupReader.UserSid);
        cancel.ThrowIfCancellationRequested();

        return Assemble(entries, ProcessTable.Read(), session, signedIn,
            events is null ? null : LaunchLog.Pair(events), reader.Problems, DateTime.UtcNow, clock.Elapsed);
    }

    /// <summary>Putting the readings together. Nothing here asks Windows anything.</summary>
    internal static StartupReport Assemble(
        IReadOnlyList<StartupEntry> entries, IReadOnlyList<ProcessRow> processes, int session, DateTime? signedIn,
        IReadOnlyList<LaunchRecord>? launches, IReadOnlyList<string> problems, DateTime now, TimeSpan took)
    {
        // The log goes back days. Without a sign-in time there is no telling which
        // record is this session's, so none is claimed to be.
        var known = launches ?? [];
        var queue = signedIn is { } since ? known.Where(l => l.BeganUtc >= since.AddSeconds(-5)).ToList() : [];

        var measured = new List<MeasuredEntry>(entries.Count);
        foreach (var entry in entries)
        {
            var mine = LaunchLog.For(entry, entries, known);
            var latest = mine.FindLast(queue.Contains);

            measured.Add(new MeasuredEntry(
                entry,
                StartupCost.Of(entry, processes, session, latest),
                latest,
                mine.Where(l => !queue.Contains(l)).ToList(),
                entries.FirstOrDefault(other => other.Id != entry.Id && SameProgram(entry, other))));
        }

        return new StartupReport(now, signedIn, measured, queue, launches is not null, problems, took);
    }

    private static bool SameProgram(StartupEntry a, StartupEntry b) =>
        a.Parsed is { IsHosted: false, Program.Length: > 0 } one
        && b.Parsed is { IsHosted: false } two
        && !a.IsPartOfWindows && !b.IsPartOfWindows
        && a.IsOn && b.IsOn
        && one.Program.Equals(two.Program, StringComparison.OrdinalIgnoreCase);
}
