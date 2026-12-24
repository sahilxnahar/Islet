// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TextReplace;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class TextReplaceModule : IOffersCommands
{
    /// <summary>
    /// The list, and nothing from it. Offering each replacement here would put
    /// somebody's address and phone number in a box that opens over a shared screen.
    /// </summary>
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "text-replace.list",
            Title = "Edit your text replacements",
            Subtitle = "Add, change or remove a trigger",
            Glyph = Glyph,
            Keywords = "snippet snippets shortcut abbreviation expand expansion trigger type",
            OpensWindow = true,
            Run = _ =>
            {
                ShowList();
                return null;
            },
        },
    ];
}
