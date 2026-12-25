// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Media;

namespace Islet.Modules.Planner;

/// <summary>What a note is drawn in. Paper by day; by night the same colours, dark, so that a white square does not shine.</summary>
internal sealed record NotePaint(Brush Paper, Brush Strip, Brush Edge, Brush Ink)
{
    private static readonly Dictionary<(NoteColour, bool), NotePaint> Made = [];

    /// <param name="page">The app's own background, which says whether this is day or night.</param>
    internal static NotePaint For(NoteColour colour, Brush? page)
    {
        // Somebody who needs strong contrast has chosen the colours, and all notes are in them.
        if (SystemParameters.HighContrast)
            return new NotePaint(SystemColors.WindowBrush, SystemColors.WindowBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush);

        var dark = page is SolidColorBrush { Color: var c } && c.R + c.G + c.B < 3 * 128;
        if (Made.TryGetValue((colour, dark), out var made)) return made;

        var (paper, strip, edge) = Colours(colour, dark);
        return Made[(colour, dark)] = new NotePaint(Of(paper), Of(strip), Of(edge), Of(dark ? 0xF2F0EA : 0x1F1D17));

        static SolidColorBrush Of(int rgb)
        {
            var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            return brush;
        }
    }

    internal static (int Paper, int Strip, int Edge) Colours(NoteColour colour, bool dark) => (colour, dark) switch
    {
        (NoteColour.Green, false) => (0xDDF3D8, 0xC3E6BB, 0x9CC992),
        (NoteColour.Blue, false) => (0xD8ECFA, 0xB9DBF4, 0x8FBEDF),
        (NoteColour.Pink, false) => (0xFCE0EA, 0xF6C3D5, 0xDD9BB3),
        (NoteColour.Purple, false) => (0xE9E1FA, 0xD5C7F3, 0xB3A0DC),
        (NoteColour.Grey, false) => (0xECECEC, 0xDADADA, 0xB8B8B8),
        (_, false) => (0xFFF6C9, 0xFBE891, 0xDCC565),
        (NoteColour.Green, true) => (0x24372A, 0x2F4A37, 0x44674F),
        (NoteColour.Blue, true) => (0x1F3344, 0x29455C, 0x3D627F),
        (NoteColour.Pink, true) => (0x43283A, 0x5A354C, 0x7C4C6A),
        (NoteColour.Purple, true) => (0x322B4C, 0x433A66, 0x5F538C),
        (NoteColour.Grey, true) => (0x2F2F33, 0x3D3D42, 0x58585F),
        (_, true) => (0x3E371C, 0x534A24, 0x746935),
    };

    internal static string Name(NoteColour colour) => colour switch
    {
        NoteColour.Green => Tr("Green"),
        NoteColour.Blue => Tr("Blue"),
        NoteColour.Pink => Tr("Pink"),
        NoteColour.Purple => Tr("Purple"),
        NoteColour.Grey => Tr("Grey"),
        _ => Tr("Yellow"),
    };
}
