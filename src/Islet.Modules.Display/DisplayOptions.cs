// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Modules.Display;

/// <summary>
/// This module's settings, in <c>%APPDATA%\Islet\display-settings.json</c>.
///
/// Its own file rather than Islet.Core's shared one: the interesting part is a
/// record per screen, keyed by a stable id, and a growing dictionary of monitors
/// somebody once plugged in does not belong in the app's general settings.
/// </summary>
internal sealed class DisplayOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "display-settings.json");

    /// <summary>
    /// Whether to put each screen back where it was last left, when Islet starts
    /// and when a monitor is plugged in.
    ///
    /// Off by default, and the reason matters: a person who has never opened this
    /// page should not find their screens changing brightness at sign-in because
    /// Islet remembered something they did once. Switching it on is an explicit
    /// choice to have it managed.
    /// </summary>
    public bool RestoreOnStart { get; set; }

    /// <summary>
    /// Allows the software sheet to dim below what the hardware will do. Off by
    /// default: the hardware route is honest and this one is not, so it is opt-in
    /// per screen rather than something that happens behind a slider.
    /// </summary>
    public Dictionary<string, ScreenSetting> Screens { get; set; } = [];

    internal ScreenSetting For(string screenId)
    {
        if (Screens.TryGetValue(screenId, out var existing)) return existing;

        var fresh = new ScreenSetting();
        Screens[screenId] = fresh;
        return fresh;
    }

    internal static DisplayOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new DisplayOptions();

            var text = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<DisplayOptions>(text, Json) ?? new DisplayOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Core.Log.Write($"display: settings unreadable ({ex.GetType().Name}), using defaults");
            return new DisplayOptions();
        }
    }

    internal void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Write($"display: settings not saved ({ex.GetType().Name})");
        }
    }
}

/// <summary>What one screen was last set to.</summary>
internal sealed class ScreenSetting
{
    /// <summary>A human-readable note of which monitor this was, for the file only.</summary>
    public string? Label { get; set; }

    /// <summary>Hardware brightness, 0-100, or null when it was never set.</summary>
    public int? Brightness { get; set; }

    /// <summary>Software dimming, 0-1, where 0 is off.</summary>
    public double Dim { get; set; }
}
