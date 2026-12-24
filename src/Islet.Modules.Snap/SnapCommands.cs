// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Snap;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class SnapModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        // The same switch the shortcuts obey.
        if (!_options.Enabled) yield break;

        foreach (var position in SnapPositions.All)
        {
            yield return new ModuleCommand
            {
                Id = "snap." + position,
                Title = Instruction(position),
                Subtitle = "The window you were just in",
                Glyph = "\uE744",
                Keywords = "snap window tile resize move arrange split " + SnapPositions.Label(position),

                // That window by name rather than whatever is in front: what is in
                // front by now is the list this was chosen from.
                Run = context =>
                {
                    var outcome = SnapWindow(context.WindowInFront, position);
                    if (outcome == SnapOutcome.Moved) return null;

                    var why = WindowSnapper.Describe(outcome);
                    return char.ToUpperInvariant(why[0]) + why[1..] + ".";
                },
            };
        }

        if (_options.SwitcherEnabled && _windows is { } windows)
        {
            yield return new ModuleCommand
            {
                Id = "snap.switcher",
                Title = "Show the window switcher",
                Subtitle = "Every open window, by name",
                Glyph = "\uE8A9",
                Keywords = "alt tab find window switch",
                OpensWindow = true,
                Run = _ =>
                {
                    windows.ShowSwitcher();
                    return null;
                },
            };
        }

        if (!_options.TabsEnabled || _windows is not { } tabs) yield break;

        yield return new ModuleCommand
        {
            Id = "snap.tabs.add",
            Title = "Add the window to the tab group",
            Subtitle = "The window you were just in",
            Glyph = "\uE8A9",
            Keywords = "tabs group strip",
            Run = context => tabs.AddToTabs(context.WindowInFront) ? null : "That window cannot join the group.",
        };

        if (tabs.Tabs.IsEmpty) yield break;

        yield return new ModuleCommand
        {
            Id = "snap.tabs.clear",
            Title = "Break up the tab group",
            Subtitle = "The windows stay open",
            Glyph = "\uE8A9",
            Keywords = "tabs ungroup separate strip",
            Run = _ =>
            {
                tabs.ClearTabs();
                return null;
            },
        };
    }

    private static string Instruction(SnapPosition position) => position switch
    {
        SnapPosition.Maximise => "Maximise the window",
        SnapPosition.Centre => "Centre the window",
        SnapPosition.Restore => "Put the window back where it was",
        _ => $"Move the window to the {SnapPositions.Label(position).ToLowerInvariant()}",
    };
}
