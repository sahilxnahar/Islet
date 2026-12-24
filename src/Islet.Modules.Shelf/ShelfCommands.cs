// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class ShelfModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        var held = _store?.Count ?? 0;

        yield return new ModuleCommand
        {
            Id = "shelf.show",
            Title = "Show the shelf",
            Subtitle = held switch
            {
                0 => "Somewhere to drop files on their way somewhere else",
                1 => "One item on it",
                _ => $"{held} items on it",
            },
            Glyph = "\uE74C",
            Keywords = "files drop hold stash drag move",
            OpensWindow = true,
            Run = _ =>
            {
                ShowShelf();
                return null;
            },
        };

        yield return new ModuleCommand
        {
            Id = "shelf.scratchpad",
            Title = "Show the scratchpad",
            Subtitle = "A plain note that saves itself",
            Glyph = "\uE70B",
            Keywords = "note notes text write jot memo",
            OpensWindow = true,
            Run = _ =>
            {
                ShowScratchpad();
                return null;
            },
        };

        if (held == 0) yield break;

        yield return new ModuleCommand
        {
            Id = "shelf.empty",
            Title = "Empty the shelf",
            Subtitle = "The files stay where they are",
            Glyph = "\uE74D",
            Keywords = "clear remove files",
            Confirm = "Take everything off the shelf? The files themselves are not touched.",
            Run = _ =>
            {
                _store?.Clear();
                _store?.Save();
                return "Shelf emptied. Nothing on disk was touched.";
            },
        };
    }
}
