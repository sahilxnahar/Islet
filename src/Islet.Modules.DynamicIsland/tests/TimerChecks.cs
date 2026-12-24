// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using static Islet.Modules.DynamicIsland.IslandTimerCommand;
using static Islet.Modules.DynamicIsland.IslandTimerPhase;

namespace Islet.Modules.DynamicIsland.Tests;

/// <summary>
/// Whose timer is on the island, and who is told when a button is pressed. A wrong answer to
/// the second would end somebody's focus block, so the clock is a pretend one and every press
/// is written down.
/// </summary>
internal static partial class Checks
{
    private static TimeSpan _now = TimeSpan.FromHours(3);

    /// <summary>Who was told what, since the last time this was read.</summary>
    private static readonly List<string> Told = [];

    private sealed class Keeper
    {
        private readonly IslandTimerPhase _phase;
        private readonly string? _name;
        private TimeSpan _ends;
        private TimeSpan? _held;

        internal Keeper(IslandTimerPhase phase, string? name = null, bool asked = false)
        {
            (_phase, _name) = (phase, name);
            Seat = new IslandTimerSeat(Obey, asked ? Read : null);
        }

        internal IslandTimerSeat Seat { get; }

        /// <summary>False for one that is slow to do as it is told.</summary>
        internal bool Obeys { get; init; } = true;

        internal bool Runs { get; private set; }

        internal TimeSpan Left => _held ?? _ends - _now;

        internal void Start(double minutes)
        {
            (_ends, _held, Runs) = (_now + TimeSpan.FromMinutes(minutes), null, true);
            Say();
        }

        internal void Hold()
        {
            _held = _ends - _now;
            Say();
        }

        internal void End()
        {
            Runs = false;
            Seat.Clear();
        }

        internal void Say() => Seat.Publish(Read());

        private IslandTimerState Read() => Runs
            ? new IslandTimerState(_phase, Left, TimeSpan.FromMinutes(25), _held is not null, 0) { Name = _name }
            : IslandTimerState.Idle;

        private void Obey(IslandTimerCommand command)
        {
            Told.Add($"{_name ?? _phase.ToString()} {command}");
            if (!Obeys) return;
            if (command == Stop) End();
            else if (command == Pause) Hold();
            else if (command == StartOrResume && _held is { } left) Start(left.TotalMinutes);
            else if (command == StartOrResume && !Runs) Start(25);
        }
    }

    private static string Shown => IslandTimer.State.Label;

    private static string Press(IslandTimerCommand command)
    {
        Told.Clear();
        IslandTimer.Send(command);
        return string.Join(", ", Told);
    }

    private static void Later(double seconds) => _now += TimeSpan.FromSeconds(seconds);

    private static void TimerChecks()
    {
        Section("Whose timer is on the island");
        IslandTimer.Now = static () => _now;

        var changes = 0;
        IslandTimer.Changed += (_, _) => changes++;

        Eq("with nobody there it shows nothing", IslandTimerState.Idle, IslandTimer.State);
        False("and offers nothing", IslandTimer.IsAvailable);
        Eq("and a press goes nowhere", "", Press(StartOrResume));

        // A focus block by itself, which has to be exactly as it was.
        var focus = new Keeper(Focus);
        focus.Seat.SetAvailable(true);
        True("a focus timer makes the offer", IslandTimer.IsAvailable && !IslandTimer.State.IsRunning && IslandTimer.Next is null);
        Eq("and is told when it is taken up", "Focus StartOrResume", Press(StartOrResume));
        True("its block is on the island, with a way to skip", Shown == "Focus" && IslandTimer.State.CanSkip && IslandTimer.Next is null);
        Eq("it can be stopped at once", "Focus Stop", Press(Stop));
        Eq("and started again at once, as it always could", "Focus StartOrResume", Press(StartOrResume));
        changes = 0;
        focus.Say();
        Eq("the same reading twice is drawn once", 0, changes);

        // And with a timer of somebody's own, the panel having been closed in between.
        IslandTimer.ShowFirst();
        var tea = new Keeper(Countdown, "Tea");
        tea.Start(4);
        True("of two the one that ends first is shown", Shown == "Tea" && IslandTimer.Next == "Focus");
        False("which has nothing to skip to", IslandTimer.State.CanSkip);
        Eq("a press straight after it moved in does nothing", "", Press(Stop));
        Later(0.7);
        Eq("Pause goes to the tea and not the focus block", "Tea Pause", Press(Pause));
        True("which stays, to be carried on with", Shown == "Tea" && IslandTimer.State.IsPaused);
        Eq("Carry on goes to the tea and never starts a block", "Tea StartOrResume", Press(StartOrResume));
        Eq("Stop ends the tea", "Tea Stop", Press(Stop));
        True("and the focus block, which went on all the while, is back", Shown == "Focus" && !IslandTimer.State.IsPaused && focus.Runs && IslandTimer.Next is null);
        Eq("a second press on Stop does not end that too", "", Press(Stop));
        Later(0.7);
        Eq("a press that is meant for it does", "Focus Stop", Press(Stop));

        tea.Start(4);
        Later(1);
        Eq("with no block running, Stop ends the tea", "Tea Stop", Press(Stop));
        Eq("and a second press on it does not start a block where the button was", "", Press(StartOrResume));
        False("so nothing is running", focus.Runs);
        Later(1);

        // Held ones.
        focus.Start(25);
        focus.Hold();
        tea.Start(40);
        Eq("one that is running comes before one that is held", "Tea", Shown);
        tea.Hold();
        IslandTimer.ShowFirst();
        Eq("of two that are held, the one with less left", "Focus", Shown);
        Later(3600);
        tea.Say();
        Eq("however long ago each was held", "Focus", Shown);

        // Going round.
        var eggs = new Keeper(Countdown, "Eggs");
        eggs.Start(9);
        Eq("three of them, and it is the one that runs", "Eggs", Shown);
        Eq("the button says what is next", "Focus", IslandTimer.Next);
        IslandTimer.ShowNext();
        True("and shows it", Shown == "Focus" && IslandTimer.Next == "Tea");
        Eq("which can be used at once, having been asked for", "Focus StartOrResume", Press(StartOrResume));
        True("and stays while it is", Shown == "Focus" && !IslandTimer.State.IsPaused);
        IslandTimer.ShowNext();
        IslandTimer.ShowNext();
        Eq("round to where it began", "Eggs", Shown);
        IslandTimer.ShowNext();
        IslandTimer.ShowFirst();
        Eq("the panel closing goes back to the one that ends first", "Eggs", Shown);
        eggs.End();
        Eq("and when that is over, to the next to end", "Focus", Shown);
        Later(1);

        // The offer, while something else is on.
        focus.End();
        tea.Start(3);
        Eq("the offer of a block is still there to be found", "", IslandTimer.Next);
        IslandTimer.ShowNext();
        True("as an offer", !IslandTimer.State.IsRunning && IslandTimer.IsAvailable && IslandTimer.Next == "Tea");
        Eq("and taken up by the one that made it", "Focus StartOrResume", Press(StartOrResume));
        Eq("which then stays until the panel closes", "Focus", Shown);
        IslandTimer.ShowFirst();
        focus.End();
        focus.Seat.SetAvailable(false);
        True("without it the tea is on its own", Shown == "Tea" && IslandTimer.Next is null && !IslandTimer.IsAvailable);
        IslandTimer.ShowNext();
        Eq("and there is nothing to go round", "Tea", Shown);
        tea.End();
        Eq("nothing left, nothing shown", IslandTimerState.Idle, IslandTimer.State);
        Later(1);

        // Read by the island, a moment apart.
        var one = new Keeper(Countdown, "One", asked: true);
        var two = new Keeper(Countdown, "Two", asked: true);
        one.Start(5);
        Later(0.2);
        two.Start(4.999);
        changes = 0;
        var seen = new HashSet<string>();
        for (var i = 0; i < 20; i++)
        {
            Later(1);
            IslandTimer.Refresh();
            seen.Add(Shown);
        }

        Eq("two that end together do not take turns", 1, seen.Count);
        Eq("it is asked how it stands, and drawn once each time", 20, changes);
        Eq("and says so", "4:40", IslandTimer.State.Clock);

        // One is read by another clock, or a little late, so it seems to end sooner and later.
        two.End();
        var wobbly = new IslandTimerSeat(static _ => { });
        seen.Clear();
        for (var i = 0; i < 6; i++)
        {
            one.Say();
            wobbly.Publish(new IslandTimerState(Countdown, one.Left + TimeSpan.FromSeconds(i % 2 == 0 ? 0.1 : -0.1), default, false, 0) { Name = "Wobbly" });
            seen.Add(Shown);
        }

        Eq("nor when one of them wobbles", 1, seen.Count);
        wobbly.Clear();
        two.Start(1);
        Eq("a shorter one still takes over", "Two", Shown);
        Later(1);

        var slow = new Keeper(Countdown, "Slow") { Obeys = false };
        slow.Start(0.5);
        Later(1);
        Eq("one that does not do as it is told", "Slow Stop", Press(Stop));
        Eq("is still the one that is told", "Slow Stop", Press(Stop));
        slow.End();
        one.End();
        two.End();

        Section("What it is called");
        Eq("a countdown by its name", "Tea", new IslandTimerState(Countdown, default, default, false, 0) { Name = "Tea" }.Label);
        Eq("one with none", "Timer", new IslandTimerState(Countdown, default, default, false, 0) { Name = " " }.Label);
        Eq("the others by their own, whatever they are given", "Focus", new IslandTimerState(Focus, default, default, false, 0) { Name = "Tea" }.Label);
        Eq("four days", "99:59:59", new IslandTimerState(Countdown, new TimeSpan(99, 59, 59), default, false, 0).Clock);
    }
}
