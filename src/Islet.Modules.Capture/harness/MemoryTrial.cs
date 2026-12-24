// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Capture.Harness;

/// <summary>
/// Private memory at each stage, in a process that starts as Islet does: WPF running and a
/// window drawn. The invented screen is a full 1920 x 1080, and far off the real one.
/// </summary>
internal static class MemoryTrial
{
    private static readonly ScreenRect Away = new(-9000, -6000, -9000 + 1920, -6000 + 1080);

    internal static int Run()
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var page = Drawn.Page(1920, 1080);

        var other = new Window { Left = -9000, Top = -6000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Content = new TextBlock { Text = "Islet" } };
        other.Show();
        Drawn.Wait(1500);
        Say("WPF with one window");

        using var module = new CaptureModule();
        module.Start();
        Drawn.Wait(1000);
        Say("module switched on");

        for (var i = 1; i <= 4; i++)
        {
            Open(module.Capturer!, page, CaptureTool.Screenshot);
            Say($"screenshot {i}, being drawn on");
            module.Capturer!.Leave();
            Drawn.Wait(1000);
            Say($"screenshot {i}, closed");
        }

        for (var i = 1; i <= 3; i++)
        {
            var window = new TextWindow(Pixels.From(page), new CaptureOptions { Language = "en-GB" })
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = -6000, ShowActivated = false, ShowInTaskbar = false,
            };
            window.Show();
            Drawn.Wait(2500);
            Say($"text {i}, {window.Text.Length} letters shown");
            window.Close();
            Drawn.Wait(1000);
            Say($"text {i}, closed");
        }

        Drawn.Wait(6000);
        var process = Process.GetCurrentProcess();
        var before = process.TotalProcessorTime;
        Drawn.Wait(10000);
        process.Refresh();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"processor time in ten idle seconds: {(process.TotalProcessorTime - before).TotalMilliseconds:0} ms"));
        Say("sixteen seconds later");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"everything stopped for the collector: {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms in {GC.CollectionCount(2)} full collections"));
        module.Stop();
        return 0;
    }

    /// <summary>Twenty screenshots one after another, and whether any of them is still held.</summary>
    internal static int Repeat()
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var page = Drawn.Page(1920, 1080);
        var capturer = new Capturer(new CaptureOptions());
        var windows = new List<WeakReference>();

        for (var i = 1; i <= 20; i++)
        {
            Open(capturer, page, CaptureTool.Screenshot);
            Remember(capturer, windows);
            capturer.Leave();
            Drawn.Wait(500);
            if (i % 4 == 0) Say($"after {i}");
        }

        Tidy.Now();
        var held = windows.Count(w => w.IsAlive);
        Console.WriteLine($"{held} of {windows.Count} windows still held.");
        return held > 1 ? 1 : 0;
    }

    private static void Remember(Capturer capturer, List<WeakReference> windows) =>
        windows.AddRange(capturer.Windows.Select(w => new WeakReference(w)));

    private static void Open(Capturer capturer, System.Windows.Media.Imaging.BitmapSource page, CaptureTool tool)
    {
        var session = new CaptureSession(Drawn.Invented(Away, 1.25, page), [], tool, CaptureAim.Area, Away.Left + 100, Away.Top + 100);
        capturer.Open(session, takeKeyboard: false);
        Drawn.Wait(300);
        session.PointerDown(Away.Left + 100, Away.Top + 100, 8);
        session.PointerUp(Away.Left + 1700, Away.Top + 900);
        session.Drawing.Kind = MarkKind.Arrow;
        session.PointerDown(Away.Left + 200, Away.Top + 200, 8);
        session.PointerUp(Away.Left + 600, Away.Top + 500);
        Drawn.Wait(400);
        FinishedPicture.Make(session.Screens.Crop(session.Area), session.Area, session.Drawing.Marks);
    }

    private static void Say(string stage)
    {
        using var process = Process.GetCurrentProcess();
        var modules = process.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).ToList();
        var winrt = modules.Contains("Microsoft.Windows.SDK.NET.dll", StringComparer.OrdinalIgnoreCase) ||
                    modules.Contains("Windows.Media.Ocr.dll", StringComparer.OrdinalIgnoreCase);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{stage,-34} {process.PrivateMemorySize64 / 1048576.0,6:0} MB private, {process.WorkingSet64 / 1048576.0,5:0} MB in use, {process.Threads.Count,3} threads, WinRT {(winrt ? "loaded" : "not loaded")}"));
    }
}
