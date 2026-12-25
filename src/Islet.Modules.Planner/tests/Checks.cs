// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Islet.Modules.Planner.Tests;

/// <summary>
/// Headless checks for the Planner. Safe to run while Islet is live: the clock and the monitors
/// are pretend ones, no window is shown, and the real to-dos and notes are never read.
/// </summary>
internal static partial class Checks
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time");
    private static readonly TimeZoneInfo Kolkata = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");

    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        Run(SentenceChecks);
        Run(DoubtChecks);
        Run(RegionChecks);
        Run(RoundTripChecks);
        Run(RepeatChecks);
        Run(ListChecks);
        Run(DueChecks);
        Run(SleepChecks);
        Run(DaylightChecks);
        Run(UndoChecks);
        Run(FileChecks);
        Run(NoteChecks);
        Run(PlaceChecks);
        Run(CalendarChecks);
        Run(ModuleChecks);
        Run(PageChecks);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
        Console.WriteLine();
        Console.WriteLine(section.Method.Name);
        var began = Stopwatch.GetTimestamp();
        try
        {
            section();
        }
        catch (Exception ex)
        {
            Check($"{section.Method.Name} ran to the end", false, ex.ToString());
        }

        Console.WriteLine($"        ({Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s)");
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (ok) _passed++;
        else _failed++;

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok || saw is null ? "" : $"  — saw: {saw}")}");
    }

    private static void Same(string what, string expected, string saw) => Check($"{what}: {expected}", expected == saw, saw);
}
