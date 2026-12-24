// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Automations;

/// <summary>
/// Notices a rule that keeps going off. Two things can cause that: something a rule does sets
/// off the same rule, by itself or through another, or something outside will not stay still.
///
/// The first is held back before it begins. For a few seconds after a step, whatever could have
/// come from that step counts as coming from it, and a rule is never run by something it had a
/// hand in. The second, and any loop slower than that, meets one of three limits and is stopped
/// until somebody starts it again.
/// </summary>
internal sealed class LoopGuard(Func<TimeSpan> now, Func<TimeSpan> idle)
{
    /// <summary>How long after a step something can be its doing. A slow program takes about this long to open a window.</summary>
    internal static readonly TimeSpan Echo = TimeSpan.FromSeconds(5);

    internal const int MostInAMinute = 10, MostInAnHour = 60, MostAlone = 6;

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1), Hour = TimeSpan.FromHours(1);

    private readonly List<(TimeSpan Until, IReadOnlySet<Guid> Rules)> _echoes = [];
    private readonly Dictionary<Guid, List<TimeSpan>> _runs = [];

    /// <summary>A rule has just done something, set off in turn by these rules.</summary>
    internal void Did(IReadOnlySet<Guid> chain)
    {
        _echoes.RemoveAll(e => e.Until <= now());
        _echoes.Add((now() + Echo, chain));
    }

    /// <summary>The rules that may have had a hand in what is happening now.</summary>
    internal HashSet<Guid> Causes() => [.. _echoes.Where(e => e.Until > now()).SelectMany(e => e.Rules)];

    /// <summary>Counts a run that is about to begin. Not null when it is one too many, and why.</summary>
    internal string? Count(Guid rule)
    {
        var at = now();
        if (!_runs.TryGetValue(rule, out var runs)) _runs[rule] = runs = [];
        runs.RemoveAll(r => at - r >= Hour);

        if (runs.Count(r => at - r < Minute) >= MostInAMinute) return $"it went off more than {MostInAMinute} times in a minute";
        if (runs.Count >= MostInAnHour) return $"it went off more than {MostInAnHour} times in an hour";

        // Nobody has touched the PC since the first of these, so nobody is doing this.
        if (runs.Count >= MostAlone && idle() >= at - runs[^MostAlone])
            return $"it went off more than {MostAlone} times in an hour with nobody at the PC";

        runs.Add(at);
        return null;
    }

    /// <summary>It was started again by hand, or written anew.</summary>
    internal void Forget(Guid rule) => _runs.Remove(rule);
}
