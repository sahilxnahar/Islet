// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Mixer;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class MixerModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "mixer.toggle",
            Title = _window is { IsVisible: true } ? "Hide the volume mixer" : "Show the volume mixer",
            Subtitle = "A slider and a mute for each app that is playing",
            Glyph = "\uE767",
            Keywords = "sound audio loud quiet per app application level mute",
            OpensWindow = true,
            Run = _ =>
            {
                Toggle();
                return null;
            },
        },
    ];
}
