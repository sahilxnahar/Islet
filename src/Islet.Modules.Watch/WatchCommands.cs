// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Watch;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class WatchModule : IOffersCommands
{
    /// <summary>
    /// Watches are not named here. A name is usually a window's title, and a window's
    /// title says what somebody is working on.
    /// </summary>
    public IEnumerable<ModuleCommand> Commands()
    {
        yield return new ModuleCommand
        {
            Id = "watch.pick",
            Title = "Watch part of a window",
            Subtitle = "Pick a window, draw a box, and keep it in the island",
            Glyph = Glyph,
            Keywords = "progress bar build log picture in picture monitor keep eye buried",
            OpensWindow = true,
            Run = _ =>
            {
                PickWatch(owner: null, editing: null);
                return null;
            },
        };

        if (ActiveId is not null)
        {
            yield return new ModuleCommand
            {
                Id = "watch.show",
                Title = "Stop watching",
                Subtitle = "Takes it out of the island and keeps it for later",
                Glyph = Glyph,
                Keywords = "watch island hide end capture",
                Run = _ =>
                {
                    SetActive(null);
                    return "No longer watching.";
                },
            };
        }
        else if (Watches.Count > 0)
        {
            var newest = Watches[^1].Id;

            yield return new ModuleCommand
            {
                Id = "watch.show",
                Title = "Watch the same window again",
                Subtitle = "The watch added last, back in the island",
                Glyph = Glyph,
                Keywords = "watch resume continue progress",
                Run = _ =>
                {
                    SetActive(newest);
                    return null;
                },
            };
        }
    }
}
