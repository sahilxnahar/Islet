// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Network;

/// <summary>
/// The last few speed tests, kept in <c>network.json</c> beside Islet's other settings.
///
/// <para><b>What is in the file.</b> A time, and the figures the test measured. Nothing
/// about the network it ran on — no name, no address, no access point — because a list of
/// "where this laptop was and how fast it was there" is a history of somebody's movements,
/// and a speed test does not need one to be useful. The list is short on purpose and the
/// page has a button that empties it.</para>
///
/// <para>Nothing reads or writes this file unless a test has been run or the page is open.</para>
/// </summary>
internal sealed class Results
{
    /// <summary>
    /// Enough to see whether the line is behaving differently from last week, and few
    /// enough that the file never becomes a record worth stealing.
    /// </summary>
    internal const int Keep = 10;

    /// <summary>Written out here, where the check that every data file is listed in DataFiles.cs looks.</summary>
    internal static string FilePath => Path.Combine(Log.Directory, "network.json");

    private static readonly JsonSerializerOptions Shape = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Public, and on an internal class, because System.Text.Json reads public properties
    /// and silently writes <c>{}</c> for anything else — which is how a file of runs can
    /// look saved and come back empty.
    /// </summary>
    public List<Stored> Runs { get; set; } = [];

    /// <summary>One run as it sits in the file. A flat shape, so an older file still reads.</summary>
    public sealed class Stored
    {
        public DateTime TakenUtc { get; set; }
        public double? DownMbps { get; set; }
        public double? UpMbps { get; set; }
        public double? LatencyMs { get; set; }
        public double? JitterMs { get; set; }
        public long BytesUsed { get; set; }
    }

    internal static Results Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new Results();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write($"network: could not read network.json: {ex.Message}");
            return new Results();
        }
    }

    /// <summary>Pure, so a half-written or hand-edited file can be checked without one.</summary>
    internal static Results Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new Results();

        try
        {
            var read = JsonSerializer.Deserialize<Results>(text, Shape);
            if (read is null) return new Results();

            // A file with a hundred runs in it, however it got there, is trimmed on read
            // rather than kept and quietly grown.
            read.Runs = (read.Runs ?? [])
                .Where(r => r is not null && r.TakenUtc != default)
                .OrderByDescending(r => r.TakenUtc)
                .Take(Keep)
                .ToList();

            return read;
        }
        catch (JsonException ex)
        {
            Log.Write($"network: network.json did not parse: {ex.Message}");
            return new Results();
        }
    }

    internal void Add(SpeedResult result)
    {
        Runs.Insert(0, new Stored
        {
            TakenUtc = result.TakenUtc,
            DownMbps = result.DownMbps,
            UpMbps = result.UpMbps,
            LatencyMs = result.LatencyMs,
            JitterMs = result.JitterMs,
            BytesUsed = result.BytesUsed,
        });

        if (Runs.Count > Keep) Runs.RemoveRange(Keep, Runs.Count - Keep);
    }

    internal void Clear() => Runs.Clear();

    internal void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);

            if (Runs.Count == 0)
            {
                // Clearing the list deletes the file. Leaving an empty one behind would
                // mean the clear button only looked like it had worked.
                if (File.Exists(FilePath)) File.Delete(FilePath);
                return;
            }

            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Shape));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"network: could not write network.json: {ex.Message}");
        }
    }
}
