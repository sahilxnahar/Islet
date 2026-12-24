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
            Subtitle = running ? Left(clock!) : Tr("Counts down in the island"),
            Glyph = Glyph,
            Keywords = TrKeywords("pomodoro timer countdown concentrate work deep start resume hold"),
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
            Title = focus ? Tr("Skip the rest of the focus block") : Tr("Skip the break"),
            Subtitle = Left(clock),
            Glyph = Glyph,
            Keywords = TrKeywords("pomodoro timer next"),
            Confirm = focus ? Tr("End this focus block early?") : null,
            Run = _ =>
            {
                Apply(c => c.Skip(Now));
                return null;
            },
        };

        yield return new ModuleCommand
        {
            Id = "pomodoro.stop",
            Title = Tr("Stop the focus timer"),
            Subtitle = Left(clock),
            Glyph = Glyph,
            Keywords = TrKeywords("pomodoro cancel end reset quit"),
            Confirm = Tr("Stop the timer? This block and the count of finished ones are lost."),
            Run = _ =>
            {
                Apply(c => c.Stop());
                return Tr("The focus timer is stopped.");
            },
        };
    }

    private static string Left(PomodoroClock clock)
    {
        var minutes = (int)Math.Ceiling(clock.Remaining(Now).TotalMinutes);

        return clock.IsPaused
            ? Plural(minutes, $"{minutes} minute left, paused", $"{minutes} minutes left, paused")
            : Plural(minutes, $"{minutes} minute left", $"{minutes} minutes left");
    }
}
