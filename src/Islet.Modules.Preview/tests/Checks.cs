// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Preview.Tests;

/// <summary>
/// Headless checks for Quick preview. Safe to run while Islet is live: nothing is shown, opened
/// or typed, and every file is one that was made here.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    /// <summary>A folder of our own, gone at the end with the throwaway data folder it is in.</summary>
    private static string Folder { get; } = Directory.CreateDirectory(Path.Combine(Log.Directory, "files")).FullName;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // As it is inside a WPF application, where everything here is called from.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        Action[] sections =
        [
            SpaceChecks, KeyChecks, KindChecks, EncodingChecks, LinesChecks, ColourChecks, MarkdownChecks, TableChecks, ZipChecks,
            FolderChecks, PictureChecks, PdfChecks, MediaChecks, CardChecks, OnlineOnlyChecks, LetGoChecks, DamagedChecks,
            OpenerChecks, ShowChecks, FollowChecks, LatestWinsChecks, StuckChecks, WindowKeyChecks, PlaceChecks, MemoryChecks,
            ModuleChecks, PageChecks, SourceChecks,
        ];

        // "2/3" for the second third of them, so that they can be run side by side. Each run has
        // a data folder of its own.
        var (part, parts) = args is [{ Length: 3 } which] && which[1] == '/' ? (which[0] - '0', which[2] - '0') : (1, 1);
        for (var i = part - 1; i < sections.Length; i += parts) Run(sections[i]);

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

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static bool PumpUntil(Func<bool> so, double seconds = 20)
    {
        for (var began = Stopwatch.GetTimestamp(); !so(); Thread.Sleep(5))
        {
            if (Stopwatch.GetElapsedTime(began).TotalSeconds > seconds) return false;
            Pump();
        }

        return true;
    }

    private static void PumpFor(double seconds) => PumpUntil(static () => false, seconds);

    private static string Make(string name, byte[] bytes)
    {
        var path = Path.Combine(Folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string Make(string name, string text) => Make(name, Encoding.UTF8.GetBytes(text));

    private static Content Load(string path, CancellationToken stop = default) => Loader.Load(Disk.FactsOf(path), 1920, stop);

    private static string NoteOf(string path) => Load(path).Note;
}
