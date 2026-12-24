// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class LayoutsModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        foreach (var set in Sets)
        {
            yield return new ModuleCommand
            {
                Id = OpenPrefix + set.Id,
                Title = "Open " + set.Name,
                Subtitle = set.NeedsChecking ? "Needs looking through first" : set.Detail,
                Glyph = "\uE8A7",
                Keywords = "set start launch apps together workspace",
                OpensWindow = true,
                Run = context =>
                {
                    if (set.NeedsChecking) context.OpenPage?.Invoke(Name);
                    OpenFromShortcut(set.Id);
                    return null;
                },
            };
        }

        if (Opening is { } busy)
        {
            yield return new ModuleCommand
            {
                Id = "layouts.open-stop",
                Title = "Stop opening " + busy,
                Subtitle = "What is open stays open",
                Glyph = "\uE71A",
                Keywords = "cancel set apps",
                Run = _ => StopOpening(),
            };
        }

        foreach (var layout in Layouts)
        {
            yield return Offer("layouts.restore." + layout.Id, "Restore " + layout.Name, layout.Detail,
                () => RestoreAsync(layout.Id));
        }

        yield return Offer("layouts.save", "Save where the windows are", "Into the layout called Quick layout",
            () => SaveAsync("Quick layout"), alwaysSay: true);

        if (UndoText is { } undo)
            yield return Offer("layouts.undo", undo, "Window layouts", UndoAsync);
    }

    private ModuleCommand Offer(
        string id, string title, string subtitle, Func<Task<string>> work, bool alwaysSay = false) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = "\uE737",
        Keywords = "windows arrange arrangement position workspace monitor dock",

        // The palette gets out of the way first: it is a window too, and it is not part
        // of the arrangement.
        OpensWindow = true,
        Run = _ =>
        {
            // Not waited for. A restore can take seconds, and it speaks for itself.
            FromShortcut(work, alwaysSay);
            return null;
        },
    };
}