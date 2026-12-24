// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Usage;

/// <summary>
/// What the command palette and the shortcuts can ask for. No program and no figure is in a
/// title: other people may be looking at the screen.
/// </summary>
public sealed partial class UsageModule : IOffersCommands
{
    private const string Words = "screen time usage apps programs how long hours today week";

    public IEnumerable<ModuleCommand> Commands()
    {
        if (!_started) yield break;

        yield return new ModuleCommand
        {
            Id = "usage.show",
            Title = "Time in each app",
            Subtitle = "Today and this week",
            Glyph = Glyph,
            Keywords = Words + " open limit",
            OpensWindow = true,
            Run = context =>
            {
                context.OpenPage?.Invoke(Name);
                return null;
            },
        };

        yield return new ModuleCommand
        {
            Id = "usage.pause",
            Title = Options.Paused ? "Carry on counting time in apps" : "Pause counting time in apps",
            Subtitle = Options.Paused ? "Paused now" : "Until you carry on, a restart included",
            Glyph = Options.Paused ? "\uE768" : "\uE769",
            Keywords = Words + " stop private resume",
            Run = _ =>
            {
                Pause(!Options.Paused);
                return Options.Paused ? "Paused. Nothing is being counted." : "Counting again.";
            },
        };
    }

    // ---- shortcuts ----

    /// <summary>It has no key to begin with. The id goes in the saved shortcuts, so it never changes.</summary>
    private const string PauseShortcut = "usage.pause";

    private void AddShortcuts() =>
        // It arrives on the shortcut service's own thread.
        ShortcutRegistry.Shared.Add(
            new ShortcutAction(PauseShortcut, "Tools", "Pause or carry on counting time in apps", default),
            () => _dispatcher.BeginInvoke(() =>
            {
                if (_started) Pause(!Options.Paused);
            }));

    private static void RemoveShortcuts() => ShortcutRegistry.Shared.Remove(PauseShortcut);
}
