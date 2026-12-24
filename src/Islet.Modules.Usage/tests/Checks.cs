// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Islet.Modules.Usage.Tests;

/// <summary>
/// Headless checks for the Usage module. Safe to run while Islet is live: the computer is a
/// pretend one, no window is shown, and nothing about the real one is looked at.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // Given names, only those: halves can be run side by side, each with a folder of its own.
        Action[] all = [CountingChecks, AwayChecks, AbsenceChecks, MidnightChecks, RandomChecks, SavingChecks, LimitChecks, NameChecks, PrivacyChecks, ForgettingChecks, ModuleChecks, PageChecks];
        foreach (var section in all)
        {
            if (args.Length == 0 || args.Contains(section.Method.Name)) Run(section);
        }

        // Nothing run is not everything passed.
        var unknown = args.Except(all.Select(a => a.Method.Name)).ToList();
        if (unknown.Count > 0) Check("every name given is a section", false, string.Join(' ', unknown));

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
