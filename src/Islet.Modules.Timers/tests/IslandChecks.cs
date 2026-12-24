// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;
using Islet.Modules.DynamicIsland;
using Islet.Modules.Pomodoro;

namespace Islet.Modules.Timers.Tests;

/// <summary>The timers on the island, beside the real Pomodoro module. No island is opened.</summary>
internal static partial class Checks
{
    private static void IslandChecks()
    {
        Console.WriteLine("On the island");

        // Every length is supplied and it silences nothing, so the real Do Not Disturb is left alone.
        var focus = new PomodoroModule { SuppliedOptions = new PomodoroOptions { SilenceNotifications = false } };
        focus.Start();

        // What the page's checks left behind.
        File.Delete(BookFile.FilePath);
        File.Delete(BookFile.FilePath + ".bak");
        var (module, clock, _) = Module();
        IslandTimer.Now = () => clock.Elapsed;
        module.Start();
        var engine = module.Engine!;
        static IslandTimerState Now() => IslandTimer.State;
        static string? Name() => Now().Name;
        void Press(IslandTimerCommand command)
        {
            // Longer than the buttons are dead for after a change.
            clock.Pass(TimeSpan.FromSeconds(1));
            IslandTimer.Refresh();
            IslandTimer.Send(command);
        }

        Check("with no timer the island has the offer of a focus block and nothing else", !Now().IsRunning && IslandTimer.IsAvailable && IslandTimer.Next is null);

        var tea = engine.StartTimer(M(4), "Tea");
        Check("a timer is there as soon as it runs, by its name",
            Now() is { Phase: IslandTimerPhase.Countdown, Label: "Tea", Clock: "4:00", IsPaused: false, CanSkip: false });
        clock.Pass(M(1));
        Check("nothing counts for it: it says the same until it is asked", Now().Clock == "4:00" && clock.Rings == 0);
        IslandTimer.Refresh();
        Check("and the island asking is enough", Now() is { Clock: "3:00", Fraction: 0.25 }, Now().ToString());

        var eggs = engine.StartTimer(M(2));
        Check("of two, the one that ends first", Name() == "2-minute timer" && IslandTimer.Next == "Tea", Name());
        clock.Pass(M(2));
        Check("when that is over it is the other's turn, without anybody asking", Name() == "Tea" && engine.Due.Single().Id == eggs.Id);
        engine.Snooze(M(5), eggs.Id);
        Check("snoozed, it is a timer again", IslandTimer.Next == "2-minute timer" && Name() == "Tea");
        engine.Remove(eggs.Id);
        engine.Put(Daily(18));
        Check("a reminder has no place there", Name() == "Tea" && IslandTimer.Next is "");

        Press(IslandTimerCommand.Pause);
        Check("Pause holds the timer", tea.IsHeld && Now().IsPaused);
        clock.Pass(H(1));
        Press(IslandTimerCommand.StartOrResume);
        Check("Carry on carries on with it, and starts no focus block", !tea.IsHeld && !focus.IsBlockRunning && Now() is { Phase: IslandTimerPhase.Countdown, IsPaused: false });

        IslandTimer.ShowFirst();
        focus.Toggle();
        engine.StartTimer(TimeSpan.FromSeconds(30), "Toast");
        Check("with a focus block as well, still the one that ends first", focus.IsBlockRunning && Name() == "Toast");
        Press(IslandTimerCommand.Skip);
        Check("Skip means nothing to a timer", engine.Book.Timers.Count == 2 && focus.IsBlockRunning && Name() == "Toast");
        Press(IslandTimerCommand.Pause);
        Check("its Pause leaves the focus block running", focus.IsBlockRunning && Now().IsPaused);
        Press(IslandTimerCommand.Stop);
        Check("its Stop takes it off the page too, and nothing else", engine.Book.Timers.Single() == tea && focus.IsBlockRunning);
        Press(IslandTimerCommand.Stop);
        Check("then the tea's", engine.Book.Timers.Count == 0 && focus.IsBlockRunning && Now().Phase == IslandTimerPhase.Focus, Now().ToString());
        engine.StartTimer(M(90), "Washing");
        Press(IslandTimerCommand.Pause);
        Check("the focus block's Pause leaves a timer running", !focus.IsBlockRunning && !engine.Book.Timers.Single().IsHeld);
        Press(IslandTimerCommand.Stop);
        Check("and so does its Stop", Name() == "Washing" && !engine.Book.Timers.Single().IsHeld);

        module.Stop();
        Check("switched off, it takes its timers with it", !Now().IsRunning && IslandTimer.Next is null && IslandTimer.IsAvailable);
        clock.Pass(M(10));
        module.Start();
        Check("switched on again, they are back", Name() == "Washing" && Now().Clock == "1:19:58", Now().Clock);
        focus.Stop();
        Check("and need no focus timer to be there", Name() == "Washing" && !IslandTimer.IsAvailable);
        Check("the log does not say what they are called", !File.ReadAllText(Log.FilePath).Contains("Washing", StringComparison.Ordinal));

        module.Engine!.Remove(module.Engine.Book.Timers[0].Id);
        module.Engine.Remove(module.Engine.Book.Reminders[0].Id);
        module.Stop();
        Check("nothing is left on the island", IslandTimer.State == IslandTimerState.Idle && !IslandTimer.IsAvailable);
    }
}
