// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Automations;

/// <summary>
/// Runs the rules: hears what happened, decides whether a rule may run, and takes its steps one
/// after another.
///
/// Everything is on the thread that made it. With no rule switched on it listens to nothing,
/// waits for nothing and holds no timer.
/// </summary>
internal sealed class Engine : IDisposable
{
    /// <summary>What came of a rule lately. Gone when Islet closes; what is kept is in <see cref="RunLog"/>.</summary>
    /// <param name="Said">What the commands had to say. Shown on the page and never written down.</param>
    internal sealed record Lately(DateTime Utc, string What, bool Failed, string Said = "");

    private sealed class Run(Rule rule, Event? cause, IntPtr window, HashSet<Guid> chain, bool byHand)
    {
        internal Rule Rule { get; } = rule;

        internal Event? Cause { get; } = cause;

        /// <summary>The window to act on, when it was known from the start.</summary>
        internal IntPtr Window { get; } = window;

        /// <summary>This rule and the ones that set it off.</summary>
        internal HashSet<Guid> Chain { get; } = chain;

        internal bool ByHand { get; } = byHand;

        internal int Next { get; set; }

        /// <summary>The steps that had nothing to do.</summary>
        internal List<string> Notes { get; } = [];

        internal List<string> Said { get; } = [];
    }

    private readonly IPc _pc;
    private readonly OtherModules? _others;
    private readonly IOpener _opener;
    private readonly Action<string> _notice;
    private readonly RuleStore _store;
    private readonly RunLog _log;
    private readonly Agenda _agenda;
    private readonly Watcher _watcher;
    private readonly LoopGuard _guard;
    private readonly Dictionary<Guid, Run> _running = [];
    private readonly Dictionary<Guid, Lately> _lately = [];
    private bool _disposed;

    internal Engine(IPc pc, OtherModules? others, IOpener opener, Action<string> notice, RuleStore store, RunLog log)
    {
        _pc = pc;
        _others = others;
        _opener = opener;
        _notice = notice;
        _store = store;
        _log = log;
        _agenda = new Agenda(() => _pc.Elapsed, _pc.RingIn);
        _guard = new LoopGuard(() => _pc.Elapsed, () => _pc.Idle);
        _watcher = new Watcher(_pc, _agenda, OnEvent);
        _watcher.Missed += OnMissed;
        _pc.Rang += _agenda.Rang;
        Refresh();
    }

    /// <summary>A rule began, ended or was stopped.</summary>
    internal event Action? Changed;

    internal Source Listening => _watcher.Listening;

    /// <summary>How many things it is waiting for, all of them on one timer.</summary>
    internal int Waiting => _agenda.Count;

    internal bool IsRunning(Guid rule) => _running.ContainsKey(rule);

    internal Lately? LatelyOf(Guid rule) => _lately.GetValueOrDefault(rule);

    /// <summary>Whether something may set this rule off.</summary>
    private bool IsArmed(Rule rule) => rule.On && _store.IsAllowed(rule) && _log.Of(rule.Id) is not { Stopped.Length: > 0 };

    /// <summary>The rules were changed. Listens for exactly what they need now.</summary>
    internal void Refresh()
    {
        // One that was edited, deleted or switched off does not finish what it was doing. One
        // that was started by hand while it was off does.
        foreach (var run in _running.Values.ToArray())
        {
            var now = _store.Find(run.Rule.Id);
            if (now is null || !ReferenceEquals(now.Do, run.Rule.Do) || (!run.ByHand && !IsArmed(now)))
                Finish(run, "Stopped part of the way through, because the rule was changed.", failed: false);
        }

        _watcher.Watch([.. _store.Rules.Where(IsArmed)]);
    }

    // ---- being set off ----

    /// <summary>Called once, when Islet has started and every module with it.</summary>
    internal void IsletStarted() => OnEvent(new Event(Happening.IsletStarts, []));

    private void OnEvent(Event what)
    {
        foreach (var rule in _store.Rules.Where(r => IsArmed(r) && (what.Rule == Guid.Empty ? what.Is(r.When) : what.Rule == r.Id)).ToArray())
        {
            // One before it may have changed this.
            if (_store.Find(rule.Id) is { } still && IsArmed(still)) Consider(still, what);
        }
    }

    private void Consider(Rule rule, Event what)
    {
        // Its own steps are the likeliest reason.
        if (_running.ContainsKey(rule.Id)) return;

        HashSet<Guid> chain = [];
        if (rule.When.CanBeCausedByARule)
        {
            chain = _guard.Causes();
            if (chain.Contains(rule.Id)) return;
        }

        if (NotNow(rule.If) is { } reason)
        {
            Remember(rule.Id, new Lately(_pc.UtcNow, $"It was set off, and did nothing because {reason}.", Failed: false));
            return;
        }

        if (_guard.Count(rule.Id) is { } tooOften)
        {
            Stop(rule, tooOften);
            return;
        }

        chain.Add(rule.Id);
        Begin(new Run(rule, what, what.Window, chain, byHand: false));
    }

    /// <summary>Which condition is not met, to follow "because", or null when all of them are.</summary>
    internal string? NotNow(Conditions also)
    {
        if (also.Power != PowerIs.Either)
        {
            var source = _pc.Power.Source;

            // A PC that cannot say is one without a battery.
            if (also.Power == PowerIs.OnBattery && source != PowerSource.Battery) return "the PC was plugged in";
            if (also.Power == PowerIs.PluggedIn && source == PowerSource.Battery) return "the PC was on battery";
        }

        var now = TimeZoneInfo.ConvertTimeFromUtc(_pc.UtcNow, _pc.Zone);
        if (also is { From: { } from, To: { } to } && !IsBetween(TimeOnly.FromDateTime(now), from, to))
            return $"it was not between {Wording.Time(from)} and {Wording.Time(to)}";
        if (also.Days.Count > 0 && !also.Days.Contains(now.DayOfWeek)) return "it was not one of its days";
        if (also.App.Length > 0 && !_pc.IsRunning(also.App)) return $"{Wording.App(also.App, also.AppName)} was not running";
        return null;
    }

    /// <summary>From the first and up to the second. The same time twice is the whole day.</summary>
    internal static bool IsBetween(TimeOnly time, TimeOnly from, TimeOnly to) => from == to || time.IsBetween(from, to);

    private void OnMissed(Guid rule, DateTime due) => Remember(rule, new Lately(
        _pc.UtcNow, $"Missed {Wording.Ago(due, _pc.UtcNow, _pc.Zone)}: the PC was asleep, or its clock was changed. It is not done late.", Failed: false));

    private void Stop(Rule rule, string reason)
    {
        Log.Write("automations: a rule kept going off and was stopped");
        _log.Put(rule.Id, (_log.Of(rule.Id) ?? new LastRun()) with { Stopped = reason });
        _lately.Remove(rule.Id);
        Refresh();
        Changed?.Invoke();
    }

    /// <summary>Somebody read why it was stopped and wants it back.</summary>
    internal void StartAgain(Guid rule)
    {
        _guard.Forget(rule);
        if (_log.Of(rule) is { Stopped.Length: > 0 } run) _log.Put(rule, run with { Stopped = "" });
        Refresh();
        Changed?.Invoke();
    }

    // ---- by hand ----

    /// <summary>Does what the rule does, whether or not it is switched on and whatever its conditions say.</summary>
    /// <param name="window">The window to act on, when whoever asked knows. Otherwise the one beneath Islet's own.</param>
    /// <returns>Why it failed, or what its commands had to say, when that is known at once.</returns>
    internal string? RunByHand(Rule rule, IntPtr? window)
    {
        if (_running.ContainsKey(rule.Id)) return "It is running already.";
        if (!_store.IsAllowed(rule)) return "This rule came from somewhere else. Allow it on its page first.";

        // The app it is about, and not whatever else happens to be in front.
        var acts = IsAboutAWindow(rule)
            ? _pc.OpenApps().FirstOrDefault(a => a.Key == rule.When.Key).Window
            : window ?? _pc.WindowInFront(beneathIslet: true);

        Begin(new Run(rule, null, acts, [rule.Id], byHand: true));

        // Over already when nothing in it had to be waited for.
        if (_running.ContainsKey(rule.Id) || LatelyOf(rule.Id) is not { } lately) return null;
        return lately.Failed ? lately.What : lately.Said.Length > 0 ? lately.Said : null;
    }

    // ---- the steps ----

    /// <summary>
    /// What is in the way of this rule, or null. All of it is looked at before the first step,
    /// so that a rule with a piece missing does nothing at all and never half of what it says.
    /// </summary>
    internal string? Problem(Rule rule)
    {
        foreach (var step in rule.Do.Where(s => s.Do == StepKind.Command))
        {
            var problem = _others is null ? "The other modules cannot be reached." : _others.Find(step).Problem;
            if (problem is not null) return problem;
        }

        return null;
    }

    private void Begin(Run run)
    {
        _running[run.Rule.Id] = run;
        if (Problem(run.Rule) is { } problem)
        {
            Finish(run, "Did nothing. " + problem, failed: true);
            return;
        }

        // And the paths, which can take a while when one is on a drive that has gone to sleep.
        CheckPaths(run, [.. run.Rule.Do.Where(s => s.Do == StepKind.Open).Select(s => s.Path).Distinct()], 0);
        if (_running.ContainsKey(run.Rule.Id)) Changed?.Invoke();
    }

    private void CheckPaths(Run run, string[] paths, int at)
    {
        if (at == paths.Length)
        {
            NextStep(run);
            return;
        }

        _opener.Look(paths[at], problem =>
        {
            if (!IsGoingOn(run)) return;
            if (problem is null) CheckPaths(run, paths, at + 1);
            else Finish(run, $"Did nothing. {Wording.FileName(paths[at])} cannot be opened. {problem}", failed: true);
        });
    }

    private bool IsGoingOn(Run run) => !_disposed && _running.TryGetValue(run.Rule.Id, out var now) && now == run;

    private void NextStep(Run run)
    {
        if (run.Next == run.Rule.Do.Count)
        {
            Finish(run, run.Notes.Count == 0 ? "Done." : "Done. " + string.Join(" ", run.Notes), failed: false);
            return;
        }

        var step = run.Rule.Do[run.Next];
        if (step.Wait == 0) Take(run, step);
        else _agenda.Set(run, TimeSpan.FromSeconds(step.Wait), () => Take(run, step));
    }

    private void Take(Run run, Step step)
    {
        if (!IsGoingOn(run)) return;

        switch (step.Do)
        {
            case StepKind.Notice:
                _notice(step.Text);
                Taken(run, null);
                break;

            case StepKind.Open:
                // Counted from now as well: the window can be there before Windows says it opened.
                _guard.Did(run.Chain);
                _opener.Open(step.Path, problem =>
                {
                    if (IsGoingOn(run)) Taken(run, problem is null ? null : $"{Wording.FileName(step.Path)} was not opened. {problem}");
                });
                break;

            default:
                Taken(run, RunCommand(run, step));
                break;
        }
    }

    /// <summary>Why it was not done, or null.</summary>
    private string? RunCommand(Run run, Step step)
    {
        // Looked for again now. What it would do can have changed since the rule began.
        var (command, problem, already) = _others!.Find(step);
        if (already is not null) run.Notes.Add(already);
        if (command is null) return problem;

        _guard.Did(run.Chain);
        try
        {
            var said = command.Run(new ModuleCommandContext(WindowFor(run), _others.OpenPage));
            if (!string.IsNullOrWhiteSpace(said)) run.Said.Add(said.Trim());
            return null;
        }
        catch (Exception ex)
        {
            // Any module, any mistake. The message can have anything in it, so only its kind is kept.
            Log.Write($"automations: a command went wrong, {step.Command} ({ex.GetType().Name})");
            return $"“{step.Title}” went wrong.";
        }
    }

    /// <summary>
    /// For a rule about an app, that app's window and never another. For any other rule, the one
    /// somebody is working in when the step is taken, so that "open this, then move the window"
    /// moves what was opened.
    /// </summary>
    private IntPtr WindowFor(Run run)
    {
        if (IsAboutAWindow(run.Rule))
            return run.Window != IntPtr.Zero && _pc.Belongs(run.Window, run.Rule.When.Key) ? run.Window : IntPtr.Zero;

        // By hand from Islet's page or the palette, which was in front when it was pressed.
        if (run.ByHand && run.Next == 0) return run.Window;
        return _pc.WindowInFront(beneathIslet: run.ByHand);
    }

    /// <summary>An app that has just closed has no window to do anything to.</summary>
    private static bool IsAboutAWindow(Rule rule) => rule.When.On is Happening.AppStarts or Happening.AppInFront;

    private void Taken(Run run, string? problem)
    {
        // Its effects can begin only when it is over.
        _guard.Did(run.Chain);

        // Something it did can have led to the rule being switched off.
        if (!IsGoingOn(run)) return;

        run.Next++;
        if (problem is null) NextStep(run);
        else Finish(run, run.Rule.Do.Count == 1 ? problem : $"Stopped at step {run.Next} of {run.Rule.Do.Count}. {problem}", failed: true);
    }

    private void Finish(Run run, string what, bool failed)
    {
        _running.Remove(run.Rule.Id);
        _agenda.Drop(run);

        var how = run.ByHand ? "Tried by hand. " : "";
        _log.Put(run.Rule.Id, (_log.Of(run.Rule.Id) ?? new LastRun()) with { Utc = _pc.UtcNow, What = how + what, Failed = failed });
        Remember(run.Rule.Id, new Lately(_pc.UtcNow, how + what, failed, string.Join(" ", run.Said)));
    }

    private void Remember(Guid rule, Lately lately)
    {
        _lately[rule] = lately;
        Changed?.Invoke();
    }

    /// <summary>The rule is gone, and so is what was known about it.</summary>
    internal void Forget(Guid rule)
    {
        Refresh();
        _guard.Forget(rule);
        _lately.Remove(rule);
        _log.Forget(rule);
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var run in _running.Values.ToArray()) Finish(run, "Stopped part of the way through, because this was switched off.", failed: false);
        _disposed = true;

        _watcher.Stop();
        _agenda.Clear();
        _pc.Rang -= _agenda.Rang;
        _pc.Dispose();
    }
}
