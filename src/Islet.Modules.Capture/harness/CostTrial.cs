// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Islet.Core;
using Islet.Modules.Capture.Recording;

namespace Islet.Modules.Capture.Harness;

/// <summary>
/// What recording costs, apart from what drawing the test window costs: another process draws it.
/// </summary>
internal static class CostTrial
{
    internal static int Run(string[] args)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var seconds = RecordingTrial.Number(args, 0, 15);
        try
        {
            Pointer();
            using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "clock-window") { RedirectStandardOutput = true, UseShellExecute = false })!;
            try
            {
                var window = IntPtr.Parse(child.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture);
                Drawn.Wait(1500);
                foreach (var (what, fps, hardware) in new[] { ("30 a second", 30, true), ("60 a second", 60, true), ("30 a second, without the graphics card's encoder", 30, false) })
                    One(what, new RecordingPlan(new RecordingTarget(window, default), RecordingTrial.Folder) { Fps = fps, AllowHardware = hardware }, seconds);
            }
            finally
            {
                child.Kill();
            }
        }
        finally
        {
            RecordingTrial.Clear();
        }

        return 0;
    }

    internal static int Window()
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new ClockWindow(1920, 1080);
        window.Show();
        Console.WriteLine(LiveTrial.Handle(window).ToString(CultureInfo.InvariantCulture));

        // Never longer than this, should nobody be left to end it.
        Drawn.Wait(180_000);
        return 0;
    }

    private static void One(string what, RecordingPlan plan, int seconds)
    {
        var own = Process.GetCurrentProcess();
        GC.Collect();
        Drawn.Wait(2000);
        var (idle, before) = (RecordingTrial.Cost(own, 3000), RecordingTrial.Memory(own));

        RecordingResult result;
        double busy;
        long during;
        using (var recorder = new Recorder(plan))
        {
            recorder.Open();
            while (recorder.State == RecorderState.Opening) Drawn.Wait(5);
            recorder.Begin();
            Drawn.Wait(1000);
            busy = RecordingTrial.Cost(own, seconds * 1000);
            during = RecordingTrial.Memory(own);
            recorder.Stop();
            while (!recorder.IsDone) Drawn.Wait(5);
            result = recorder.Result!;
        }

        GC.Collect();
        Drawn.Wait(3000);
        Console.WriteLine($"1920 x 1080, {what}: {(result.UsedHardware ? "graphics card" : "software")} encoder, {result.Length.TotalSeconds:0.0} s, {result.Pictures} pictures, {result.Changes} different, {result.Missed} missed, {result.Refused} refused");
        Console.WriteLine($"    processor {busy:0.0} per cent of one core ({busy / Environment.ProcessorCount:0.0} of the whole), {idle:0.0} when not recording");
        Console.WriteLine($"    private memory {before} MB before, {during} MB while recording, {RecordingTrial.Memory(own)} MB after");
        if (result.Path is not null) Console.WriteLine($"    {8 * new FileInfo(result.Path).Length / result.Length.TotalSeconds / 1e6:0.0} Mbit/s");
    }

    /// <summary>
    /// A small window is put where the pointer happens to be, and clicks go through it. The
    /// pointer itself is not touched, so if somebody moves it away there is no answer.
    /// </summary>
    private static void Pointer()
    {
        NativeMethods.GetCursorPos(out var at);
        var flat = Pixels.Blank(240, 240);
        flat.Fill(new ScreenRect(0, 0, 240, 240), new Rgb(43, 92, 138));
        var window = LiveTrial.Show(flat, new ScreenRect(at.X - 120, at.Y - 120, at.X + 120, at.Y + 120), "Islet recording trial, pointer", through: true);
        Drawn.Wait(300);

        foreach (var shown in (bool[])[false, true])
        {
            using var recorder = new Recorder(new RecordingPlan(new RecordingTarget(LiveTrial.Handle(window), default), RecordingTrial.Folder) { ShowPointer = shown });
            recorder.Open();
            recorder.Begin();
            while (recorder.State < RecorderState.Recording) Drawn.Wait(5);
            Drawn.Wait(1200);
            recorder.Stop();
            while (!recorder.IsDone) Drawn.Wait(5);

            using var film = FilmReader.Open(recorder.Result!.Path!);
            var picture = film.At(TimeSpan.FromSeconds(0.8))!;
            var other = 0;
            for (var y = 0; y < film.Height; y++)
                for (var x = 0; x < film.Width; x++) if (Math.Abs(picture.At(x, y).G - 92) > 25) other++;
            NativeMethods.GetCursorPos(out var now);
            var still = Math.Abs(now.X - at.X) < 100 && Math.Abs(now.Y - at.Y) < 100;
            Console.WriteLine($"pointer {(shown ? "on" : "off")}: {other} pixels that are not the window's own{(still ? "" : ", but somebody moved it, so this says nothing")}");
        }

        window.Close();
    }
}
