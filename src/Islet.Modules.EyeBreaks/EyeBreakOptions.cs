// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.EyeBreaks;

internal enum Way
{
    /// <summary>A small notice in the corner.</summary>
    Notice = 0,

    /// <summary>The same, and the screens go softly darker for as long as it is there.</summary>
    Dim,
}

/// <summary>The choices, in <c>eye-breaks.json</c>.</summary>
internal sealed record EyeBreakOptions
{
    internal static readonly int[] EveryChoices = [10, 15, 20, 30, 45, 60];

    internal static readonly int[] SecondsChoices = [10, 20, 30, 60];

    internal static readonly int[] LongEveryChoices = [45, 60, 90, 120];

    internal static readonly int[] LongMinutesChoices = [2, 5, 10, 15];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<Way>() },
    };

    internal static string FilePath => Path.Combine(Log.Directory, "eye-breaks.json");

    public int EveryMinutes { get; init; } = 20;

    public int Seconds { get; init; } = 20;

    public bool LongBreaks { get; init; }

    public int LongEveryMinutes { get; init; } = 60;

    public int LongMinutes { get; init; } = 5;

    public Way Way { get; init; }

    internal static EyeBreakOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new EyeBreakOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"eye breaks: settings unreadable ({ex.GetType().Name}), using defaults");
            return new EyeBreakOptions();
        }
    }

    /// <summary>The file may have been written by hand. Nothing in it can make a break that never ends or never stops coming.</summary>
    internal static EyeBreakOptions Parse(string text)
    {
        var read = JsonSerializer.Deserialize<EyeBreakOptions>(text, Json) ?? new EyeBreakOptions();
        return read with
        {
            EveryMinutes = Math.Clamp(read.EveryMinutes, 5, 240),
            Seconds = Math.Clamp(read.Seconds, 5, 120),
            LongEveryMinutes = Math.Clamp(read.LongEveryMinutes, 20, 480),
            LongMinutes = Math.Clamp(read.LongMinutes, 1, 30),
            Way = Enum.IsDefined(read.Way) ? read.Way : Way.Notice,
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
            Log.Write($"eye breaks: settings not saved ({ex.GetType().Name})");
        }
    }
}
