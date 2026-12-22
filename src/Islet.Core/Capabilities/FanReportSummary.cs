// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;

namespace Islet.Core;

/// <summary>
/// The three things worth keeping from the elevated fan probe's report.
///
/// The report is a page of prose written for a person to read, and it is the only
/// durable evidence about this board's fans that survives Islet being restarted:
/// the live readings need the helper to be running, and the helper needs a UAC
/// prompt. So when nobody has accepted that prompt this session, the last run's
/// report is still worth something — in particular it is where the answer "HP's
/// fan sensor classes exist on this board and have no instances in them" is
/// written down.
/// </summary>
/// <param name="RunAt">When the probe last ran, in local time, or null if the line was not found.</param>
/// <param name="Elevated">Whether that run actually had administrator.</param>
/// <param name="VendorFanSensors">
/// Whether the vendor's WMI fan sensor class had any instances. False on this board,
/// and false is the interesting answer: it is why the fan readings fall back to a
/// raw BIOS opcode in the first place.
/// </param>
public sealed record FanReportSummary(DateTime? RunAt, bool? Elevated, bool? VendorFanSensors)
{
    public static FanReportSummary Nothing { get; } = new(null, null, null);

    private const string RunAtPrefix = "Run at ";
    private const string ElevatedPrefix = "Elevated:";
    private const string SensorHeading = "HP BIOS numeric sensors";

    /// <summary>
    /// Pull the three facts out of the report's text.
    ///
    /// Pure, and tolerant: it is reading a human-readable report written by another
    /// executable, so every line it wants may be missing, reworded or in a different
    /// order, and a missing line is null rather than an exception or a false.
    /// </summary>
    public static FanReportSummary Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Nothing;

        DateTime? runAt = null;
        bool? elevated = null;
        bool? sensors = null;
        var insideSensorSection = false;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();

            if (line.StartsWith(RunAtPrefix, StringComparison.Ordinal))
            {
                var when = line[RunAtPrefix.Length..].Trim();
                if (DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    runAt = parsed;
                continue;
            }

            if (line.StartsWith(ElevatedPrefix, StringComparison.Ordinal))
            {
                var value = line[ElevatedPrefix.Length..].Trim();
                if (bool.TryParse(value, out var yes)) elevated = yes;
                continue;
            }

            if (line.StartsWith(SensorHeading, StringComparison.OrdinalIgnoreCase))
            {
                insideSensorSection = true;
                continue;
            }

            if (!insideSensorSection) continue;

            // The underline under the heading, then the body, then a blank line.
            if (line.Length == 0) { insideSensorSection = false; continue; }
            if (line.StartsWith('-')) continue;

            // "the class exists but has no instances on this board", or "none".
            sensors = !line.Contains("no instances", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(line, "none", StringComparison.OrdinalIgnoreCase);
            insideSensorSection = false;
        }

        return new FanReportSummary(runAt, elevated, sensors);
    }

    /// <summary>The half-sentence the "This machine" page appends. Empty when there is nothing to add.</summary>
    public string Describe()
    {
        if (RunAt is not { } when) return string.Empty;

        var sensors = VendorFanSensors switch
        {
            false => " It found the vendor's fan sensor class present but empty.",
            true => " It found instances in the vendor's fan sensor class.",
            _ => string.Empty,
        };

        return $" The elevated probe last ran on {when:d MMMM yyyy}.{sensors}";
    }
}
