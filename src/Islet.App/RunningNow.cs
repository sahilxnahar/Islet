// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;
using Islet.Modules.DynamicIsland;

namespace Islet.App;

/// <summary>Something that is under way, and what can be done about it from Home.</summary>
/// <param name="Id">Stable while it goes on, so that its row is kept and only its words change.</param>
/// <param name="Module">The one it belongs to, whose page has the rest.</param>
internal sealed record Running(string Id, string Glyph, string Title, string Detail, IModule? Module, IReadOnlyList<RunningAction> Actions);

/// <param name="Label">One or two words, for the button.</param>
/// <param name="Spoken">What it does, in full.</param>
/// <param name="Confirm">The question to ask first, or null.</param>
internal sealed record RunningAction(string Label, string Spoken, string? Confirm, Action Run);

/// <summary>
/// What is going on in Islet at this moment: a timer, a recording, the computer being
/// kept awake.
///
/// Everything here is read from what the modules already offer to the command palette,
/// and from the two things Islet.Core keeps itself. The commands change with what is going
/// on (there is a "Stop recording" only while there is a recording), so a command being
/// there is the answer. It is read once a second while Home is on screen, and commands are
/// made to be read quickly; only the modules below are asked.
///
/// Some of them have one command that does the opposite once it has been used, and only
/// its words say which it is now. Those words are compared with the module's own
/// sentence as it reads in the language Islet speaks, which is the same for both, and a
/// check fails when a module no longer has that sentence.
/// </summary>
internal static class RunningNow
{
    private const string Clock = "\uE916";

    internal static List<Running> Read(ModuleHost host, Settings settings, Action<string> open)
    {
        var found = new List<Running>();
        var context = new ModuleCommandContext(IntPtr.Zero, open);
        var commands = ModuleCommands
            .From(host.Modules.Where(m => m.Id is "pomodoro" or "timers" or "capture" or "dictation" or "watch" or "power"), host.IsRunning)
            .ToDictionary(c => c.Id);

        // ---- a recording first: it is the one that must not be forgotten
        if (commands.TryGetValue("capture.record-stop", out var stopRecording))
        {
            var pause = commands.GetValueOrDefault("capture.record-pause");
            var held = pause is not null && pause.Title != Tr("Pause recording");
            found.Add(new("capture", "\uE714", held ? Tr("Recording, paused") : Tr("Recording the screen"), Tr("Stopping saves it"), ModuleOf("capture"),
                [.. Do(held ? Tr("Go on") : Tr("Pause"), pause), .. Do(Tr("Stop"), stopRecording)]));
        }

        if (commands.TryGetValue("dictation.cancel", out var cancel))
        {
            var finish = commands.GetValueOrDefault("dictation.press");
            found.Add(new("dictation", "\uE720", finish is null ? Tr("Typing what you said") : Tr("Listening to you"), Tr("Dictation"), ModuleOf("dictation"),
                [.. Do(Tr("Finish"), finish), .. Do(Tr("Cancel"), cancel)]));
        }

        if (commands.TryGetValue("pomodoro.stop", out var stopFocus))
        {
            var toggle = commands.GetValueOrDefault("pomodoro.toggle");
            var held = toggle is not null && toggle.Title != Tr("Pause the focus block");
            found.Add(new("pomodoro", Clock, held ? Tr("Focus timer, paused") : Tr("Focus timer"), stopFocus.Subtitle, ModuleOf("pomodoro"),
                [.. Do(held ? Tr("Go on") : Tr("Pause"), toggle), .. Do(Tr("Stop"), stopFocus)]));
        }

        // A countdown is known here only through the island, which shows one at a time and
        // is what asks it how long is left. Without the island there is no clock to repeat.
        if (host.IsRunning("timers") && IslandTimer.State is { Phase: IslandTimerPhase.Countdown } timer)
        {
            var left = (host.IsRunning("dynamic-island"), timer.IsPaused) switch
            {
                (true, true) => Tr($"Paused, {timer.Clock} left"),
                (true, false) => Tr($"{timer.Clock} left"),
                (false, true) => Tr("Paused"),
                (false, false) => Tr("Counting down"),
            };
            found.Add(new("timer", Clock, timer.Label, left, ModuleOf("timers"), []));
        }

        if (commands.TryGetValue("timers.answer", out var answer))
        {
            found.Add(new("due", "\uEA8F", Tr("A timer or reminder is due"), Tr("Timers and reminders"), ModuleOf("timers"),
                [.. Do(Tr("Snooze"), commands.GetValueOrDefault("timers.snooze")), .. Do(Tr("Stop"), answer)]));
        }

        if (commands.TryGetValue("timers.stopwatch", out var watch) && watch.Title == Tr("Pause the stopwatch"))
            found.Add(new("stopwatch", Clock, Tr("Stopwatch"), watch.Subtitle, ModuleOf("timers"), [.. Do(Tr("Pause"), watch)]));

        KeepAwake.ExpireIfDue();
        if (KeepAwake.IsOn)
        {
            found.Add(new("awake", "\uE706", Tr("Keeping this computer awake"),
                KeepAwake.Until is { } until ? Tr($"Until {until:t}") : Tr("Until you turn it off"), ModuleOf("quick-panel"),
                [new(Tr("Turn off"), Tr("Let this computer sleep again"), null, KeepAwake.Off)]));
        }

        if (commands.TryGetValue("power.battery-mode", out var battery) && battery.Title == Tr("Turn battery mode off"))
            found.Add(new("power", "\uEBC0", Tr("Battery mode is on"), Tr("Saving power"), ModuleOf("power"), [.. Do(Tr("Turn off"), battery)]));

        if (GameMode.IsActive && host.Modules.FirstOrDefault(m => m.Id == "game-mode") is { } game)
        {
            found.Add(new("game-mode", "\uE7FC", Tr("Game mode is on"), Tr("Everything goes back when it is turned off"), game,
                [new(Tr("Turn off"), Tr("Turn game mode off"), null, () => ModulePage.Turn(settings, host, game, on: false))]));
        }

        if (commands.TryGetValue("watch.show", out var watching) && watching.Title == Tr("Stop watching"))
            found.Add(new("watch", "\uE7B3", Tr("Watching part of a window"), Tr("In the island"), ModuleOf("watch"), [.. Do(Tr("Stop"), watching)]));

        return found;

        IModule? ModuleOf(string id) => host.Modules.FirstOrDefault(m => m.Id == id);

        IEnumerable<RunningAction> Do(string label, ModuleCommand? command) =>
            command is null ? [] : [new(label, command.Title, command.Confirm, () => command.Run(context))];
    }

    /// <summary>What to offer when nothing is under way: the things people start most, of the modules that are on.</summary>
    internal static List<RunningAction> Starters(ModuleHost host, Action<string> open)
    {
        var context = new ModuleCommandContext(IntPtr.Zero, open);
        return [.. ModuleCommands
            .From(host.Modules.Where(m => m.Id is "pomodoro" or "timers" or "quick-panel"), host.IsRunning)
            .Where(c => c.Id is "pomodoro.toggle" or "timers.start-5" or "quick-panel.toggle")
            .Select(c => new RunningAction(c.Title, c.Title, c.Confirm, () => c.Run(context)))];
    }
}
