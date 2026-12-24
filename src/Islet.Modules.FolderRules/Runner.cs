// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.FolderRules;

/// <summary>Why a file cannot be put back.</summary>
internal enum NoUndo
{
    /// <summary>It is not where the rule put it any more.</summary>
    Gone,

    /// <summary>Something else is there now by that name.</summary>
    Replaced,

    /// <summary>Its old folder is not there.</summary>
    NoFolder,

    /// <summary>Something else has its old name.</summary>
    NameTaken,

    InUse,
    NotAllowed,
}

/// <summary>
/// Does what a plan says, one file at a time, and undoes it.
///
/// Every file is opened first with nobody else allowed in, looked at once more through that same
/// opening, and given its new name through it. So the file that is moved is the one that was
/// looked at, and it is not in use. Nothing here can replace a file or delete one.
/// </summary>
internal sealed class Runner(History history, IRecycler recycler, Func<DateTime> now)
{
    /// <summary>For the checks, which change something or end everything in the middle of a run.</summary>
    internal Action<int>? BeforeEach { get; init; }

    /// <summary>What was done, or null when nothing was, because it could not be written down first.</summary>
    internal Run? Do(FolderRule rule, IReadOnlyList<PlannedStep> steps, bool asked, CancellationToken stop)
    {
        if (steps.Count == 0) return null;
        var entries = steps.Select(static s => new Entry { From = s.File.Path, To = s.To, File = s.Id.ToString() }).ToList();
        var made = new List<string>();
        var run = new Run { Rule = rule.Id, Utc = now(), Did = rule.Do, Asked = asked };
        if (!history.Put(run with { Files = [.. entries] })) return null;

        if (rule.Do == Deed.Recycle) Recycle(rule, steps, entries, stop);
        else
        {
            for (var i = 0; i < steps.Count; i++)
            {
                if (stop.IsCancellationRequested) break;
                BeforeEach?.Invoke(i);
                if (Rename(steps[i], made, to =>
                    {
                        // Another number than was written down. The new one first, and then the file.
                        entries[i] = entries[i] with { To = to };
                        return history.Put(run with { Files = [.. entries], Made = [.. made] });
                    }) is not { } to)
                {
                    entries[i] = entries[i] with { State = EntryState.NotDone };
                    continue;
                }

                entries[i] = entries[i] with { To = to, State = EntryState.Done };
                history.Handled(rule.Id, entries[i].File);
            }
        }

        run = run with { Made = made, Files = [.. entries.Select(static e => e.State == EntryState.Planned ? e with { State = EntryState.NotDone } : e)] };
        history.Put(run);
        return run;
    }

    /// <summary>The very file that was planned, unchanged, and nobody else's at the moment. Null when it is not.</summary>
    private SafeFileHandle? Take(PlannedStep step)
    {
        var handle = Disk.Take(step.File.Path, step.File.Attributes, out _);
        if (!handle.IsInvalid && Disk.FactsOf(handle) is { } facts && facts.Id == step.Id && facts.Id.IsKnown && facts.Length == step.File.Length &&
            facts.Written == step.File.Written && Planner.IsSettled(facts, now()) && Finder.Untouchable(step.File with { Attributes = facts.Attributes }) is null)
        {
            return handle;
        }

        handle.Dispose();
        return null;
    }

    private string? Rename(PlannedStep step, List<string> made, Func<string, bool> writeDown)
    {
        using var handle = Take(step);
        if (handle is null) return null;

        var folder = Path.GetDirectoryName(step.To)!;
        if (!Prepare(folder, made)) return null;

        var name = Path.GetFileName(step.To);
        for (var number = 1; number <= 99; number++)
        {
            var to = Path.Combine(folder, Naming.Numbered(name, number));
            if (number > 1 && (Disk.Exists(to) || !writeDown(to))) continue;
            var error = Disk.Rename(handle, to);
            if (error == 0) return to;
            if (error is NativeMethods.FileExists or NativeMethods.AlreadyExists) continue;
            Log.Write($"folder rules: Windows would not move a file ({error})");
            return null;
        }

        return null;
    }

    /// <summary>Makes the folder if it has to be, and makes sure that it is where its name says and not behind a link.</summary>
    private static bool Prepare(string folder, List<string> made)
    {
        try
        {
            var missing = new Stack<string>();
            for (var at = folder; at is not null && !Disk.Exists(at); at = Path.GetDirectoryName(at)) missing.Push(at);
            foreach (var one in missing)
            {
                Directory.CreateDirectory(Disk.Exact(one));
                made.Add(one);
            }

            return Disk.IsFolder(folder) && Disk.RealFolder(folder) is { } real && Disk.Same(real, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"folder rules: a folder could not be made ({ex.GetType().Name})");
            return false;
        }
    }

    // ---- the Recycle Bin ----

    private void Recycle(FolderRule rule, IReadOnlyList<PlannedStep> steps, List<Entry> entries, CancellationToken stop)
    {
        var going = new List<int>();
        for (var i = 0; i < steps.Count && !stop.IsCancellationRequested; i++)
        {
            BeforeEach?.Invoke(i);
            using var handle = Take(steps[i]);
            if (handle is not null) going.Add(i);
        }

        if (going.Count == 0 || recycler.Refusal(steps[going[0]].File.Path, going.Sum(i => steps[i].File.Length)) is not null) return;

        var went = recycler.Send([.. going.Select(i => steps[i].File.Path)]);
        for (var n = 0; n < going.Count; n++)
        {
            var i = going[n];
            if (went[n] is not { } place) continue;
            entries[i] = entries[i] with { To = place, State = EntryState.Done };

            // Taken out of the bin by hand, it was wanted after all.
            history.Handled(rule.Id, entries[i].File);
        }
    }

    // ---- undo ----

    /// <summary>Why a file cannot be put back, or null when it can. Changes nothing.</summary>
    internal static NoUndo? CanPutBack(Entry entry)
    {
        if (entry.To.Length == 0 || !Disk.Exists(entry.To)) return NoUndo.Gone;
        if (Disk.IdOf(entry.To).ToString() != entry.File) return NoUndo.Replaced;
        var folder = Path.GetDirectoryName(entry.From)!;
        if (Disk.RealFolder(folder) is not { } real || !Disk.Same(real, folder)) return NoUndo.NoFolder;
        return Disk.Exists(entry.From) && !Disk.Same(entry.From, entry.To) ? NoUndo.NameTaken : null;
    }

    /// <summary>Puts back what can be put back, the last one first. The run as it is then, and what could not be with the reason.</summary>
    internal (Run Run, IReadOnlyList<(Entry File, NoUndo Why)> Not) Undo(Run run)
    {
        var entries = run.Files.ToList();
        var not = new List<(Entry, NoUndo)>();

        // Before anything moves, so that the rule does not take the same files straight away again.
        foreach (var entry in entries.Where(static e => e.State == EntryState.Done)) history.Handled(run.Rule, entry.File);
        if (!history.Save()) return (run, [.. entries.Where(static e => e.State == EntryState.Done).Select(static e => (e, NoUndo.NotAllowed))]);

        for (var i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].State != EntryState.Done) continue;
            if (PutBack(entries[i]) is { } why) not.Add((entries[i], why));
            else entries[i] = entries[i] with { State = EntryState.Undone };
        }

        // The deepest first. Windows does not remove a folder that has anything in it.
        foreach (var folder in run.Made.OrderByDescending(static f => f.Length))
        {
            try { if (Disk.IsFolder(folder) && !Directory.EnumerateFileSystemEntries(Disk.Exact(folder)).Any()) Directory.Delete(Disk.Exact(folder), recursive: false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        run = run with { Files = entries };
        history.Put(run);
        return (run, not);
    }

    private NoUndo? PutBack(Entry entry)
    {
        if (CanPutBack(entry) is { } why) return why;

        using (var handle = Disk.Take(entry.To, Disk.AttributesOf(entry.To), out var error))
        {
            if (handle.IsInvalid) return Disk.IsBusy(error) ? NoUndo.InUse : NoUndo.NotAllowed;
            if (Disk.IdOf(handle).ToString() != entry.File) return NoUndo.Replaced;
            error = Disk.Rename(handle, entry.From);
            if (error != 0) return error is NativeMethods.FileExists or NativeMethods.AlreadyExists ? NoUndo.NameTaken : NoUndo.NotAllowed;
        }

        recycler.PutBack(entry.To);
        return null;
    }
}
