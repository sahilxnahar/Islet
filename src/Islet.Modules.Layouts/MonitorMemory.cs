// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Layouts;

internal enum MemoryAction
{
    Nothing,

    /// <summary>Record where the windows are, then call <see cref="MonitorMemory.Captured"/>.</summary>
    Record,

    /// <summary>Put this arrangement back, then call <see cref="MonitorMemory.PutBackDone"/>.</summary>
    PutBack,
}

internal readonly record struct MemoryStep(MemoryAction Action, SavedLayout? Layout = null);

/// <summary>
/// Remembers where windows were on each set of monitors, and says when to put them back.
///
/// The difficulty is that being told is always too late. By the time Windows announces
/// that a monitor has gone, it has already pushed that monitor's windows onto another,
/// so the arrangement worth keeping has to have been recorded beforehand; and anything
/// recorded between the monitor going and the dust settling is the mess, which must not
/// be filed over the good one. So it records a little after windows are moved, stops at
/// the first sign of a display change, and does not start again until the change has
/// gone quiet and the windows have been put back.
///
/// Told the time on every call and holding no timer, so that the checks can run an
/// evening of docking in no time at all.
/// </summary>
internal sealed class MonitorMemory(List<SavedLayout> sets, Func<IReadOnlyList<SavedScreen>> screens)
{
    /// <summary>
    /// How long the displays must have been quiet. Windows sends several changes in a
    /// row for one plug, with half-arranged monitors in between, and moves windows
    /// itself while it does.
    /// </summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long after the first window is moved they are recorded. Further moves do not
    /// put it off, so somebody who never stops still gets recorded.
    /// </summary>
    internal static readonly TimeSpan RecordAfter = TimeSpan.FromSeconds(5);

    private string _set = "";
    private IReadOnlyList<string> _monitors = [];
    private DateTime? _recordDue;
    private DateTime? _settleDue;
    private bool _changing;
    private bool _locked;

    /// <summary>When <see cref="Tick"/> next has something to do. Null: no timer needed.</summary>
    internal DateTime? NextDue => _locked ? null : _settleDue ?? _recordDue;

    internal bool IsChanging => _changing;

    internal void Start(DateTime now)
    {
        Settled(screens());
        _recordDue = now + RecordAfter;
    }

    /// <summary>A window was moved, opened, minimised or brought forward.</summary>
    internal void WindowsMoved(DateTime now)
    {
        if (_changing || _locked) return;
        _recordDue ??= now + RecordAfter;
    }

    /// <summary>Windows says the displays changed. Called for every one of a burst.</summary>
    internal void DisplaysChanged(DateTime now)
    {
        _changing = true;
        _recordDue = null;
        _settleDue = now + Settle;
    }

    /// <summary>
    /// Locked, screens switch off and go away, and some programs' windows are hidden.
    /// Nothing seen then is worth recording, and nothing need be put back until
    /// somebody returns to look at it.
    /// </summary>
    internal void Locked()
    {
        _locked = true;
        _recordDue = null;
    }

    internal void Unlocked(DateTime now)
    {
        _locked = false;
        if (_changing) _settleDue = now + Settle;
        else WindowsMoved(now);
    }

    internal MemoryStep Tick(DateTime now)
    {
        if (_locked) return default;

        if (_settleDue <= now)
        {
            _settleDue = null;
            var attached = screens();

            if (attached.Count == 0)
            {
                // Every screen is off. Not a set of monitors; another change will come,
                // and looking again costs nothing if one does not.
                _settleDue = now + Settle;
                return default;
            }

            var before = _monitors;
            Settled(attached);

            if (Remembered(before) is { } layout) return new MemoryStep(MemoryAction.PutBack, layout);

            PutBackDone(now);
            return default;
        }

        if (_recordDue <= now)
        {
            _recordDue = null;

            // The announcement can come after the change. Check rather than trust.
            if (KeyOf(screens()) != _set)
            {
                DisplaysChanged(now);
                return default;
            }

            return new MemoryStep(MemoryAction.Record);
        }

        return default;
    }

    /// <summary>
    /// Files an arrangement, unless the displays changed while it was being read. A
    /// change says "throw it away": it may be half of one set and half of another.
    /// </summary>
    internal void Captured(SavedLayout layout, DateTime now)
    {
        if (_changing) return;

        if (KeyOf(layout.Screens) != _set || KeyOf(screens()) != _set)
        {
            DisplaysChanged(now);
            return;
        }

        if (layout.Windows.Count == 0) return;

        sets.RemoveAll(s => s.Name == _set);
        sets.Insert(0, layout with { Name = _set });
        if (sets.Count > LayoutStore.MostMonitorSets) sets.RemoveAt(sets.Count - 1);
    }

    /// <summary>Windows are where they belong; carry on recording. Ignored if the displays changed again meanwhile.</summary>
    internal void PutBackDone(DateTime now)
    {
        if (_settleDue is not null) return;
        _changing = false;
        WindowsMoved(now);
    }

    // ------------------------------------------------------------------

    private void Settled(IReadOnlyList<SavedScreen> attached)
    {
        _set = KeyOf(attached);
        _monitors = MonitorsIn(attached);
    }

    /// <summary>
    /// The arrangement for the set there is now. The same monitors at another resolution
    /// will do when the monitors themselves have just changed, and not when only the
    /// resolution has: that is somebody using Settings, or a game, and rearranging
    /// their windows for it is not what was asked for.
    /// </summary>
    private SavedLayout? Remembered(IReadOnlyList<string> before) =>
        sets.Find(s => s.Name == _set) ??
        (before.SequenceEqual(_monitors, StringComparer.Ordinal)
            ? null
            : sets.Find(s => MonitorsIn(s.Screens).SequenceEqual(_monitors, StringComparer.Ordinal)));

    private static IReadOnlyList<string> MonitorsIn(IReadOnlyList<SavedScreen> attached) =>
        [.. attached.Select(s => s.Id.ToUpperInvariant()).Order(StringComparer.Ordinal)];

    /// <summary>Which monitors, where they are, how big and at what scale. Not the work area: a task bar is not a monitor.</summary>
    internal static string KeyOf(IReadOnlyList<SavedScreen> attached) =>
        string.Join('|', attached
            .Select(s => string.Create(CultureInfo.InvariantCulture,
                $"{s.Id.ToUpperInvariant()}@{s.Bounds.Left},{s.Bounds.Top},{s.Bounds.Width}x{s.Bounds.Height}*{s.Scale:0.00}"))
            .Order(StringComparer.Ordinal));
}
