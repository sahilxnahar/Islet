// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class CaptureModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        yield return Command("capture.area", "Drag, then copy, save or draw on it", "\uE7A8", "snip capture print region selection crop screen annotate");
        yield return Command("capture.window", "Click the one you want", "\uE737", "snip capture print screen program");
        yield return Command("capture.screen", "The screen the pointer is on", "\uE7F4", "snip capture print fullscreen monitor display everything");

        // Under names of their own whatever the setting is: a menu has to be opened after
        // the palette has gone, and this is how.
        foreach (var seconds in CaptureOptions.Delays)
        {
            if (seconds == 0) continue;

            yield return Command(
                "capture.area",
                "Time to open a menu first",
                "\uE916",
                "snip capture delay timer wait later menu",
                string.Create(CultureInfo.InvariantCulture, $"capture.area-in-{seconds}"),
                string.Create(CultureInfo.CurrentCulture, $"Screenshot of an area in {seconds} seconds"),
                seconds);
        }

        yield return Command("capture.text", "Reads what cannot be selected, on this computer", "\uE8D2", "ocr recognise recognize extract words picture image");
        yield return Command("capture.colour", "Click a pixel to copy its colour", "\uEF3C", "color picker eyedropper hex rgb hsl pixel");
        yield return Command("capture.qr", "Shows the address and never opens it", "\uED14", "qrcode barcode scan link");
    }

    private ModuleCommand Command(
        string action, string subtitle, string glyph, string keywords, string? id = null, string? title = null, int? delay = null)
    {
        var (_, name, tool, aim) = Array.Find(Actions, a => a.Id == action);

        return new ModuleCommand
        {
            Id = id ?? action,
            Title = title ?? name,
            Subtitle = subtitle,
            Glyph = glyph,
            Keywords = keywords,
            OpensWindow = true,
            Run = _ =>
            {
                _capturer?.Start(tool, aim, delay);
                return null;
            },
        };
    }
}
