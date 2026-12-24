// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Media;

namespace Islet.App.Tests;

/// <summary>
/// Every colour a word is written in, against everything it is written on, in each palette
/// and in the four contrast themes Windows comes with. 4.5 to 1 is what WCAG asks of
/// ordinary text.
/// </summary>
internal static class ContrastChecks
{
    private const double Enough = 4.5;

    private static readonly string[] Surfaces = ["Bg", "Surface", "SurfaceHi", "Sunken", "Filled", "Hover", "NavBg", "NavHover"];

    private static readonly (string[] Inks, string[] On)[] Pairs =
    [
        (["Ink", "InkSoft", "Muted", "Faint", "Dimmer", "NavInk"], Surfaces),
        (["Ink"], ["Press", "AccentSoft"]),
        (["NavActiveInk"], ["NavActive"]),
        (["ChosenInk"], ["Chosen"]),
        (["Accent", "AccentAlt", "Good", "Warn", "Bad"], ["Bg", "Surface", "SurfaceHi", "Sunken"]),
        (["OnAccent"], ["Accent", "AccentHover", "AccentPress", "AccentSweep"]),
        (["BadInk"], ["BadSoft"]),
    ];

    /// <summary>The bar and the island, which let some of what is behind them through.</summary>
    private static readonly string[] GlassInks = ["GlassInk", "GlassMuted", "GlassFaint"];

    internal static void Run()
    {
        foreach (var name in Stage.Everyday.Concat(Stage.Contrasts.Keys))
        {
            var palette = Stage.Palette(name);
            var base_ = Colours(palette, "Bg")[0];
            var worst = (Ratio: double.MaxValue, What: "");
            var tooLow = new List<string>();

            foreach (var (inks, on) in Pairs)
            foreach (var ink in inks)
            foreach (var surface in on)
            foreach (var behind in Colours(palette, surface))
                Judge($"{ink} on {surface}", Colours(palette, ink), Over(behind, base_));

            foreach (var ink in GlassInks.Where(k => palette.Contains(k)))
            foreach (var wallpaper in (Color[])[Colors.White, Colors.Black])
            foreach (var glass in Colours(palette, "Glass"))
                Judge($"{ink} on Glass over {(wallpaper == Colors.White ? "white" : "black")}", Colours(palette, ink), Over(glass, wallpaper));

            Program.Check(tooLow.Count == 0, tooLow.Count == 0
                ? $"{name}: all text at {Enough} to 1 or better; the least is {worst.Ratio:0.00}, {worst.What}"
                : $"{name}: too little contrast: {string.Join("; ", tooLow)}");

            // An outline in another colour is easy to miss, and high contrast has no tints to
            // help it. What is chosen has to stand out from what is not.
            if (Stage.Contrasts.ContainsKey(name))
            {
                foreach (var chosen in (string[])["Chosen", "NavActive"])
                {
                    var ratio = Ratio(Colours(palette, chosen)[0], Colours(palette, "Surface")[0]);
                    Program.Check(ratio >= 3, $"{name}: {chosen} stands out from a card, {ratio:0.0} to 1");
                }
            }

            void Judge(string what, IEnumerable<Color> inks, Color behind)
            {
                foreach (var ink in inks)
                {
                    var ratio = Ratio(Over(ink, behind), behind);
                    if (ratio < worst.Ratio) worst = (ratio, what);
                    if (ratio < Enough) tooLow.Add($"{what} {ratio:0.00}");
                }
            }
        }
    }

    /// <summary>The colour of a brush, or each end of a gradient.</summary>
    private static List<Color> Colours(ResourceDictionary palette, string key) => palette[key] switch
    {
        SolidColorBrush solid => [solid.Color],
        GradientBrush gradient => [.. gradient.GradientStops.Select(s => s.Color)],
        var other => throw new InvalidOperationException($"{key} is {other?.GetType().Name ?? "missing"}"),
    };

    private static Color Over(Color top, Color under)
    {
        var a = top.A / 255.0;
        return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
        byte Mix(byte t, byte u) => (byte)Math.Round((t * a) + (u * (1 - a)));
    }

    private static double Ratio(Color a, Color b)
    {
        var (x, y) = (Light(a), Light(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Light(Color c)
    {
        return (0.2126 * Part(c.R)) + (0.7152 * Part(c.G)) + (0.0722 * Part(c.B));
        static double Part(byte value)
        {
            var v = value / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
    }
}
