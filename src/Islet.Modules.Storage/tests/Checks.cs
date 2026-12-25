// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Storage.Tests;

/// <summary>
/// Headless checks for Storage and memory. Safe to run while Islet is live: every folder is one
/// that was made here, and the Recycle Bin and the programs are pretend ones.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    /// <summary>A folder of our own, gone at the end with the throwaway data folder it is in.</summary>
    /// <remarks>By its real path: GitHub's machines have a short name in the one to their temporary folder.</remarks>
    private static string Folder { get; } = Disk.RealPath(Directory.CreateDirectory(Path.Combine(Log.Directory, "files")).FullName)!;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // As it is inside a WPF application, where everything here is called from.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        Action[] sections =
        [
            SumChecks, LinkChecks, SecondNameChecks, SqueezedChecks, LockedChecks, LongPathChecks, OnlineChecks, StopChecks, FloorChecks,
            SeenChecks, KindChecks, ListChecks, RemovedChecks, CompareChecks,
            MapChecks, FoldChecks, WordingChecks, GroupChecks, AddUpChecks, ThisPcChecks, CloseChecks,
            PlaceChecks, BinChecks, RemoverChecks,
            ModuleChecks, DiskPageChecks, RemovePageChecks, ForgetChecks, MemoryPageChecks, ScrollChecks, NameChecks, SourceChecks,
        ];

        foreach (var section in sections) Run(section);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        if (_failed > 0)
            foreach (var log in Directory.GetFiles(Log.Directory, "log.txt")) Console.WriteLine(File.ReadAllText(log));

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

    private static void Skip(string why) => Console.WriteLine($"  --    not tried: {why}");

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static bool PumpUntil(Func<bool> so, double seconds = 60)
    {
        for (var began = Stopwatch.GetTimestamp(); !so(); Thread.Sleep(5))
        {
            if (Stopwatch.GetElapsedTime(began).TotalSeconds > seconds) return false;
            Pump();
        }

        return true;
    }

    // ---- folders of our own ----

    /// <summary>What every file here is a multiple of, so that how long it is and what it takes are the same.</summary>
    private const int Block = 65536;

    private static int _box;

    /// <summary>A new empty folder for each thing that is checked.</summary>
    private static string Box() => Directory.CreateDirectory(Path.Combine(Folder, (++_box).ToString(CultureInfo.InvariantCulture))).FullName;

    /// <summary>A file of so many blocks, full of something that cannot be squeezed.</summary>
    private static string Make(string folder, string name, int blocks = 1)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[blocks * Block];
        new Random(blocks).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static void Tool(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, file)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
    }

    private static void Junction(string at, string to) => Tool("cmd.exe", "/c", "mklink", "/J", at, to);

    private static DiskScan Scan(string folder, int workers = 2)
    {
        var scan = new DiskScan(folder, workers);
        if (!scan.Finished.Wait(TimeSpan.FromMinutes(2))) throw new TimeoutException("the scan did not end");
        return scan;
    }

    private static FolderLine In(DiskTree tree, string name) => tree.FoldersIn(0).Single(f => f.Name == name);
}
