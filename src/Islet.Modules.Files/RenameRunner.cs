// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Files;

/// <summary>How a rename or an undo went.</summary>
/// <param name="Changed">Files whose name is different now from when it began.</param>
/// <param name="Problem">What went wrong, as a sentence, or null.</param>
/// <param name="ProblemPath">The file it went wrong on, when it was one file.</param>
/// <param name="Unfinished">True when some files are not where they should be and the undo has to be tried again.</param>
/// <param name="LeftAlone">Undo only: files that could not have their old name back, each with why.</param>
internal sealed record RenameResult(
    int Changed, string? Problem = null, string? ProblemPath = null, bool Unfinished = false,
    IReadOnlyList<string>? LeftAlone = null)
{
    internal bool Worked => Problem is null;
}

/// <summary>
/// Changes the names, and puts them back.
///
/// Every step is one Windows call that either happens or does not, and that fails rather
/// than replace a file. If one fails, the steps already done are taken back, so a rename
/// ends with every name changed or none. The undo is a rename in the other direction,
/// through the same code and the same checks.
/// </summary>
internal sealed class RenameRunner(RenameJournal journal, Func<string, string, int>? move = null)
{
    /// <summary>The seam the checks use to make the fourth rename fail.</summary>
    private readonly Func<string, string, int> _move = move ?? Disk.Move;

    /// <summary>
    /// For a file whose new name is still in use by another file in the same rename. Says
    /// what it is, and does not end in .tmp: something might sweep those away.
    /// </summary>
    private const string TemporaryEnding = ".islet-renaming";

    private sealed record Move(string Folder, string Original, string From, string To, string Id);

    /// <summary>Changes every name the plan says is ready. Not for the UI thread.</summary>
    internal RenameResult Run(RenamePlan plan, IProgress<double>? progress = null)
    {
        if (!plan.CanRun) return new RenameResult(0, plan.Problem ?? "There is nothing to rename.");

        // An unfinished rename has files under temporary names, and this record would replace the only list of them.
        if (journal.Read() is { Finished: false, StillRenamed: > 0 })
            return new RenameResult(0, "The last rename was interrupted. Put those names back first.", Unfinished: true);

        var moves = plan.Rows.Where(r => r.State == RowState.Ready)
            .Select(r => new Move(r.Item.Folder, r.OldName, r.OldName, r.NewName, Disk.IdOf(r.Item.Path).ToString()))
            .ToList();

        return Carry(moves, [], progress);
    }

    /// <summary>
    /// Gives every file in the last rename its old name back, wherever that rename got to.
    /// A file that has gone is left out. So is one whose old name has been taken since.
    /// </summary>
    internal RenameResult Undo(IProgress<double>? progress = null)
    {
        if (journal.Read() is not { } state) return new RenameResult(0, "There is no rename to undo.");

        var left = new List<string>();
        var moves = new List<Move>();

        for (var i = 0; i < state.Plan.Files.Count; i++)
        {
            var file = state.Plan.Files[i];
            var now = state.NameNow(i);
            if (string.Equals(now, file.Original, StringComparison.Ordinal)) continue;

            if (Disk.IsFile(Path.Combine(file.Folder, now))) moves.Add(new Move(file.Folder, file.Original, now, file.Original, file.Id));
            else left.Add($"\u201c{now}\u201d is no longer there.");
        }

        var stuck = Unblock(moves, state, left);

        if (moves.Count == 0)
        {
            Settle(stuck);
            return new RenameResult(0, left.Count > 0 ? "None of the files could have its old name back." : "There is no rename to undo.",
                LeftAlone: left);
        }

        return Carry(moves, stuck, progress) with { LeftAlone = left };
    }

    /// <summary>
    /// What is stuck stays on record, so that it can be tried again once the name is free.
    /// It is marked as finished: an interrupted rename stands in the way of the next one,
    /// and this one has gone as far as it can.
    /// </summary>
    private void Settle(List<Move> stuck)
    {
        if (stuck.Count == 0)
        {
            journal.Clear();
            return;
        }

        try
        {
            using var notes = journal.Begin(new JournalPlan(DateTime.UtcNow,
                [.. stuck.Select(m => new JournalFile(m.Folder, m.Original, m.From, m.From, m.Id))], []));
            notes.Finished();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"files: the undo record could not be shortened ({ex.GetType().Name})");
        }
    }

    /// <summary>
    /// Takes out every file whose old name is in use by something that is not itself about
    /// to move, and then every file waiting for one of those, until nothing more comes out.
    /// </summary>
    private static List<Move> Unblock(List<Move> moves, JournalState state, List<string> left)
    {
        var stuck = new List<Move>();

        while (true)
        {
            var leaving = moves.Select(FromPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var blocked = moves.Where(m => !leaving.Contains(ToPath(m)) && Disk.Exists(ToPath(m))).ToList();
            if (blocked.Count == 0) return stuck;

            foreach (var move in blocked)
            {
                moves.Remove(move);

                if (!move.From.EndsWith(TemporaryEnding, StringComparison.Ordinal))
                {
                    stuck.Add(move);
                    left.Add($"\u201c{move.From}\u201d keeps its name, because there is another \u201c{move.Original}\u201d now.");
                    continue;
                }

                // Never leave a file under a name Islet made up. The nearest free one will do.
                var wanted = state.Plan.Files.First(f => f.Folder == move.Folder && f.Original == move.Original).New;
                var free = Candidates(wanted, move.Original)
                    .First(name => !leaving.Contains(Path.Combine(move.Folder, name))
                        && moves.TrueForAll(m => !ToPath(m).Equals(Path.Combine(move.Folder, name), StringComparison.OrdinalIgnoreCase))
                        && !Disk.Exists(Path.Combine(move.Folder, name)));
                moves.Add(move with { To = free });
                left.Add($"\u201c{move.Original}\u201d is called \u201c{free}\u201d, because there is another \u201c{move.Original}\u201d now.");
            }
        }
    }

    private static IEnumerable<string> Candidates(string wanted, string original)
    {
        yield return wanted;
        var (stem, extension) = RenameRules.Split(original);
        for (var i = 2; ; i++) yield return $"{stem} ({i}){extension}";
    }

    private static string FromPath(Move move) => Path.Combine(move.Folder, move.From);

    private static string ToPath(Move move) => Path.Combine(move.Folder, move.To);

    private RenameResult Carry(List<Move> moves, List<Move> stuck, IProgress<double>? progress)
    {
        if (Preflight(moves) is { } early) return early;

        var steps = Steps(moves);
        var kept = journal.Keep();
        var everything = moves.Concat(stuck);
        var record = new JournalPlan(DateTime.UtcNow,
            [.. everything.Select(m => new JournalFile(m.Folder, m.Original, m.To, m.From, m.Id))], steps);

        RenameJournal.Notes notes;
        try
        {
            notes = journal.Begin(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"files: no undo record could be written, so nothing was renamed ({ex.GetType().Name}: {ex.HResult:X8})");
            return new RenameResult(0, "Islet could not write down how to undo this, so it renamed nothing.");
        }

        using (notes)
        {
            var done = new Stack<int>();
            for (var i = 0; i < steps.Count; i++)
            {
                var move = moves[steps[i].File];
                var error = _move(Path.Combine(move.Folder, steps[i].From), Path.Combine(move.Folder, steps[i].To));
                if (error == 0) done.Push(i);

                if (error != 0 || !Noted(() => notes.Did(i)))
                {
                    return TakeBack(moves, steps, done, notes, kept, move,
                        error == 0 ? "the undo record could not be kept up" : Disk.Explain(error));
                }

                if (i % 16 == 0) progress?.Report((double)i / steps.Count);
            }

            Noted(notes.Finished);
        }

        // After an undo there is nothing left to undo, unless something was left out of it.
        if (moves.TrueForAll(m => string.Equals(m.To, m.Original, StringComparison.Ordinal)) && stuck.Count == 0) journal.Clear();

        Log.Write($"files: renamed {moves.Count} files");
        return new RenameResult(moves.Count);
    }

    private static bool Noted(Action note)
    {
        try { note(); return true; }
        catch (IOException) { return false; }
    }

    private RenameResult TakeBack(List<Move> moves, List<JournalStep> steps, Stack<int> done, RenameJournal.Notes notes,
        string? kept, Move failed, string why)
    {
        var stuck = new HashSet<int>();
        while (done.TryPop(out var i))
        {
            var step = steps[i];
            if (stuck.Contains(step.File)) continue;

            var folder = moves[step.File].Folder;
            if (_move(Path.Combine(folder, step.To), Path.Combine(folder, step.From)) == 0) Noted(() => notes.TookBack(i));
            else stuck.Add(step.File);
        }

        notes.Dispose();
        Log.Write($"files: a rename of {moves.Count} files stopped and was taken back, {stuck.Count} could not be");

        // Nothing changed after all, so the rename before this one is the last one again.
        if (stuck.Count == 0) journal.PutBack(kept);

        var said = $"\u201c{failed.From}\u201d could not be renamed: {why}.";
        return stuck.Count == 0
            ? new RenameResult(0, $"{said} Every name has been put back, so nothing has changed.", FromPath(failed))
            : new RenameResult(stuck.Count, $"{said} {(stuck.Count == 1 ? "One file" : $"{stuck.Count} files")} could not be put back yet.",
                FromPath(failed), Unfinished: true);
    }

    /// <summary>The disk may have changed since the names were shown. Everything is looked at again before the first step.</summary>
    private static RenameResult? Preflight(List<Move> moves)
    {
        var leaving = moves.Select(FromPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var move in moves)
        {
            if (!Disk.IsFile(FromPath(move)))
                return new RenameResult(0, $"\u201c{move.From}\u201d is no longer there. Nothing was renamed.", FromPath(move));
            if (!leaving.Contains(ToPath(move)) && Disk.Exists(ToPath(move)))
                return new RenameResult(0, $"There is a \u201c{move.To}\u201d already. Nothing was renamed.", FromPath(move));
        }

        return null;
    }

    /// <summary>
    /// The order. Files that want a name another file still has step aside first, under a
    /// temporary name; then everything whose new name is free; then the first ones again.
    /// Changing only the case of a name is one step: Windows allows it.
    /// </summary>
    private static List<JournalStep> Steps(List<Move> moves)
    {
        var owners = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < moves.Count; i++) owners.TryAdd(FromPath(moves[i]), i);

        var mark = Guid.NewGuid().ToString("N")[..8];
        List<JournalStep> aside = [], direct = [], into = [];

        for (var i = 0; i < moves.Count; i++)
        {
            var move = moves[i];
            if (owners.TryGetValue(ToPath(move), out var owner) && owner != i)
            {
                var temporary = $"{mark}-{i}{TemporaryEnding}";
                aside.Add(new JournalStep(i, move.From, temporary));
                into.Add(new JournalStep(i, temporary, move.To));
            }
            else
            {
                direct.Add(new JournalStep(i, move.From, move.To));
            }
        }

        return [.. aside, .. direct, .. into];
    }
}
