// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;
using Islet.Modules.Capture.Recording;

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

        foreach (var command in RecordingCommands()) yield return command;

        yield return Command("capture.text", "Reads what cannot be selected, on this computer", "\uE8D2", "ocr recognise recognize extract words picture image");
        yield return Command("capture.colour", "Click a pixel to copy its colour", "\uEF3C", "color picker eyedropper hex rgb hsl pixel");
        yield return Command("capture.qr", "Shows the address and never opens it", "\uED14", "qrcode barcode scan link");
    }

    /// <summary>What can be done about recording now. The list is asked for each time it is shown.</summary>
    private IEnumerable<ModuleCommand> RecordingCommands()
    {
        const string Words = "screen recorder video film capture screencast mp4";
        if (_recording is { IsBusy: true })
        {
            yield return RecordingCommand(StopId, "Stop recording", "Saves it", "\uE71A", Words + " end finish");
            yield return _recording.IsPaused
                ? RecordingCommand(PauseId, "Go on recording", "It is paused", "\uE768", Words + " resume continue")
                : RecordingCommand(PauseId, "Pause recording", "Until you go on, in the same film", "\uE769", Words);
            yield break;
        }

        yield return RecordingCommand("capture.record", null, "Drag over what is to be recorded", "\uE714", Words + " region area");
        yield return RecordingCommand("capture.record-window", null, "Click the one you want", "\uE714", Words + " program");
        yield return RecordingCommand("capture.record-screen", null, "The screen the pointer is on", "\uE714", Words + " fullscreen monitor display");
        yield return new ModuleCommand
        {
            Id = "capture.trim",
            Title = "Trim a recording, or make a GIF of it",
            Subtitle = "Choose one that was saved",
            Glyph = "\uE8C6",
            Keywords = "cut shorten edit video film animated gif",
            OpensWindow = true,
            Run = _ =>
            {
                EditWindow.Choose(_options.RecordingFolder);
                return null;
            },
        };
    }

    private ModuleCommand RecordingCommand(string id, string? title, string subtitle, string glyph, string keywords) => new()
    {
        Id = id,
        Title = title ?? Array.Find(RecordingActions, a => a.Id == id).Name,
        Subtitle = subtitle,
        Glyph = glyph,
        Keywords = keywords,
        OpensWindow = true,
        Run = _ =>
        {
            DoRecording(id);
            return null;
        },
    };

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
