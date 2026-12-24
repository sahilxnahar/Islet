// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Convert;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class ConvertModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "convert.show",
            Title = "Convert a file",
            Subtitle = "Drop pictures in, get them out as something else",
            Glyph = Glyph,
            Keywords = "picture image photo heic webp png jpeg jpg video audio format export",
            OpensWindow = true,
            Run = _ =>
            {
                Show();
                return null;
            },
        },
    ];
}
