// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Capture;

/// <summary>How a colour is written. The names go in the settings file.</summary>
internal enum ColourFormat
{
    Hex = 0,
    Rgb = 1,
    Hsl = 2,
}

/// <summary>A colour as text, the way a style sheet takes it. The same in every region.</summary>
internal static class ColourText
{
    internal static string Write(Rgb colour, ColourFormat format) => format switch
    {
        ColourFormat.Rgb => string.Create(CultureInfo.InvariantCulture, $"rgb({colour.R}, {colour.G}, {colour.B})"),
        ColourFormat.Hsl => WriteHsl(colour),
        _ => string.Create(CultureInfo.InvariantCulture, $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}"),
    };

    /// <summary>Hue in degrees, the other two in per cent.</summary>
    internal static (double Hue, double Saturation, double Lightness) ToHsl(Rgb colour)
    {
        var (r, g, b) = (colour.R / 255.0, colour.G / 255.0, colour.B / 255.0);
        var most = Math.Max(r, Math.Max(g, b));
        var least = Math.Min(r, Math.Min(g, b));
        var spread = most - least;
        var lightness = (most + least) / 2;

        if (spread == 0) return (0, 0, lightness * 100);

        var saturation = spread / (1 - Math.Abs((2 * lightness) - 1));

        double hue;
        if (most == r) hue = ((g - b) / spread) + (g < b ? 6 : 0);
        else if (most == g) hue = ((b - r) / spread) + 2;
        else hue = ((r - g) / spread) + 4;

        return (hue * 60, saturation * 100, lightness * 100);
    }

    private static string WriteHsl(Rgb colour)
    {
        var (hue, saturation, lightness) = ToHsl(colour);

        // 359.7 rounds to 360, which is the same red as nought and reads as a mistake.
        var degrees = (int)Math.Round(hue) % 360;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"hsl({degrees}, {Math.Round(saturation):0}%, {Math.Round(lightness):0}%)");
    }

    /// <summary>Reads <c>#1A2B3C</c>, which is how the recent ones are kept.</summary>
    internal static bool TryReadHex(string? text, out Rgb colour)
    {
        colour = default;
        if (text is not { Length: 7 } || text[0] != '#') return false;
        if (!uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)) return false;

        colour = new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }
}
