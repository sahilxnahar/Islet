// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Clipboard;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class ClipboardModule : IOffersCommands
{
    /// <summary>
    /// Counts, never contents: the palette is on screen over whatever somebody is
    /// sharing, and what was copied may be a password.
    /// </summary>
    public IEnumerable<ModuleCommand> Commands()
    {
        var kept = _store?.Entries.Count ?? 0;

        yield return new ModuleCommand
        {
            Id = "clipboard.history",
            Title = "Show the clipboard history",
            Subtitle = kept switch
            {
                0 => "Nothing copied yet",
                1 => "One thing copied",
                _ => $"The last {kept} things you copied",
            },
            Glyph = "\uE8C8",
            Keywords = "copy paste copied earlier past",
            OpensWindow = true,

            // The window they were in, so that Enter pastes back into it.
            Run = context =>
            {
                OnHotkey(this, context.WindowInFront);
                return null;
            },
        };

        foreach (var command in OrderCommands()) yield return command;

        if (kept == 0) yield break;

        yield return new ModuleCommand
        {
            Id = "clipboard.forget",
            Title = "Forget the clipboard history",
            Subtitle = "Everything kept, pinned items and pictures included",
            Glyph = "\uE74D",
            Keywords = "clear delete empty wipe copied private",
            Confirm = "Forget everything in the clipboard history, pinned items too? It cannot be undone.",
            Run = _ =>
            {
                ClearHistory();
                return "The clipboard history is empty.";
            },
        };
    }
}
