// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class UpkeepModule : IOffersCommands
{
    /// <summary>
    /// One, and it opens the page. Everything this module does is decided with a
    /// measured list in front of somebody, and a palette has nowhere to put one.
    /// </summary>
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "upkeep.space",
            Title = "See what is using the disk",
            Subtitle = "Nothing is deleted until you have ticked it",
            Glyph = Glyph,
            Keywords = "clean cleanup cache temp free space full storage delete uninstall update upgrade install get download winget apps new pc",
            OpensWindow = true,
            Run = context =>
            {
                if (context.OpenPage is not { } open) return $"Open Islet and choose {Name}.";

                open(Name);
                return null;
            },
        },
    ];
}
