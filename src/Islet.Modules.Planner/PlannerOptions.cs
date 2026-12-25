// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Planner;

/// <summary>
/// The choices, in <c>planner.json</c>. The to-dos and the notes have files of their own,
/// because a choice can travel in a backup and what somebody wrote should not.
/// </summary>
internal sealed class PlannerOptions
{
    private const int MostFiles = 12;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static string FilePath => Path.Combine(Log.Directory, "planner.json");

    /// <summary>When a to-do with a day and no time is said, in minutes after midnight. Null for never.</summary>
    public int? MorningMinutes { get; set; } = 9 * 60;

    /// <summary>Whether something due makes a sound. Off: a to-do is not an alarm.</summary>
    public bool Sound { get; set; }

    /// <summary>The calendar files somebody picked, by their whole names. They are only ever read.</summary>
    public List<string> Calendars { get; set; } = [];

    /// <summary>False when the notes have been put out of sight.</summary>
    public bool NotesShown { get; set; } = true;

    [JsonIgnore]
    internal TimeOnly? Morning => MorningMinutes is { } minutes ? TimeOnly.MinValue.AddMinutes(minutes) : null;

    internal static PlannerOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new PlannerOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"planner: settings unreadable ({ex.GetType().Name}), using defaults");
            return new PlannerOptions();
        }
    }

    internal static PlannerOptions Parse(string text)
    {
        var options = JsonSerializer.Deserialize<PlannerOptions>(text, Json) ?? new PlannerOptions();
        if (options.MorningMinutes is { } minutes) options.MorningMinutes = Math.Clamp(minutes, 0, (24 * 60) - 1);
        options.Calendars = [.. (options.Calendars ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).Take(MostFiles)];
        return options;
    }

    internal bool CanAddCalendar => Calendars.Count < MostFiles;

    internal bool Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"planner: settings not saved ({ex.GetType().Name})");
            return false;
        }
    }
}
