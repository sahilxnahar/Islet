// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class InputModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "input.cleaning",
            Title = "Lock the keyboard to clean the screen",
            Subtitle = $"Keys, mouse and touchpad do nothing for {Countdown.Clamp(_options.CleaningSeconds)} seconds",
            Glyph = "\uE75C",
            Keywords = "cleaning mode wipe disable input mouse",
            Confirm = $"Ignore the keyboard and mouse for {Countdown.Clamp(_options.CleaningSeconds)} seconds? The screen says how to end it early.",
            OpensWindow = true,
            Run = _ =>
            {
                StartCleaning();
                return null;
            },
        },
    ];
}
