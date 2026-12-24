// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using Islet.Core;

namespace Islet.Modules.FolderRules;

/// <summary>How a rule last went, since Islet was started.</summary>
/// <param name="Refused">Why it can do nothing at all, or null.</param>
/// <param name="Asking">How many files it wants to touch and may not without asking.</param>
internal sealed record Lately(DateTime Utc, string? Refused, int Asking, int Done, int NotDone);

/// <summary>
/// Keeps the folders tidy: hears that something has changed, waits until it has settled, has the
/// plan made and carried out.
///
/// Watching costs nothing until Windows says something. There is one timer, and it is only set
/// while a file is settling or a rule about age is on. With no rule on there is neither.
/// </summary>
internal sealed class Keeper : IDisposable
{
    /// <summary>A little more than a file needs to settle, so that one look is usually enough.</summary>
    internal static readonly TimeSpan AfterChange = Planner.Settled + TimeSpan.FromSeconds(5);

    /// <summary>Rules count in days, so this is soon enough for a file that has just become old.</summary>
    internal static readonly TimeSpan ForAge = TimeSpan.FromHours(3);

    /// <summary>For a file that somebody has open. After the last of these it waits for the next change.</summary>
    internal static readonly TimeSpan[] Again = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)];

    private readonly RuleStore _store;
    private readonly History _history;
    private readonly IPace _pace;
    private readonly Planner _planner;
    private readonly Runner _runner;

    /// <summary>One look at a time. Two would find each other's files in use.</summary>
    private readonly Lock _turn = new();

    private readonly Dictionary<(string Folder, bool Below), IDisposable> _watched = [];

    /// <summary>Which rules each of those is for, so that a change costs nothing to hear about.</summary>
    private Dictionary<(string Folder, bool Below), List<Guid>> _concerns = [];

    private readonly Dictionary<Guid, DateTime> _next = [];
    private readonly Dictionary<Guid, int> _tries = [];
    private readonly Dictionary<Guid, Lately> _lately = [];

    /// <summary>Those that ran at the last <see cref="Refresh"/>. One that was not among them is looked at soon.</summary>
    private HashSet<Guid> _known = [];

    private DateTime? _age;
    private CancellationTokenSource? _stop;
    private bool _looking;
    private TimeSpan _took;

    internal Keeper(RuleStore store, History history, Places places, IRecycler recycler, IPace pace, Runner? runner = null)
    {
        (_store, _history, _pace) = (store, history, pace);
        _planner = new Planner(places, () => pace.UtcNow);
        _runner = runner ?? new Runner(history, recycler, () => pace.UtcNow);
        Recycler = recycler;
    }

    internal IRecycler Recycler { get; }

    internal bool IsOn => _stop is not null;

    /// <summary>For the checks and for the page: what costs anything at the moment.</summary>
    internal int Watching => _watched.Count;

    internal Lately? LatelyOf(Guid rule) => _lately.GetValueOrDefault(rule);

    /// <summary>Anything the page shows may be different.</summary>
    internal event Action? Changed;

    /// <summary>Files were tidied without anybody asking for it just now.</summary>
    internal event Action<FolderRule, Run>? Tidied;

    /// <summary>A rule wants to touch more files than it may.</summary>
    internal event Action<FolderRule, int>? Asks;

    internal void Start()
    {
        if (_stop is not null) return;
        _stop = new CancellationTokenSource();
        Refresh();
    }

    public void Dispose()
    {
        // The file being moved is finished, and the next one is not begun.
        _stop?.Cancel();
        _stop = null;
        foreach (var watcher in _watched.Values) watcher.Dispose();
        _watched.Clear();
        _next.Clear();
        _tries.Clear();
        _known = [];
        _concerns = [];
        _age = null;
        _pace.Arm(null, Due);
    }

    /// <summary>The rules are different, or a folder may be back. New ones are looked at soon.</summary>
    internal void Refresh()
    {
        if (_stop is null) return;
        var active = Runnable();
        var wanted = active.Select(a => (a.Real, a.Rule.Below)).ToHashSet();
        foreach (var gone in _watched.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _watched[gone].Dispose();
            _watched.Remove(gone);
        }

        foreach (var (folder, below) in wanted.Where(k => !_watched.ContainsKey(k)).ToList())
        {
            // A download says so many times a second. Once is passed on, until that has been heard.
            var said = 0;
            if (_pace.Watch(folder, below, () =>
                {
                    if (Interlocked.Exchange(ref said, 1) != 0) return;
                    _pace.Here(() =>
                    {
                        Volatile.Write(ref said, 0);
                        OnFolder((folder, below));
                    });
                }) is not { } watcher) continue;
            _watched[(folder, below)] = watcher;
        }

        _concerns = active.GroupBy(static a => (a.Real, a.Rule.Below)).ToDictionary(static g => g.Key, static g => g.Select(static a => a.Rule.Id).ToList());
        foreach (var (rule, _) in active.Where(a => !_known.Contains(a.Rule.Id))) Soon(rule.Id);
        _known = [.. active.Select(static a => a.Rule.Id)];
        foreach (var id in _next.Keys.Where(id => !active.Exists(a => a.Rule.Id == id)).ToList()) _next.Remove(id);
        _age = active.Exists(static a => a.Rule.Days > 0) ? _age ?? _pace.UtcNow + ForAge : null;
        Arm();
    }

    /// <summary>Those that are on, were switched on here and can run. Why the others cannot is kept for the page.</summary>
    private List<(FolderRule Rule, string Real)> Runnable()
    {
        var can = new List<(FolderRule Rule, string Real)>();
        foreach (var rule in _store.Active())
        {
            var why = rule.Missing() ?? _planner.Check(rule, out var real, out _) ?? GoesRound(rule, [.. can.Select(static c => c.Rule)]);
            if (why is null)
            {
                _planner.Check(rule, out real, out _);
                can.Add((rule, real));
                if (_lately.GetValueOrDefault(rule.Id) is { Refused: not null }) _lately.Remove(rule.Id);
            }
            else
            {
                _lately[rule.Id] = new Lately(_pace.UtcNow, why, 0, 0, 0);
            }
        }

        return can;
    }

    private string? GoesRound(FolderRule rule, IReadOnlyList<FolderRule> on) => _planner.GoesRound(rule, on) is { } other
        ? Tr($"“{Wording.NameOf(other)}” would bring the files back, and the two would pass them to each other for ever. Switch that one off first, or choose another folder.")
        : null;

    private void OnFolder((string Folder, bool Below) where)
    {
        if (_stop is null || !_concerns.TryGetValue(where, out var rules)) return;
        var before = rules.ConvertAll(id => _next.GetValueOrDefault(id));
        foreach (var rule in rules) Soon(rule);
        if (!rules.ConvertAll(id => _next.GetValueOrDefault(id)).SequenceEqual(before)) Arm();
    }

    /// <summary>
    /// A film that takes an hour to arrive says so a thousand times. The first time counts, and a
    /// folder that takes long to look through is looked at less often.
    /// </summary>
    private void Soon(Guid rule)
    {
        var wait = AfterChange > _took * 20 ? AfterChange : _took * 20;
        if (!_next.TryGetValue(rule, out var at) || at > _pace.UtcNow + wait) _next[rule] = _pace.UtcNow + wait;
        _tries.Remove(rule);
    }

    private void Arm()
    {
        DateTime? first = _next.Count > 0 ? _next.Values.Min() : null;
        if (_age is { } age && (first is null || age < first)) first = age;
        _pace.Arm(_looking || first is not { } at ? null : at - _pace.UtcNow, Due);
    }

    private void Due()
    {
        if (_stop is null || _looking) return;
        var now = _pace.UtcNow;
        var due = _next.Where(n => n.Value <= now).Select(static n => n.Key).ToHashSet();
        foreach (var id in due) _next.Remove(id);
        if (_age <= now)
        {
            _age = now + ForAge;
            due.UnionWith(_store.Active().Where(static r => r.Days > 0).Select(static r => r.Id));
        }

        Look(due);
    }

    /// <summary>Every rule that is on, now, because somebody asked. What is too much still waits to be asked about.</summary>
    internal void LookNow()
    {
        if (_stop is null) return;
        Refresh();
        Look(_store.Active().Select(static r => r.Id).ToHashSet());
    }

    private void Look(HashSet<Guid> ids)
    {
        if (_stop is not { } running || _looking) return;
        var active = Runnable().ConvertAll(static r => r.Rule);
        var due = active.Where(r => ids.Contains(r.Id)).ToList();
        if (due.Count == 0)
        {
            Arm();
            return;
        }

        var (all, limit, stop) = (_store.Rules.ToList(), _store.Limit, running.Token);
        var results = new List<(FolderRule Rule, Lately How, Run? Run, bool Again)>();
        _looking = true;
        _pace.Away(
            () =>
            {
                lock (_turn)
                {
                    var began = Stopwatch.GetTimestamp();
                    foreach (var rule in due)
                    {
                        stop.ThrowIfCancellationRequested();
                        results.Add(One(rule, active, all, limit, stop));
                    }

                    _took = Stopwatch.GetElapsedTime(began);
                }
            },
            () =>
            {
                _looking = false;
                if (_stop != running) return;
                foreach (var (rule, how, run, again) in results) Heard(rule, how, run, again);
                Arm();
                Changed?.Invoke();
            });
    }

    private (FolderRule Rule, Lately How, Run? Run, bool Again) One(FolderRule rule, List<FolderRule> active, List<FolderRule> all, int limit, CancellationToken stop)
    {
        var now = _pace.UtcNow;
        var plan = _planner.Make(rule, [.. active.TakeWhile(r => r.Id != rule.Id)], all, _history.IsHandled, stop);
        if (plan.Refused is not null) return (rule, new Lately(now, plan.Refused, 0, 0, 0), null, false);
        if (plan.Steps.Count == 0) return (rule, new Lately(now, null, 0, 0, 0), null, plan.IsWaiting);

        // Ten at a time, every minute, would be a great many as well.
        var already = _history.Runs.Where(r => r.Rule == rule.Id && !r.Asked && now - r.Utc < TimeSpan.FromHours(1) && r.Utc <= now).Sum(static r => r.Files.Count);
        if (plan.Steps.Count + already > limit) return (rule, new Lately(now, null, plan.Steps.Count, 0, 0), null, false);
        if (NoRoom(rule, plan) is { } full) return (rule, new Lately(now, full, 0, 0, 0), null, false);

        var run = _runner.Do(rule, plan.Steps, asked: false, stop);
        return (rule, HowWent(run, plan), run, plan.IsWaiting || run?.Done < plan.Steps.Count);
    }

    private string? NoRoom(FolderRule rule, Plan plan) =>
        rule.Do == Deed.Recycle && plan.Steps.Count > 0 ? Recycler.Refusal(plan.Steps[0].File.Path, plan.Steps.Sum(static s => s.File.Length)) : null;

    private Lately HowWent(Run? run, Plan plan) => run is null
        ? new Lately(_pace.UtcNow, Tr("Nothing was done, because Islet could not write down first what it was going to do."), 0, 0, 0)
        : new Lately(_pace.UtcNow, null, 0, run.Done, plan.Steps.Count - run.Done);

    private void Heard(FolderRule rule, Lately how, Run? run, bool again)
    {
        var asked = _lately.GetValueOrDefault(rule.Id) is { Asking: > 0 };

        // Nothing to do is no news. What was done before stays on the page.
        if (how is { Refused: null, Asking: 0, Done: 0, NotDone: 0 } && _lately.GetValueOrDefault(rule.Id) is { Refused: null, Asking: 0 }) { }
        else _lately[rule.Id] = how;

        if (again && !_next.ContainsKey(rule.Id))
        {
            var tries = _tries.GetValueOrDefault(rule.Id);
            if (tries < Again.Length)
            {
                _next[rule.Id] = _pace.UtcNow + Again[tries];
                _tries[rule.Id] = tries + 1;
            }
        }
        else if (!again)
        {
            _tries.Remove(rule.Id);
        }

        if (run is { Done: > 0 }) Tidied?.Invoke(rule, run);
        if (how.Asking > 0 && !asked) Asks?.Invoke(rule, how.Asking);
    }

    // ---- for the page ----

    /// <summary>The rules that are on and further up. One that is new will be the last.</summary>
    private List<FolderRule> Before(FolderRule rule) => [.. _store.Active().Where(a => _store.Rules.TakeWhile(r => r.Id != rule.Id).Any(r => r.Id == a.Id))];

    /// <summary>What a rule would do now, whether it is on or not. Changes nothing.</summary>
    internal void Preview(FolderRule rule, Action<Plan> done, CancellationToken stop)
    {
        rule = rule.Tidied();
        var all = _store.Rules.Where(r => r.Id != rule.Id).Append(rule).ToList();
        var (active, before) = (_store.Active(), Before(rule));
        Plan? plan = null;
        _pace.Away(
            () =>
            {
                lock (_turn)
                {
                    // A rule that says something else now than when it dealt with a file begins again.
                    var same = _store.Find(rule.Id)?.Substance == rule.Substance;
                    var made = _planner.Make(rule, before, all, (id, file) => (id != rule.Id || same) && _history.IsHandled(id, file), stop);
                    made.Refused ??= GoesRound(rule, active) ?? NoRoom(rule, made);
                    plan = made;
                }
            },
            () =>
            {
                // Whoever waits for an answer gets one, also when something nobody thought of went wrong.
                if (!stop.IsCancellationRequested) done(plan ?? new Plan { Refused = WentWrong() });
            });
    }

    /// <summary>
    /// Somebody has seen this plan and said yes. Only what was in it is done, and only where it is
    /// still so: a file that has come since waits for the next time.
    /// </summary>
    internal void Do(FolderRule rule, Plan seen, Action<Lately> done)
    {
        if (_stop is not { } running) return;
        var (before, all, stop) = (Before(rule), _store.Rules.ToList(), running.Token);
        Lately? how = null;
        _pace.Away(
            () =>
            {
                lock (_turn)
                {
                    var plan = _planner.Make(rule, before, all, _history.IsHandled, stop);
                    var agreed = seen.Steps.ToDictionary(static s => s.File.Path, StringComparer.OrdinalIgnoreCase);
                    var steps = plan.Steps.Where(s => agreed.TryGetValue(s.File.Path, out var then) && then.Id == s.Id && then.To == s.To).ToList();
                    how = plan.Refused is not null ? new Lately(_pace.UtcNow, plan.Refused, 0, 0, 0)
                        : steps.Count == 0 ? new Lately(_pace.UtcNow, null, 0, 0, seen.Steps.Count)
                        : _runner.Do(rule, steps, asked: true, stop) is var run && run is null ? HowWent(null, plan)
                        : new Lately(_pace.UtcNow, null, 0, run.Done, seen.Steps.Count - run.Done);
                }
            },
            () =>
            {
                how ??= new Lately(_pace.UtcNow, WentWrong(), 0, 0, 0);
                _lately[rule.Id] = how;
                done(how);
                Changed?.Invoke();
            });
    }

    private static string WentWrong() => Tr("Something went wrong, so this was stopped. Whatever was done is under “What was done”.");

    /// <summary>Works while the rules are off as well.</summary>
    internal void Undo(Run run, Action<Run, IReadOnlyList<(Entry File, NoUndo Why)>> done)
    {
        (Run Run, IReadOnlyList<(Entry File, NoUndo Why)> Not)? result = null;
        _pace.Away(
            () => { lock (_turn) result = _runner.Undo(run); },
            () =>
            {
                if (result is not var (after, not))
                {
                    Changed?.Invoke();
                    return;
                }

                Log.Write($"folder rules: undone, {after.Files.Count(static f => f.State == EntryState.Undone)} of {after.Files.Count}");
                done(after, not);
                Changed?.Invoke();
            });
    }

    /// <summary>What an undo would come to now, for each run. Asked for when the page is looked at.</summary>
    internal void LookAtRuns(IReadOnlyList<Run> runs, Action<Dictionary<Guid, List<(Entry File, NoUndo? Why)>>> done)
    {
        var found = new Dictionary<Guid, List<(Entry File, NoUndo? Why)>>();
        _pace.Away(
            () =>
            {
                foreach (var run in runs) found[run.Id] = [.. run.Files.Where(static f => f.State == EntryState.Done).Select(static f => (f, Runner.CanPutBack(f)))];
            },
            () => done(found));
    }

    internal void Forget(Guid rule) => _lately.Remove(rule);
}
