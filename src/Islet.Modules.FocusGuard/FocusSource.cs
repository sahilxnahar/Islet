// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Modules.DynamicIsland;

namespace Islet.Modules.FocusGuard;

/// <summary>Whether a Pomodoro block is on. A seam: the checks have a pretend one.</summary>
internal interface IFocusSource : IDisposable
{
    Focus Now { get; }

    TimeSpan Left { get; }

    event Action? Changed;
}

/// <summary>
/// By what the Dynamic Island is told to show, which is how a Pomodoro says it anyway, once a second.
///
/// The Island has room for one timer. While it shows another, a block that goes on behind it
/// cannot be seen, and counts as held: that way nothing is put away on a guess, and what was
/// allowed stays allowed when it comes back.
/// </summary>
internal sealed class IslandFocus : IFocusSource
{
    internal IslandFocus() => IslandTimer.Changed += Tell;

    public event Action? Changed;

    public Focus Now => Read(IslandTimer.State);

    public TimeSpan Left => IslandTimer.State.Remaining;

    internal static Focus Read(IslandTimerState state) => state switch
    {
        { Phase: IslandTimerPhase.Focus, IsPaused: false } => Focus.Running,
        { Phase: IslandTimerPhase.Focus } => Focus.Held,
        { Phase: IslandTimerPhase.Countdown } => Focus.Hidden,
        _ => Focus.None,
    };

    private void Tell(object? sender, IslandTimerState state) => Changed?.Invoke();

    public void Dispose() => IslandTimer.Changed -= Tell;
}
