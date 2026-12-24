// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Timers;

/// <summary>
/// Gives every timer that is running or held a place on the Dynamic Island, which shows one
/// at a time and asks it how it stands once a second. Nothing here counts, so a timer costs
/// no more than it did, and nothing at all while there is no island.
///
/// Not the reminders, and not a timer that is over: those have a notice of their own.
/// </summary>
internal sealed class OnIsland(TimerEngine engine)
{
    private readonly Dictionary<Guid, IslandTimerSeat> _seats = [];

    /// <summary>After anything about the timers has changed.</summary>
    internal void Follow()
    {
        foreach (var id in _seats.Keys.Where(id => Find(id) is null).ToList())
        {
            _seats[id].Clear();
            _seats.Remove(id);
        }

        foreach (var timer in engine.Book.Timers.Where(t => !t.IsOver(engine.Clock)))
        {
            var id = timer.Id;
            if (!_seats.TryGetValue(id, out var seat))
                _seats[id] = seat = new IslandTimerSeat(command => Obey(id, command), () => Read(id));

            seat.Publish(Read(id));
        }
    }

    internal void Leave()
    {
        foreach (var seat in _seats.Values) seat.Clear();
        _seats.Clear();
    }

    private Countdown? Find(Guid id) => engine.Book.Timers.Find(t => t.Id == id && !t.IsOver(engine.Clock));

    private IslandTimerState Read(Guid id) => Find(id) is { } timer
        ? new IslandTimerState(IslandTimerPhase.Countdown, timer.Left(engine.Clock), timer.Length, timer.IsHeld, 0) { Name = timer.Title }
        : IslandTimerState.Idle;

    private void Obey(Guid id, IslandTimerCommand command)
    {
        switch (command)
        {
            case IslandTimerCommand.StartOrResume: engine.Resume(id); break;
            case IslandTimerCommand.Pause: engine.Hold(id); break;
            case IslandTimerCommand.Stop: engine.Remove(id); break;
            default: break;
        }
    }
}
