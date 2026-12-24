// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Automations;

/// <summary>
/// Everything this module is waiting for, on one timer set for whichever comes first. With
/// nothing to wait for there is no timer.
/// </summary>
internal sealed class Agenda(Func<TimeSpan> now, Action<TimeSpan?> ringIn)
{
    private readonly Dictionary<object, (TimeSpan At, Action What)> _waiting = [];

    internal int Count => _waiting.Count;

    /// <summary>Replaces whatever was waiting under the same name.</summary>
    internal void Set(object name, TimeSpan wait, Action what)
    {
        _waiting[name] = (now() + (wait > TimeSpan.Zero ? wait : TimeSpan.Zero), what);
        Arm();
    }

    internal bool Has(object name) => _waiting.ContainsKey(name);

    internal void Drop(object name)
    {
        if (_waiting.Remove(name)) Arm();
    }

    internal void Clear()
    {
        _waiting.Clear();
        Arm();
    }

    internal void Rang()
    {
        var at = now();

        // What is due now, and not what that sets in turn: something that sets itself again for
        // straight away gets its next turn from the timer, and nothing here can go round for ever.
        foreach (var (name, item) in _waiting.Where(w => w.Value.At <= at).OrderBy(w => w.Value.At).ToArray())
        {
            // Dropped, or set again, by one before it.
            if (!_waiting.TryGetValue(name, out var still) || still != item) continue;
            _waiting.Remove(name);
            item.What();
        }

        Arm();
    }

    private void Arm()
    {
        if (_waiting.Count == 0)
        {
            ringIn(null);
            return;
        }

        var wait = _waiting.Values.Min(w => w.At) - now();
        ringIn(wait > TimeSpan.Zero ? wait : TimeSpan.Zero);
    }
}
