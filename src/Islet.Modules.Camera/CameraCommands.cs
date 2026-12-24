// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Camera;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class CameraModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() =>
    [
        new()
        {
            Id = "camera.toggle",
            Title = _window is null ? "Show the camera preview" : "Hide the camera preview",
            Subtitle = _window is null ? "Turns the webcam on until you close it. Never records." : "Turns the webcam off",
            Glyph = "\uE714",
            Keywords = "webcam mirror video face look call meeting",
            OpensWindow = _window is null,
            Run = _ =>
            {
                Toggle();
                return null;
            },
        },
    ];
}
