// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using Islet.Core;

namespace Islet.Modules.Preview;

/// <summary>How large the window is, and where.</summary>
internal static class Place
{
    /// <summary>The bar along the bottom, the title and the edges, around whatever is shown.</summary>
    internal const double Around = 110, Side = 40;

    /// <summary>In the units WPF draws in.</summary>
    /// <param name="scale">How many pixels go into one of those, here.</param>
    /// <param name="room">The part of the monitor that windows may use.</param>
    internal static Size Wanted(Content content, double scale, Size room)
    {
        var most = new Size(room.Width * 0.85, room.Height * 0.9);
        var size = content switch
        {
            PictureContent { Picture: var p } => Around(p.PixelWidth / scale, p.PixelHeight / scale),
            PdfContent => new Size(820, most.Height),
            MarkdownContent => new Size(900, 760),
            TextContent => new Size(900, 700),
            TableContent t => new Size(Math.Max(760, t.Widths.Take(12).Sum(static w => (w * 7.4) + 28) + 60), 600),
            MediaContent { HasPicture: true } => new Size(900, 620),
            MediaContent => new Size(560, 340),
            _ => new Size(620, 340),
        };

        return new Size(Math.Clamp(size.Width, 480, Math.Max(480, most.Width)), Math.Clamp(size.Height, 300, Math.Max(300, most.Height)));

        // Shrunk to fit first, so that the window is the shape of the picture and not of the screen.
        Size Around(double width, double height)
        {
            var shrink = Math.Min(1, Math.Min((most.Width - Side) / width, (most.Height - Place.Around) / height));
            return new Size((width * shrink) + Side, (height * shrink) + Place.Around);
        }
    }

    /// <summary>In pixels, in the middle of the monitor.</summary>
    internal static ScreenRect Middle(Size size, double scale, ScreenRect room)
    {
        int width = Math.Min(room.Width, (int)Math.Round(size.Width * scale)), height = Math.Min(room.Height, (int)Math.Round(size.Height * scale));
        int left = room.Left + ((room.Width - width) / 2), top = room.Top + ((room.Height - height) / 2);
        return new ScreenRect(left, top, left + width, top + height);
    }
}
