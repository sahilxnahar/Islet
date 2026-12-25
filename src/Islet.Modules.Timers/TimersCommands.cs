// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Timers;

/// <summary>
/// What the command palette and the shortcuts can ask for. What somebody called a timer or
/// asked to be reminded of is never in a title: other people may be looking at the screen.
/// </summary>
public sealed partial class TimersModule : IOffersCommands, IAnswersTyping
{
    private const string Watch = "\uE916";
    private const string Words = "timer countdown alarm clock stopwatch reminder remind";

    public IEnumerable<ModuleCommand> Commands()
    {
        if (Engine is not { } engine) yield break;

        if (engine.Due.Count > 0)
        {
            var what = engine.Due.Count == 1 ? "what is due" : $"the {engine.Due.Count} things that are due";
            yield return Command("timers.answer", $"Stop {what}", "Timers and reminders", Glyph, "dismiss done silence", AnswerAll);
            yield return Command("timers.snooze", $"Snooze {what}", $"For {Lengths.Say(Options.Snooze)}", Glyph, "later postpone", SnoozeAll);
        }

        foreach (var minutes in TimersOptions.Quick)
        {
            yield return Command($"timers.start-{minutes}", $"Start a {minutes}-minute timer", "Counts down, then says so", Watch,
                $"{minutes} minutes min", () => engine.StartTimer(TimeSpan.FromMinutes(minutes)));
        }

        var watch = engine.Book.Stopwatch;
        yield return Command("timers.stopwatch",
            watch.IsRunning ? "Pause the stopwatch" : watch.IsClear ? "Start the stopwatch" : "Carry on with the stopwatch",
            watch.IsClear ? "From nothing" : Lengths.CountingUp(watch.Read(engine.Clock)), Watch, "time measure", engine.ToggleStopwatch);
        if (watch.IsRunning) yield return Command("timers.lap", "Mark a lap on the stopwatch", "", Watch, "split", engine.Lap);

        yield return new ModuleCommand
        {
            Id = "timers.show",
            Title = "Timers, stopwatch and reminders",
            Subtitle = "Set a reminder, or a timer of any length",
            Glyph = Glyph,
            Keywords = Words + " new add set open",
            OpensWindow = true,
            Run = context =>
            {
                context.OpenPage?.Invoke(Name);
                return null;
            },
        };
    }

    /// <summary>
    /// "timer 90s", "1 hour timer". Without this, "timer 1 min" found the ten-minute timer,
    /// and Enter started it.
    /// </summary>
    public ModuleCommand? Answer(string typed)
    {
        if (Engine is not { } engine || Lengths.AskedFor(typed) is not { } length) return null;

        var minutes = (int)length.TotalMinutes;
        var quick = length == TimeSpan.FromMinutes(minutes) && TimersOptions.Quick.Contains(minutes);
        return Command(quick ? $"timers.start-{minutes}" : "timers.start-typed",
            quick ? $"Start a {minutes}-minute timer" : $"Start a timer for {Lengths.Say(length)}",
            "Counts down, then says so", Watch, typed, () => engine.StartTimer(length));
    }

    private static ModuleCommand Command(string id, string title, string subtitle, string glyph, string words, Action run) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = glyph,
        Keywords = $"{Words} {words}",
        Run = _ =>
        {
            run();
            return null;
        },
    };

    // ---- shortcuts ----

    /// <summary>None has a key to begin with. The ids go in the saved shortcuts, so they never change.</summary>
    private (string Id, string Name, Action Run)[] Shortcuts =>
    [
        ("timers.answer", "Stop the timer or reminder that is due", AnswerAll),
        ("timers.snooze", "Snooze the timer or reminder that is due", SnoozeAll),
        ("timers.start-5", "Start a 5-minute timer", () => Engine?.StartTimer(TimeSpan.FromMinutes(5))),
        ("timers.stopwatch", "Start or pause the stopwatch", () => Engine?.ToggleStopwatch()),
        ("timers.lap", "Mark a lap on the stopwatch", () => Engine?.Lap()),
    ];

    private void AddShortcuts()
    {
        foreach (var (id, name, run) in Shortcuts)
        {
            // It arrives on the shortcut service's own thread.
            ShortcutRegistry.Shared.Add(new ShortcutAction(id, "Tools", name, default), () => _dispatcher.BeginInvoke(run));
        }
    }

    private void RemoveShortcuts()
    {
        foreach (var (id, _, _) in Shortcuts) ShortcutRegistry.Shared.Remove(id);
    }
}
