// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Power;

/// <summary>
/// The settings, in <c>%APPDATA%\Islet\power.json</c>. Both parts are off until somebody
/// switches them on.
/// </summary>
internal sealed class PowerOptions
{
    /// <summary>Lower than this and some panels are too dark to find the way back.</summary>
    internal const int MinBrightness = 10;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static string FilePath => Path.Combine(Log.Directory, "power.json");

    // ---- battery mode ----

    public bool BatteryMode { get; set; }

    public bool LowerBrightness { get; set; } = true;

    /// <summary>Percent.</summary>
    public int Brightness { get; set; } = 50;

    public bool ChangePlan { get; set; }

    public Guid? Plan { get; set; }

    /// <summary>The ids of the modules to stop.</summary>
    public List<string> PauseModules { get; set; } = [];

    // ---- dark theme by time ----

    public bool ThemeByTime { get; set; }

    public TimeOnly LightAt { get; set; } = new(7, 0);

    public TimeOnly DarkAt { get; set; } = new(19, 0);

    /// <summary>
    /// The scheduled change that was dealt with last. What tells a change nobody has made
    /// yet from one that somebody has since undone by hand, including across a restart.
    /// </summary>
    public DateTime? ThemeHandledUtc { get; set; }

    /// <summary>Whether battery mode has anything at all to do.</summary>
    internal bool AnythingTicked => LowerBrightness || WantedPlan is not null || PauseModules.Count > 0;

    internal Guid? WantedPlan => ChangePlan ? Plan : null;

    internal static PowerOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new PowerOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"power: settings unreadable ({ex.GetType().Name}), using defaults");
            return new PowerOptions();
        }
    }

    internal static PowerOptions Parse(string text)
    {
        var options = JsonSerializer.Deserialize<PowerOptions>(text, Json) ?? new PowerOptions();
        options.Clamp();
        return options;
    }

    internal string ToJson() => JsonSerializer.Serialize(this, Json);

    private void Clamp()
    {
        Brightness = Math.Clamp(Brightness, MinBrightness, 100);

        // A hand-edited null is legal JSON and would otherwise be a crash later.
        PauseModules = [.. (PauseModules ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)];

        LightAt = new TimeOnly(LightAt.Hour, LightAt.Minute);
        DarkAt = new TimeOnly(DarkAt.Hour, DarkAt.Minute);

        if (ThemeHandledUtc is { } handled)
        {
            ThemeHandledUtc = handled.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(handled, DateTimeKind.Utc)
                : handled.ToUniversalTime();
        }
    }

    internal void Save()
    {
        try
        {
            Clamp();
            AtomicFile.WriteAllText(FilePath, ToJson());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"power: settings not saved ({ex.GetType().Name})");
        }
    }
}
