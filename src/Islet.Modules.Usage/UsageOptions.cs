// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Usage;

/// <summary>
/// The choices, in <c>usage.json</c>. No program is named in it: it is plain text and goes in
/// a backup. What names one is in <see cref="Choices"/>.
/// </summary>
internal sealed class UsageOptions
{
    internal static readonly int[] KeepChoices = [7, 30, 90, 365];
    internal static readonly int[] AwayChoices = [2, 5, 10, 15];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static string FilePath => Path.Combine(Log.Directory, "usage.json");

    public int KeepDays { get; set; } = 30;

    /// <summary>Without a key or the mouse for this long, nobody is there.</summary>
    public int AwayMinutes { get; set; } = 5;

    /// <summary>Counts a film or a call with nobody touching anything.</summary>
    public bool CountWhileScreenHeldOn { get; set; }

    /// <summary>Lasts through a restart. A pause that ended by itself would write down what somebody paused it for.</summary>
    public bool Paused { get; set; }

    [JsonIgnore]
    internal TimeSpan AwayAfter => TimeSpan.FromMinutes(AwayMinutes);

    internal static UsageOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new UsageOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"usage: settings unreadable ({ex.GetType().Name}), paused until somebody looks");

            // It may have said to pause.
            return new UsageOptions { Paused = true };
        }
    }

    internal static UsageOptions Parse(string text)
    {
        var options = JsonSerializer.Deserialize<UsageOptions>(text) ?? new UsageOptions();
        options.KeepDays = Math.Clamp(options.KeepDays, 1, 3650);
        options.AwayMinutes = Math.Clamp(options.AwayMinutes, 1, 60);
        return options;
    }

    internal bool Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"usage: settings not saved ({ex.GetType().Name})");
            return false;
        }
    }
}
