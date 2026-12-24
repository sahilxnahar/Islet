// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;

namespace Islet.Modules.Automations.Tests;

/// <summary>
/// Headless checks for the Automations module. Safe to run while Islet is live: the PC, the
/// other modules and whatever opens things are pretend ones, and the real rules are never read.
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

        Action[] sections =
        [
            NothingChecks, CableChecks, BatteryChecks, AppChecks, TimeChecks,
            TimeZoneChecks, LockAndWakeChecks, IdleChecks, ThingChecks, WifiChecks,
            IsletStartsChecks, ConditionChecks, StepChecks, WindowChecks, LoopChecks,
            MissingChecks, ConfirmChecks, TwoWayChecks, OpenChecks, ApprovalChecks,
            FileChecks, ModuleChecks, OtherModulesSourceChecks, WordingChecks, PageChecks,
            PickerChecks, EditorChecks,
        ];

        // "2/3" for the second third of them, so that they can be run side by side. Each run has
        // a data folder of its own.
        var (part, parts) = args is [{ Length: 3 } which] && which[1] == '/' ? (which[0] - '0', which[2] - '0') : (1, 1);
        for (var i = part - 1; i < sections.Length; i += parts) Run(sections[i]);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
        var began = Stopwatch.GetTimestamp();
        Console.WriteLine();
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

    private static void Is<T>(string what, T saw, T wanted) => Check(what, EqualityComparer<T>.Default.Equals(saw, wanted), $"{saw}, wanted {wanted}");

    /// <summary>Lets everything that was put off happen.</summary>
    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static bool PumpUntil(Func<bool> so)
    {
        for (var began = Stopwatch.GetTimestamp(); !so(); Thread.Sleep(5))
        {
            if (Stopwatch.GetElapsedTime(began).TotalSeconds > 20) return false;
            Pump();
        }

        return true;
    }

    /// <summary>The folder src, from wherever this was built.</summary>
    private static string? SourceFolder()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (Directory.Exists(Path.Combine(at.FullName, "src", "Islet.Core"))) return Path.Combine(at.FullName, "src");
        return null;
    }
}
