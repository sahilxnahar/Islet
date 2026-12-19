// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Modules.Alerts;

/// <summary>
/// This module's settings, in <c>%APPDATA%\Islet\alerts-settings.json</c>.
///
/// Its own file rather than a corner of Islet.Core's shared settings, for the same
/// reason tray tidy has one: five rules with a threshold and a duration each is a
/// shape nobody else in the suite needs to carry, and a module ought to be able to
/// grow a sixth rule without every other module's settings file changing.
/// </summary>
internal sealed class AlertOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "alerts-settings.json");

    /// <summary>The five rules, each with its own switch, threshold and duration.</summary>
    public RuleSet Rules { get; set; } = new();

    /// <summary>
    /// How often the sensors are read, in seconds.
    ///
    /// Not a user setting, and deliberately not on the settings page. Every rule here
    /// is measured in minutes, so sampling faster buys nothing but battery, and
    /// sampling slower than <see cref="AlertEngine.MaxSampleGap"/> would make every
    /// streak look discontinuous and nothing would ever fire. It lives in the file so
    /// that a developer chasing a problem can change it without a rebuild.
    /// </summary>
    public int SampleSeconds { get; set; } = 5;

    internal static AlertOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AlertOptions();

            var text = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<AlertOptions>(text, Json) ?? new AlertOptions();

            // A hand-edited file should not be able to turn the module into a busy
            // loop or into something that never fires.
            loaded.SampleSeconds = Math.Clamp(loaded.SampleSeconds, 1, 30);
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Core.Log.Write($"alerts: settings unreadable ({ex.GetType().Name}), using defaults");
            return new AlertOptions();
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
            Core.Log.Write($"alerts: settings not saved ({ex.GetType().Name})");
        }
    }
}
