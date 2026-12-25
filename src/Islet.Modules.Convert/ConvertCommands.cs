// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Convert;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class ConvertModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() =>
    [
        Open("convert.show", Tr("Convert a file"), Tr("Drop pictures in, get them out as something else"),
            TrKeywords("picture image photo heic webp png jpeg jpg video audio format export"), null),
        Open("convert.resize", Tr("Make pictures smaller"), Tr("Many at once: by size, or until each file is small enough"),
            TrKeywords("resize shrink compress reduce batch photos kb mb email upload"), ConvertWish.Resize),
        Open("convert.pdf", Tr("Join pictures into one PDF"), Tr("One on each page, in the order you choose"),
            TrKeywords("combine merge scan document pages images to pdf"), ConvertWish.Pdf),
        Open("convert.details", Tr("Take private details out of pictures"), Tr("The place, the camera and the dates stored inside"),
            TrKeywords("remove strip exif metadata gps location privacy photo"), ConvertWish.Details),
        Open("convert.watermark", Tr("Put a watermark on pictures"), Tr("Your name or logo on many pictures at once"),
            TrKeywords("logo copyright signature stamp text photo batch"), ConvertWish.Watermark),
    ];

    private ModuleCommand Open(string id, string title, string subtitle, string keywords, ConvertWish? wish) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = Glyph,
        Keywords = keywords,
        OpensWindow = true,
        Run = _ =>
        {
            if (wish is { } what) Show(what);
            else Show();
            return null;
        },
    };
}

/// <summary>Something in particular that somebody opened the page for.</summary>
internal enum ConvertWish { Resize, Pdf, Details, Watermark }
