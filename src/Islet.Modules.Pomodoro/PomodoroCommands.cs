// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Islet.Core;
using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Pomodoro;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class PomodoroModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        var clock = _clock;
        var running = clock is { IsRunning: true };

        yield return new ModuleCommand
        {
            Id = "pomodoro.toggle",
            Title = MenuText,
            Subtitle = running ? Left(clock!) : "Counts down in the island",
            Glyph = Glyph,
            Keywords = "pomodoro timer countdown concentrate work deep start resume hold",
            Run = _ =>
            {
                Toggle();
                return null;
            },
        };

        if (!running) yield break;

        var focus = clock!.Phase == IslandTimerPhase.Focus;

        yield return new ModuleCommand
        {
            Id = "pomodoro.skip",
            Title = focus ? "Skip the rest of the focus block" : "Skip the break",
            Subtitle = Left(clock),
            Glyph = Glyph,
            Keywords = "pomodoro timer next",
            Confirm = focus ? "End this focus block early?" : null,
            Run = _ =>
            {
                Apply(c => c.Skip(Now));
                return null;
            },
        };

        yield return new ModuleCommand
        {
            Id = "pomodoro.stop",
            Title = "Stop the focus timer",
            Subtitle = Left(clock),
            Glyph = Glyph,
            Keywords = "pomodoro cancel end reset quit",
            Confirm = "Stop the timer? This block and the count of finished ones are lost.",
            Run = _ =>
            {
                Apply(c => c.Stop());
                return "The focus timer is stopped.";
            },
        };
    }

    private static string Left(PomodoroClock clock)
    {
        var minutes = (int)Math.Ceiling(clock.Remaining(Now).TotalMinutes);
        return $"{minutes} minute{(minutes == 1 ? "" : "s")} left{(clock.IsPaused ? ", paused" : "")}";
    }
}
