// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Islet.Modules.Timers.Tests;

/// <summary>
/// Headless checks for the Timers module. Safe to run while Islet is live: the clock is a
/// pretend one, there is no window and no sound, and the real reminders are never read.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        Run(LengthChecks);
        Run(TypedChecks);
        Run(CountdownChecks);
        Run(StopwatchChecks);
        Run(ReminderChecks);
        Run(DaylightChecks);
        Run(TravelChecks);
        Run(RestartChecks);
        Run(MuddleChecks);
        Run(FileChecks);
        Run(ModuleChecks);
        Run(PageChecks);
        Run(IslandChecks);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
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
}
