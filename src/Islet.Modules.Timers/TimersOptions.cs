// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Timers;

internal enum SoundChoice
{
    None,
    Once,
    Repeat,
}

/// <summary>
/// The choices, in <c>timers.json</c>. The timers and reminders themselves are in a file of
/// their own, because a choice can travel in a backup and what somebody wrote should not.
/// </summary>
internal sealed class TimersOptions
{
    internal static readonly int[] SnoozeChoices = [1, 5, 10, 15, 30, 60];

    /// <summary>The lengths with a button, in minutes.</summary>
    internal static readonly int[] Quick = [5, 10, 25];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<SoundChoice>() },
    };

    internal static string FilePath => Path.Combine(Log.Directory, "timers.json");

    public SoundChoice Sound { get; set; } = SoundChoice.Once;

    /// <summary>Whether the sound is played while Do Not Disturb is on. The notice is shown either way.</summary>
    public bool SoundWhenQuiet { get; set; }

    public int SnoozeMinutes { get; set; } = 5;

    [JsonIgnore]
    internal TimeSpan Snooze => TimeSpan.FromMinutes(SnoozeMinutes);

    internal static TimersOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new TimersOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"timers: settings unreadable ({ex.GetType().Name}), using defaults");
            return new TimersOptions();
        }
    }

    internal static TimersOptions Parse(string text)
    {
        var options = JsonSerializer.Deserialize<TimersOptions>(text, Json) ?? new TimersOptions();
        if (!Enum.IsDefined(options.Sound)) options.Sound = SoundChoice.Once;
        options.SnoozeMinutes = Math.Clamp(options.SnoozeMinutes, 1, 24 * 60);
        return options;
    }

    internal void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"timers: settings not saved ({ex.GetType().Name})");
        }
    }
}
