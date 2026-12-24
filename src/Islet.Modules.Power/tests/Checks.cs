// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Islet.Modules.Power.Tests;

/// <summary>
/// Headless checks for the Power module. Safe to run while Islet is live: the laptop in
/// them is a pretend one, and the real settings are never read.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        Run(BatteryModeChecks);
        Run(ByHandChecks);
        Run(GameModeChecks);
        Run(KilledChecks);
        Run(MuddleChecks);
        Run(CableChecks);
        Run(PauserChecks);
        Run(ThemeTimeChecks);
        Run(ThemeScheduleChecks);
        Run(OptionsChecks);
        Run(ModuleChecks);
        Run(PageChecks);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
        var began = Stopwatch.GetTimestamp();
        section();
        Console.WriteLine($"        ({Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s)");
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (ok) _passed++;
        else _failed++;

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok || saw is null ? "" : $"  — saw: {saw}")}");
    }
}
