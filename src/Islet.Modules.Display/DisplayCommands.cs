// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Display;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class DisplayModule : IOffersCommands
{
    /// <summary>How dark the sheet goes from here. The page has the slider.</summary>
    private const double PaletteDim = 0.4;

    /// <summary>
    /// Fixed steps rather than the level each screen is at now: asking a monitor takes
    /// up to a second, and this list is made while somebody waits for it.
    /// </summary>
    public IEnumerable<ModuleCommand> Commands()
    {
        foreach (var percent in (int[])[100, 75, 50, 25])
        {
            yield return new ModuleCommand
            {
                Id = $"display.brightness.{percent}",
                Title = $"Set the brightness to {percent}%",
                Subtitle = "Every screen that can be adjusted",
                Glyph = "\uE706",
                Keywords = "screen monitor display bright dark dim backlight",
                Run = _ => SetEveryScreen(percent),
            };
        }

        var dimmed = _overlays.Count > 0;

        yield return new ModuleCommand
        {
            Id = "display.dim",
            Title = dimmed ? "Stop dimming the screens" : "Dim every screen",
            Subtitle = dimmed
                ? "Takes the dark sheet away"
                : "A dark sheet over the top, for when the lowest brightness is still too bright",
            Glyph = "\uE708",
            Keywords = "night dark brightness display monitor",
            Run = _ =>
            {
                foreach (var screen in Screens.All()) SetDim(screen, dimmed ? 0 : PaletteDim);
                return null;
            },
        };
    }

    private string SetEveryScreen(int percent)
    {
        var changed = 0;
        foreach (var screen in Screens.All())
        {
            if (SetBrightness(screen, percent)) changed++;
        }

        return changed switch
        {
            0 => "None of these screens lets Islet set its brightness.",
            1 => $"Brightness set to {percent}%.",
            _ => $"Brightness set to {percent}% on {changed} screens.",
        };
    }
}
