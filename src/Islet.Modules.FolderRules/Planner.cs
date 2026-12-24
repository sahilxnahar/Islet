// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.FolderRules;

/// <summary>One thing that would be done.</summary>
/// <param name="To">The whole new path. Empty for the Recycle Bin.</param>
/// <param name="Id">Which file it was when this was planned. Another one with its name is not touched.</param>
internal sealed record PlannedStep(Found File, FileId Id, string To);

/// <summary>What a rule would do now.</summary>
internal sealed class Plan
{
    internal List<PlannedStep> Steps { get; } = [];

    /// <summary>Files that fit and cannot be dealt with, with the reason in words.</summary>
    internal List<(Found File, string Why)> Cannot { get; } = [];

    /// <summary>Files that fit and are left alone for now, or for good.</summary>
    internal Dictionary<Left, int> LeftAlone { get; } = [];

    /// <summary>Why nothing at all can be done, or null.</summary>
    internal string? Refused { get; set; }

    /// <summary>Files that fit, and that a rule further up takes first.</summary>
    internal int TakenByOthers { get; set; }

    internal void Leave(Left why) => LeftAlone[why] = LeftAlone.GetValueOrDefault(why) + 1;

    /// <summary>Worth another look before long: somebody has it open, or it has only just arrived.</summary>
    internal bool IsWaiting => LeftAlone.ContainsKey(Left.Arriving) || LeftAlone.ContainsKey(Left.InUse) || LeftAlone.ContainsKey(Left.Changed);
}

/// <summary>Works out what a rule would do. It changes nothing, so that the page can show it at any time.</summary>
internal sealed class Planner(Places places, Func<DateTime> now)
{
    /// <summary>
    /// How long nothing may have happened to a file. A browser that has finished lets go of the
    /// file, and one that has not may let go of it for a moment.
    /// </summary>
    internal static readonly TimeSpan Settled = TimeSpan.FromSeconds(45);

    /// <summary>Its folder and the one it moves to, both as they really are.</summary>
    internal string? Check(FolderRule rule, out string real, out string realTo)
    {
        realTo = "";
        if (places.Refusal(rule.Folder, out real) is { } refused) return refused;
        if (rule.Do != Deed.Move) return null;
        if (places.RefusalToMoveTo(rule.To, real, out realTo) is { } notThere) return Tr($"The files cannot be moved to {rule.To}. {notThere}");
        return Disk.Same(real, realTo) && rule.Sub == SubFolder.None ? Tr("The files are in that folder already.") : null;
    }

    /// <summary>
    /// The rule that would bring a file back to where this one took it from, if there is one. Two
    /// such rules would hand it to each other for ever, so one of them has to stay off.
    /// </summary>
    internal FolderRule? GoesRound(FolderRule rule, IReadOnlyList<FolderRule> on)
    {
        var all = on.Where(r => r.Id != rule.Id).Append(rule).Where(static r => r.Do == Deed.Move).Select(r => (Rule: r, Refused: Check(r, out var from, out var to), From: from, To: to))
            .Where(static r => r.Refused is null).ToList();
        if (all.Find(r => r.Rule.Id == rule.Id) is not { Rule: not null } first) return null;

        // Along every rule that picks up where another has put down, until this one's folder comes round again.
        var seen = new HashSet<Guid>();
        var next = new Queue<(Guid Rule, FolderRule Through)>();
        foreach (var r in all.Where(r => Feeds(first, r))) next.Enqueue((r.Rule.Id, r.Rule));
        while (next.TryDequeue(out var at))
        {
            if (at.Rule == rule.Id) return at.Through;
            if (!seen.Add(at.Rule)) continue;
            var here = all.Find(r => r.Rule.Id == at.Rule);
            foreach (var r in all.Where(r => Feeds(here, r))) next.Enqueue((r.Rule.Id, here.Rule));
        }

        return null;

        static bool Feeds((FolderRule Rule, string? Refused, string From, string To) a, (FolderRule Rule, string? Refused, string From, string To) b) =>
            a.Rule.Sub == SubFolder.None ? Disk.Same(a.To, b.From) : Disk.IsWithin(b.From, a.To) && !Disk.Same(b.From, a.To);
    }

    /// <param name="before">The rules further up that are switched on. A file goes to the first one it fits.</param>
    /// <param name="all">Every rule there is, for the folders they move to.</param>
    /// <param name="handled">Whether a rule has dealt with this very file before.</param>
    internal Plan Make(FolderRule rule, IReadOnlyList<FolderRule> before, IReadOnlyList<FolderRule> all, Func<Guid, FileId, bool> handled, CancellationToken stop)
    {
        var plan = new Plan { Refused = rule.Missing() };
        if (plan.Refused is not null) return plan;
        plan.Refused = Check(rule, out var real, out var realTo);
        if (plan.Refused is not null) return plan;

        var time = now();
        var skip = all.Append(rule).Where(static r => r.Do == Deed.Move && r.To.Length > 0).Select(r => Check(r, out _, out var to) is null ? to : "").Where(static t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var first = before.Where(r => r.Id != rule.Id && r.Missing() is null).Select(r => (Rule: r, Refused: Check(r, out var from, out _), From: from)).Where(static r => r.Refused is null).ToList();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in Finder.Look(rule, real, skip, places, stop).OrderBy(static f => f.Path, StringComparer.CurrentCultureIgnoreCase))
        {
            stop.ThrowIfCancellationRequested();
            if (!Finder.Fits(rule, file, time)) continue;
            if (Finder.Untouchable(file) is { } why)
            {
                plan.Leave(why);
                continue;
            }

            var id = Disk.IdOf(file.Path);
            if (handled(rule.Id, id))
            {
                plan.Leave(Left.Handled);
                continue;
            }

            if (first.Exists(r => Covers(r.Rule, r.From, file) && Finder.Fits(r.Rule, file, time) && !handled(r.Rule.Id, id)))
            {
                plan.TakenByOthers++;
                continue;
            }

            if (Settle(file, time, out var facts) is { } busy)
            {
                plan.Leave(busy);
                continue;
            }

            Add(plan, rule, file, facts.Id, realTo, taken);
        }

        return plan;
    }

    private static bool Covers(FolderRule rule, string from, Found file) =>
        Path.GetDirectoryName(file.Path) is { } folder && (Disk.Same(folder, from) || (rule.Below && Disk.IsWithin(folder, from)));

    /// <summary>Opens it for a moment with nobody else allowed in, which is the only way to know that nobody is.</summary>
    private static Left? Settle(Found file, DateTime now, out Disk.Facts facts)
    {
        facts = default;
        using var handle = Disk.Take(file.Path, file.Attributes, out var error);
        if (handle.IsInvalid) return Disk.IsBusy(error) ? Left.InUse : error is NativeMethods.FileNotFound or NativeMethods.PathNotFound ? Left.Gone : Left.NotAllowed;
        if (Disk.FactsOf(handle) is not { Id.IsKnown: true } found) return Left.NotAllowed;
        facts = found;
        return IsSettled(found, now) ? null : Left.Arriving;
    }

    internal static bool IsSettled(Disk.Facts facts, DateTime now) =>
        now - facts.Changed >= Settled && now - facts.Written >= Settled && now - facts.Made >= Settled;

    private static void Add(Plan plan, FolderRule rule, Found file, FileId id, string realTo, HashSet<string> taken)
    {
        if (rule.Do == Deed.Recycle)
        {
            plan.Steps.Add(new PlannedStep(file, id, ""));
            return;
        }

        var here = Path.GetDirectoryName(file.Path)!;
        var (folder, name) = rule.Do == Deed.Move
            ? (Below(realTo, rule.Sub, file), file.Name)
            : (here, Naming.Fill(rule.Pattern, file.Name, file.Date.ToLocalTime()));

        // It is where it should be, or called what it should be.
        if (Disk.Same(folder, here) && name.Equals(file.Name, StringComparison.Ordinal)) return;

        var problem = Naming.NameProblem(name);
        var to = Path.Combine(folder, name);
        for (var number = 2; problem is null && IsTaken(to); number++)
        {
            to = Path.Combine(folder, Naming.Numbered(name, number));
            if (number > 9999) problem = Tr("There are too many files with that name already.");
        }

        problem ??= Naming.PathProblem(to);
        if (problem is not null)
        {
            plan.Cannot.Add((file, problem));
            return;
        }

        taken.Add(to);
        plan.Steps.Add(new PlannedStep(file, id, to));

        // Its own name with other capitals is not somebody else's.
        bool IsTaken(string path) => taken.Contains(path) || (Disk.Exists(path) && !Disk.Same(path, file.Path));
    }

    private static string Below(string to, SubFolder sub, Found file) => sub switch
    {
        SubFolder.Month => Path.Combine(to, file.Date.ToLocalTime().ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)),
        SubFolder.Type => Path.Combine(to, Groups.FolderFor(file.Name)),
        _ => to,
    };
}
