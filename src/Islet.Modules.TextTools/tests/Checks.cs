// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.TextTools.Tests;

/// <summary>Headless checks for the Text Tools module. Safe to run while Islet is live and while somebody is typing.</summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;
    private static Process? _own;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");

        // The half with a real clipboard, in a process that has one to itself.
        if (args is ["--clipboard"])
        {
            Run(ClipboardChecks);
            return _failed == 0 ? 0 : 1;
        }

        // It mostly waits, so it does that while the others run.
        _own = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--clipboard") { RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true })!;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        foreach (var section in (Action[])[CaseChecks, SpaceChecks, CountChecks, LinkChecks, ActionChecks, OptionChecks, ReadingChecks, CopyingChecks, ReplacingChecks,
            KeyChecks, PlaceChecks, BarChecks, SentenceChecks, VoiceChecks, ReaderChecks, ModuleChecks, PageChecks, OwnClipboard]) Run(section);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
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
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok || saw is null ? "" : $"  ({saw})")}");
    }

    private static void Is<T>(string what, T saw, T wanted) => Check(what, EqualityComparer<T>.Default.Equals(saw, wanted), $"{saw} and not {wanted}");

    private static T Wait<T>(Task<T> task)
    {
        Until(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private static void Until(Func<bool> done)
    {
        var began = Stopwatch.GetTimestamp();
        while (!done())
        {
            if (Stopwatch.GetElapsedTime(began).TotalSeconds > 20) throw new TimeoutException("It never happened");
            Pump();
            Thread.Sleep(1);
        }

        Pump();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

    /// <summary>In a window station of its own, which is what has a clipboard. Nobody else can see it, and it cannot see yours.</summary>
    private static void OwnClipboard()
    {
        using var process = _own!;
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        foreach (var line in said.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("  ok", StringComparison.Ordinal)) _passed++;
            else if (line.StartsWith("  FAIL", StringComparison.Ordinal)) _failed++;
            Console.WriteLine(line.TrimEnd());
        }

        Check("the part with a clipboard ran to its end", process.ExitCode == 0 && said.Contains("ClipboardChecks", StringComparison.Ordinal), $"{process.ExitCode}");
        Check("nothing that was selected or read is in the log", !System.IO.File.Exists(System.IO.Path.Combine(Log.Directory, "log.txt")) || !System.IO.File.ReadAllText(System.IO.Path.Combine(Log.Directory, "log.txt")).Contains("SECRET", StringComparison.Ordinal));
    }
}
