// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Quick;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class QuickModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "quick-panel.toggle",
            Title = _window is { IsVisible: true } ? "Hide the quick panel" : "Show the quick panel",
            Subtitle = "Dark mode, desktop icons, keep awake and ports in one place",
            Glyph = "\uE945",
            Keywords = "toggles switches system settings ports",
            OpensWindow = true,
            Run = _ =>
            {
                Toggle();
                return null;
            },
        },
    ];
}
