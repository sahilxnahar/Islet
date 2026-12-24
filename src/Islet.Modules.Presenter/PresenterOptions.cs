// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>
/// The choices, in <c>presenter.json</c>. Never changed in place: the tools read them on a
/// thread of their own while the page changes them on another.
/// </summary>
internal sealed record PresenterOptions
{
    /// <summary>Seen on a white page and on a dark one, and told apart by somebody who does not see red and green.</summary>
    internal static readonly string[] Colours = ["#E5383B", "#FFC300", "#2BB673", "#2F80ED", "#FFFFFF", "#16151B"];

    internal static readonly double[] Weights = [3, 6, 12];

    internal static readonly double[] Levels = [1.5, 2, 3, 4];

    internal static readonly double[] Amounts = [0.3, 0.5, 0.65, 0.8];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static string FilePath => Path.Combine(Log.Directory, "presenter.json");

    public string Colour { get; init; } = Colours[0];

    public double Weight { get; init; } = Weights[1];

    /// <summary>How many times larger things are at first. The wheel changes it.</summary>
    public double ZoomLevel { get; init; } = 2;

    public double DimAmount { get; init; } = 0.5;

    public bool RingRoundPointer { get; init; } = true;

    public bool RingOnClicks { get; init; } = true;

    /// <summary>The toolbar is on the screen, and in no copy of it.</summary>
    public bool ToolbarLeftOutOfCaptures { get; init; } = true;

    internal Color Ink => TryColour(Colour, out var colour) ? colour : Colors.Red;

    internal static bool TryColour(string? text, out Color colour)
    {
        colour = default;
        if (text is not { Length: 7 } || text[0] != '#' ||
            !int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        colour = Color.FromRgb((byte)(number >> 16), (byte)(number >> 8), (byte)number);
        return true;
    }

    internal static PresenterOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new PresenterOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"presenter: settings unreadable ({ex.GetType().Name}), using defaults");
            return new PresenterOptions();
        }
    }

    /// <summary>The file may have been written by hand. Nothing in it can make a screen that cannot be used.</summary>
    internal static PresenterOptions Parse(string text)
    {
        var read = JsonSerializer.Deserialize<PresenterOptions>(text, Json) ?? new PresenterOptions();
        return read with
        {
            Colour = TryColour(read.Colour, out _) ? read.Colour : Colours[0],
            Weight = Math.Clamp(read.Weight, 1, 40),
            ZoomLevel = Math.Clamp(read.ZoomLevel, 1.25, ZoomView.Highest),
            DimAmount = Math.Clamp(read.DimAmount, 0.1, DimSheet.Darkest),
        };
    }

    internal void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"presenter: settings not saved ({ex.GetType().Name})");
        }
    }
}
