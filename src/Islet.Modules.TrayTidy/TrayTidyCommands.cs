// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TrayTidy;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class TrayTidyModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "tray-tidy.show",
            Title = "Show the hidden tray icons",
            Subtitle = "By name, in a list",
            Glyph = "\uE712",
            Keywords = "notification area system tray overflow taskbar",
            OpensWindow = true,
            Run = _ =>
            {
                ShowPanel();
                return null;
            },
        },
    ];
}
