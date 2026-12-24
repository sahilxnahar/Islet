// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Islet.Core;

namespace Islet.Modules.EyeBreaks.Tests;

/// <summary>
/// Headless checks for the eye breaks. Safe to run while Islet is live: the clock and Windows
/// are pretend ones, and nothing is put on a screen.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        Directory.CreateDirectory(Log.Directory);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        Run(CountingChecks);
        Run(AwayChecks);
        Run(WaitingChecks);
        Run(AnswerChecks);
        Run(LongChecks);
        Run(WindowsChecks);
        Run(OptionChecks);
        Run(ModuleChecks);
        Run(CommandChecks);
        Run(PageChecks);
        Run(NoticeChecks);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
        var began = Stopwatch.GetTimestamp();
        Console.WriteLine(section.Method.Name);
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
