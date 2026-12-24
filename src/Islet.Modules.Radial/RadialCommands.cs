// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Radial;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class RadialModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "radial.open",
            Title = "Show the radial menu",
            Subtitle = "The ring of actions, at the pointer",
            Glyph = "\uE91B",
            Keywords = "ring wheel pie circle",
            OpensWindow = true,
            Run = _ =>
            {
                Open();
                return null;
            },
        },
    ];
}
