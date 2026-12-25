// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using Islet.Core;
using Islet.Modules.Usage;

namespace Islet.Modules.FocusGuard;

/// <summary>What somebody chose. Which of the programs was opened, and when, is not kept anywhere.</summary>
internal sealed record FocusGuardOptions
{
    internal const int Shortest = 5;
    internal const int Longest = 480;

    /// <summary>More than this and it is a list of what is allowed that somebody wants.</summary>
    internal const int MostPrograms = 60;

    internal static readonly int[] MinutesChoices = [15, 25, 45, 60, 90, 120];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static string FilePath => Path.Combine(Log.Directory, "focus-guard.json");

    /// <summary>The ones that distract: a file name such as discord.exe, and what the program calls itself.</summary>
    public IReadOnlyList<ProgramId> Programs { get; init; } = [];

    /// <summary>Put one away as soon as it comes to the front, and say so, instead of asking.</summary>
    public bool Strict { get; init; }

    /// <summary>How long a block started here is.</summary>
    public int Minutes { get; init; } = 25;

    internal bool Has(string key) => Programs.Any(p => p.Key == key);

    /// <summary>Unchanged for a part of Windows, for Islet, and for one that is in it already.</summary>
    internal FocusGuardOptions With(ProgramId program) =>
        Surfaces.IsOffLimits(program.Key) || Has(program.Key) || Programs.Count >= MostPrograms ? this
            : this with { Programs = [.. Programs.Append(program).OrderBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)] };

    internal FocusGuardOptions Without(string key) => this with { Programs = [.. Programs.Where(p => p.Key != key)] };

    internal static FocusGuardOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new FocusGuardOptions();
        }
        catch (JsonException)
        {
            // A list somebody made is worth keeping, even one that has to be read by eye.
            KeepAside();
            return new FocusGuardOptions();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"focus guard: settings unreadable ({ex.GetType().Name}), using defaults");
            return new FocusGuardOptions();
        }
    }

    private static void KeepAside()
    {
        try
        {
            File.Copy(FilePath, FilePath + ".unreadable", overwrite: true);
            Log.Write("focus guard: settings damaged and kept aside, using defaults");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"focus guard: settings damaged and not kept aside ({ex.GetType().Name}), using defaults");
        }
    }

    /// <summary>The file may have been written by hand. Nothing in it can put a part of Windows on the list.</summary>
    internal static FocusGuardOptions Parse(string text)
    {
        var read = JsonSerializer.Deserialize<FocusGuardOptions>(text, Json) ?? new FocusGuardOptions();
        var kept = new FocusGuardOptions { Strict = read.Strict, Minutes = Math.Clamp(read.Minutes, Shortest, Longest) };
        foreach (var program in read.Programs ?? [])
        {
            if (ProgramNames.KeyOf(program.Key) is { } key && key.EndsWith(".exe", StringComparison.Ordinal))
                kept = kept.With(new ProgramId(key, ProgramNames.Tidy(program.Name, key)));
        }

        return kept;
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
            Log.Write($"focus guard: settings not saved ({ex.GetType().Name})");
            return false;
        }
    }
}
