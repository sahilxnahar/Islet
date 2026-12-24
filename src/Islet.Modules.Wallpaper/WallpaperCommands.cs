// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Wallpaper;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class WallpaperModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        // Whether the folder still has pictures in it is a question for the disk, and
        // is left until it is asked for.
        if (string.IsNullOrWhiteSpace(_options.Folder)) yield break;

        yield return new ModuleCommand
        {
            Id = "wallpaper.next",
            Title = "Next wallpaper",
            Subtitle = "From the folder you chose",
            Glyph = "\uE91B",
            Keywords = "desktop background picture change rotate",
            Run = _ =>
            {
                if (Pictures.In(_options.Folder).Count == 0) return "There are no pictures in that folder.";

                Next();
                return null;
            },
        };
    }
}
