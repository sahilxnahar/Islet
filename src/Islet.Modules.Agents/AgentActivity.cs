// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Agents;

/// <summary>
/// Whether an agent looks busy, and how to say so without overclaiming.
///
/// This is a proxy and the module says so on screen, in those words. What is
/// actually being measured is how much processor time the process used over the
/// last few seconds. An agent thinking hard, writing files or running a build uses
/// a lot; one waiting on a reply from a server, or waiting on you, uses almost
/// none. That correlation is good enough to answer "is anything happening" at a
/// glance and it is not good enough to be called knowing what the agent is doing —
/// an agent blocked on a slow network call is working and reads as idle here.
///
/// The alternative would be to look at what the agent is actually doing: its
/// transcript, its log file, its arguments. That is deliberately not done anywhere
/// in this module, so a crude proxy is the honest ceiling and this is it.
/// </summary>
internal static class AgentActivity
{
    /// <summary>
    /// Per cent of one core, averaged over the sampling window, above which a
    /// process is called busy.
    ///
    /// Three per cent. An idle agent sitting on a prompt is a process doing
    /// essentially nothing — a timer tick and a read that is blocked — and
    /// measures well under one per cent. A terminal redrawing a spinner is the
    /// case that pushes it up, which is why the line is not at zero.
    /// </summary>
    internal const double BusyPercent = 3.0;

    /// <summary>
    /// How long a window the average is taken over. Shorter than this and a
    /// garbage collection reads as work; much longer and the page stops keeping up
    /// with an agent that has just started.
    /// </summary>
    internal static readonly TimeSpan Window = TimeSpan.FromSeconds(4);

    internal static bool IsBusy(double cpuPercentOfOneCore) =>
        !double.IsNaN(cpuPercentOfOneCore) && cpuPercentOfOneCore >= BusyPercent;

    /// <summary>
    /// Processor time used over an interval, as a percentage of one core.
    ///
    /// Of one core, not of the machine: "40%" meaning "most of a core" is what
    /// somebody watching a single-threaded agent expects to see, and dividing by
    /// the core count would turn a busy agent on a sixteen-core desktop into 2.5%
    /// and call it idle.
    /// </summary>
    internal static double PercentOfOneCore(TimeSpan used, TimeSpan over)
    {
        if (over <= TimeSpan.Zero) return 0;
        if (used < TimeSpan.Zero) return 0;

        var percent = used.TotalMilliseconds / over.TotalMilliseconds * 100.0;

        // A process can genuinely use more than one core's worth. The reading is
        // capped for display rather than clamped in the arithmetic, because "1600%"
        // in a narrow column is noise and the answer that matters — it is busy —
        // survives the cap.
        return Math.Clamp(percent, 0, 999);
    }

    /// <summary>How long it has been running, in the shortest form that is still clear.</summary>
    internal static string Elapsed(TimeSpan since)
    {
        if (since < TimeSpan.Zero) since = TimeSpan.Zero;

        if (since.TotalMinutes < 1) return ((int)since.TotalSeconds).ToString(CultureInfo.CurrentCulture) + "s";
        if (since.TotalHours < 1) return ((int)since.TotalMinutes).ToString(CultureInfo.CurrentCulture) + "m";

        if (since.TotalDays < 1)
        {
            var hours = (int)since.TotalHours;
            var minutes = since.Minutes;
            return hours.ToString(CultureInfo.CurrentCulture) + "h " +
                   minutes.ToString(CultureInfo.CurrentCulture) + "m";
        }

        return ((int)since.TotalDays).ToString(CultureInfo.CurrentCulture) + "d " +
               since.Hours.ToString(CultureInfo.CurrentCulture) + "h";
    }

    /// <summary>Bytes as the page shows them.</summary>
    internal static string Memory(long bytes)
    {
        if (bytes <= 0) return "—";

        double value = bytes;
        string[] units = ["B", "KB", "MB", "GB"];
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString(unit <= 1 ? "0" : "0.#", CultureInfo.CurrentCulture) + " " + units[unit];
    }

    /// <summary>
    /// A processor reading, as the page prints it.
    ///
    /// A decimal place below ten per cent, and this is not fussiness. Rounding to
    /// whole numbers put two rows next to each other on a real scan reading
    /// "cpu 3%, idle" and "cpu 3%, LOOKS BUSY" — 2.6 and 3.0, both printed as 3,
    /// the badge correct and the number apparently contradicting it. Everything
    /// interesting about this proxy happens between one and five per cent, so that
    /// is exactly the range where a whole number is not enough to read by. Above
    /// ten the decimal is noise and is dropped.
    /// </summary>
    internal static string Cpu(double percent) =>
        percent < 0.5
            ? "<1%"
            : percent < 10.0
                ? percent.ToString("0.0", CultureInfo.CurrentCulture) + "%"
                : percent.ToString("0", CultureInfo.CurrentCulture) + "%";
}
