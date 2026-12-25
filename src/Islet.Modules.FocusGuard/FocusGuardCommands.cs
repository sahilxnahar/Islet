// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.RegularExpressions;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.FocusGuard;

/// <summary>What the command palette, the automations and the shortcuts can ask for.</summary>
public sealed partial class FocusGuardModule : IOffersCommands, IAnswersTyping
{
    /// <summary>A shield.</summary>
    internal const string ShieldGlyph = "\uEA18";

    public IEnumerable<ModuleCommand> Commands()
    {
        if (Engine is not { } engine) yield break;

        // Which program it is about is on the notice, and not here: the list can be on a shared screen.
        if (engine.Saying is { } saying)
        {
            if (saying.What != Said.PutAway)
                yield return Command("focus-guard.back", Tr("Back to work"), Tr("Puts the app that distracts you away. It stays open"), engine.BackToWork);
            yield return Command("focus-guard.later", Tr("Five minutes with this app"), Tr("Then it is asked about again"), engine.FiveMinutes);
            yield return Command("focus-guard.allow", Tr("Allow this app for the block"), Tr("Until the block is over"), engine.Allow);
        }

        // One id for both, so that an automation or a key can do either.
        yield return engine.CanStop
            ? Command("focus-guard.toggle", Tr("Stop guarding this focus block"), engine.IsOwn ? Tr("Ends the block") : Tr("The Pomodoro goes on"), engine.Stop)
            : Command("focus-guard.toggle", Tr("Guard my focus"), Plural(Options.Minutes, $"For a block of {Options.Minutes} minute", $"For a block of {Options.Minutes} minutes"), () => StartBlock());

        yield return new ModuleCommand
        {
            Id = "focus-guard.show",
            Title = Tr("Choose the apps that distract you"),
            Subtitle = Tr("The Focus guard page"),
            Glyph = ShieldGlyph,
            Keywords = TrKeywords("focus guard block distraction apps list"),
            OpensWindow = true,
            Run = context =>
            {
                context.OpenPage?.Invoke(Name);
                return null;
            },
        };
    }

    /// <summary>"focus 45", "focus 45 min" and "focus 1h".</summary>
    public ModuleCommand? Answer(string typed)
    {
        if (Engine is null || typed is null || Minutes(typed) is not { } minutes) return null;
        return Command(
            "focus-guard.typed",
            Plural(minutes, $"Guard my focus for {minutes} minute", $"Guard my focus for {minutes} minutes"),
            Tr("Asks about the apps that distract you when one comes to the front"),
            () => StartBlock(minutes));
    }

    internal static int? Minutes(string typed)
    {
        if (Typed().Match(typed.Trim()) is not { Success: true } match) return null;
        var number = int.Parse(match.Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
        var minutes = match.Groups[2].Value.StartsWith('h') || match.Groups[2].Value.StartsWith('H') ? number * 60 : number;
        return minutes is >= 1 and <= FocusGuardOptions.Longest ? minutes : null;
    }

    [GeneratedRegex(@"^focus(?:\s+for)?\s+([0-9]{1,3})\s*(m|min|mins|minutes?|h|hrs?|hours?)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Typed();

    private static ModuleCommand Command(string id, string title, string subtitle, Action run) => Command(id, title, subtitle, () =>
    {
        run();
        return null;
    });

    private static ModuleCommand Command(string id, string title, string subtitle, Func<string?> run) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = ShieldGlyph,
        Keywords = TrKeywords("focus guard block distraction apps concentrate work"),
        Run = _ => run(),
    };

    // ---- shortcuts ----

    /// <summary>None has a key to begin with. The ids go in the saved shortcuts, so they never change.</summary>
    internal (string Id, string Name, Action Run)[] Shortcuts =>
    [
        ("focus-guard.toggle", Tr("Start or stop guarding my focus"), Toggle),
        ("focus-guard.back", Tr("Back to work: put the app that distracts me away"), () => Engine?.BackToWork()),
        ("focus-guard.later", Tr("Five minutes with the app that is asked about"), () => Engine?.FiveMinutes()),
        ("focus-guard.allow", Tr("Allow the app that is asked about for the block"), () => Engine?.Allow()),
    ];

    private void Toggle()
    {
        if (Engine is { CanStop: true } engine) engine.Stop();
        else StartBlock();
    }

    private void AddShortcuts()
    {
        // The name of the group is a heading several modules share. Not translated until they all are.
        const string group = "Tools";
        var dispatcher = Dispatcher.CurrentDispatcher;
        foreach (var (id, name, run) in Shortcuts)
        {
            // It arrives on the shortcut service's own thread.
            ShortcutRegistry.Shared.Add(new ShortcutAction(id, group, name, default), () => dispatcher.BeginInvoke(run));
        }
    }

    private void RemoveShortcuts()
    {
        foreach (var (id, _, _) in Shortcuts) ShortcutRegistry.Shared.Remove(id);
    }
}
