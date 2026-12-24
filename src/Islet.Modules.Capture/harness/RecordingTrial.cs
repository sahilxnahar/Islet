// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using Islet.Modules.Capture.Recording;

namespace Islet.Modules.Capture.Harness;

/// <summary>
/// Real recordings of a window made here, all but two pixels of it off the screen, with a clock drawn in it that
/// can be read back out of the film. They go in a folder of their own and are deleted.
/// </summary>
internal static class RecordingTrial
{
    internal static readonly string Folder = Path.Combine(Path.GetTempPath(), $"islet-recording-trial-{Environment.ProcessId}");

    internal static int Film(string[] args)
    {
        var seconds = Number(args, 0, 8);
        var fps = Number(args, 1, 30);
        var hardware = !args.Contains("software");
        var (width, height) = args.FirstOrDefault(a => a.StartsWith("size=", StringComparison.Ordinal))?[5..].Split('x') is [var w, var h] ? (int.Parse(w, CultureInfo.InvariantCulture), int.Parse(h, CultureInfo.InvariantCulture)) : (1920, 1080);
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var window = new ClockWindow(width, height, args.Contains("seen") ? Corner(width, height) : null);
        window.Show();
        Drawn.Wait(1000);

        try
        {
            var plan = new RecordingPlan(new RecordingTarget(LiveTrial.Handle(window), default), Folder) { Fps = fps, ShowPointer = false, AllowHardware = hardware };
            var own = Process.GetCurrentProcess();
            Drawn.Wait(2000);
            var idle = Cost(own, 3000);
            var memory = Memory(own);

            using var recorder = new Recorder(plan);
            var opening = Stopwatch.StartNew();
            recorder.Open();
            while (recorder.State == RecorderState.Opening) Drawn.Wait(5);
            Console.WriteLine($"open after {opening.ElapsedMilliseconds} ms");
            recorder.Begin();
            while (recorder.State == RecorderState.Ready) Drawn.Wait(5);
            Drawn.Wait(500);
            var busy = Cost(own, (seconds * 1000) - 500);
            var during = Memory(own);
            var watch = Stopwatch.StartNew();
            recorder.Stop();
            while (!recorder.IsDone) Drawn.Wait(10);
            var closing = watch.ElapsedMilliseconds;
            Drawn.Wait(1000);

            var result = recorder.Result!;
            Console.WriteLine($"{result.Reason}, {result.Length.TotalSeconds:0.00} s, {(result.UsedHardware ? "graphics card" : "software")} encoder, closed in {closing} ms");
            Console.WriteLine($"pictures {result.Pictures}, missed {result.Missed}, refused {result.Refused}, changes seen {result.Changes}");
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"processor, per cent of one core: drawing the test window {idle:0.0}, and recording it {busy:0.0}"));
            Console.WriteLine($"private memory: before {memory} MB, during {during} MB, after {Memory(own)} MB");
            if (result.Path is null) return 1;
            Console.WriteLine($"file {new FileInfo(result.Path).Length / 1048576.0:0.0} MB, {8 * new FileInfo(result.Path).Length / result.Length.TotalSeconds / 1e6:0.0} Mbit/s");
            Look(result.Path, args.Contains("keep"));
            if (args.Contains("after")) After(result.Path, result.Length);
            return 0;
        }
        finally
        {
            window.Close();
            if (!args.Contains("keep")) Clear();
        }
    }

    /// <summary>Cuts the ends off it.</summary>
    private static void After(string path, TimeSpan length)
    {
        var watch = Stopwatch.StartNew();
        var cut = Path.Combine(Folder, "cut.mp4");
        var (start, end) = (TimeSpan.FromSeconds(1.1), length - TimeSpan.FromSeconds(0.7));
        Console.WriteLine($"\ntrimmed to {(end - start).TotalSeconds:0.000} s: {FilmTrim.Save(path, cut, start, end, null, default)}, {watch.ElapsedMilliseconds} ms");
        Look(cut, false);
        using (var whole = FilmReader.Open(path))
        using (var part = FilmReader.Open(cut))
            Console.WriteLine($"first picture of the part is {ClockWindow.Read(part.Next()!.Value.Picture)}, and what was asked for is {ClockWindow.Read(whole.At(start)!)}");
        watch.Restart();
        var gif = Path.Combine(Folder, "cut.gif");
        var last = start + TimeSpan.FromSeconds(Math.Min(30, (end - start).TotalSeconds));
        Console.WriteLine($"\nGIF of {(last - start).TotalSeconds:0.0} s: {FilmGif.Save(path, gif, start, last, 720, null, default)}, {watch.ElapsedMilliseconds} ms, {new FileInfo(gif).Length >> 10} KB");
        using (var file = File.OpenRead(gif))
        {
            var decoder = new GifBitmapDecoder(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var shown = decoder.Frames.Sum(f => Convert.ToInt32(((BitmapMetadata)f.Metadata).GetQuery("/grctlext/Delay"), CultureInfo.InvariantCulture));
            Console.WriteLine($"{decoder.Frames.Count} pictures, {decoder.Frames[0].PixelWidth} x {decoder.Frames[0].PixelHeight}, shown for {shown / 100.0:0.00} s");
        }

        Console.WriteLine($"sizes: {new FileInfo(path).Length >> 10}, {new FileInfo(cut).Length >> 10} KB");
    }

    internal static ScreenRect Corner(int width, int height)
    {
        var work = Screens.All().First(s => s.Bounds.Contains(0, 0)).WorkArea;
        return new ScreenRect(work.Right - width - 20, work.Bottom - height - 20, work.Right - 20, work.Bottom - 20);
    }

    /// <summary>Reads the clock out of every picture.</summary>
    private static void Look(string path, bool keep)
    {
        using var reader = FilmReader.Open(path);
        Console.WriteLine($"read back: {reader.Width} x {reader.Height}, {reader.Fps:0.##} a second, {reader.Length.TotalSeconds:0.000} s");

        var (count, unread, stale, longest) = (0, 0, 0, 0.0);
        double? first = null;
        var delays = new List<double>();
        double previous = -1;
        Pixels? sample = null;

        while (reader.Next() is { } next)
        {
            count++;
            sample ??= next.Picture;
            if (ClockWindow.Read(next.Picture) is not { } drawn)
            {
                unread++;
                continue;
            }

            first ??= drawn - next.Time.TotalMilliseconds;
            delays.Add(drawn - next.Time.TotalMilliseconds - first.Value);
            if (drawn == previous) stale++;
            if (previous >= 0) longest = Math.Max(longest, drawn - previous);
            previous = drawn;
        }

        Console.WriteLine($"{count} pictures, {unread} whose clock could not be read, {stale} the same as the one before, longest step {longest:0} ms");
        if (delays.Count > 0)
        {
            var middle = Middle(delays);
            Console.WriteLine($"the clock in the picture against the film's: usually {middle:0} ms, {delays.Count(d => Math.Abs(d - middle) > 50)} pictures more than 50 ms from that; {Middle(delays.TakeLast(30)) - Middle(delays.Take(30)):0.0} ms of drift");
        }

        if (sample is not null) Console.WriteLine("colours, wanted and got: " + string.Join(", ", ClockWindow.Swatches.Select((c, i) => $"{c.R},{c.G},{c.B} > {At(sample, i)}")));

        if (keep && sample is not null)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(sample.ToBitmap()));
            using var file = File.Create(Path.Combine(Folder, "first.png"));
            encoder.Save(file);
            Console.WriteLine(path);
        }

        static string At(Pixels picture, int i)
        {
            var c = picture.At(ClockWindow.SwatchLeft + (i * ClockWindow.SwatchSize) + (ClockWindow.SwatchSize / 2), ClockWindow.SwatchTop + (ClockWindow.SwatchSize / 2));
            return $"{c.R},{c.G},{c.B}";
        }
    }

    internal static double Middle(IEnumerable<double> numbers)
    {
        var sorted = numbers.Order().ToList();
        return sorted[sorted.Count / 2];
    }

    internal static void Clear()
    {
        if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
    }

    internal static int Number(string[] args, int at, int otherwise) =>
        args.Where(a => int.TryParse(a, out _)).Skip(at).Select(a => int.Parse(a, CultureInfo.InvariantCulture)).FirstOrDefault(otherwise);

    internal static double Cost(Process process, int milliseconds)
    {
        process.Refresh();
        var (before, watch) = (process.TotalProcessorTime, Stopwatch.StartNew());
        Drawn.Wait(milliseconds);
        process.Refresh();
        return 100 * (process.TotalProcessorTime - before).TotalMilliseconds / watch.Elapsed.TotalMilliseconds;
    }

    internal static long Memory(Process process)
    {
        process.Refresh();
        return process.PrivateMemorySize64 >> 20;
    }
}

/// <summary>
/// A window with something moving in it, and the time in milliseconds as thirty-two black or
/// white squares, which survive being compressed.
/// </summary>
internal sealed class ClockWindow : Window
{
    internal const int SwatchLeft = 20, SwatchTop = 60, SwatchSize = 40;
    private const int Bit = 16;

    internal static readonly Rgb[] Swatches = [new(255, 0, 0), new(0, 255, 0), new(0, 0, 255), new(255, 255, 255), new(0, 0, 0), new(128, 128, 128), new(43, 92, 138), new(244, 241, 234)];

    private readonly Face _face;

    internal ClockWindow(int width, int height, ScreenRect? place = null)
    {
        Title = "Islet recording trial";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;

        // So that Windows has the whole of it: WPF does not draw what is off the screen otherwise.
        AllowsTransparency = true;
        ShowActivated = ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var main = Screens.All().First(s => s.Bounds.Contains(0, 0)).Bounds;
        var at = place ?? new ScreenRect(main.Right - 2, 200, main.Right - 2 + width, 200 + height);
        Topmost = place is not null;
        _face = new Face(width, height);
        Content = _face;
        SourceInitialized += (_, _) => NativeMethods.SetWindowPos(LiveTrial.Handle(this), IntPtr.Zero, at.Left, at.Top, width, height, NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        Loaded += (_, _) => NativeMethods.SetWindowPos(LiveTrial.Handle(this), IntPtr.Zero, at.Left, at.Top, width, height, NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        CompositionTarget.Rendering += OnRendering;
        Closed += (_, _) => CompositionTarget.Rendering -= OnRendering;
    }

    /// <summary>Makes the whole middle white, for the sound to be lined up with.</summary>
    internal bool Flash
    {
        get => _face.Flash;
        set => _face.Flash = value;
    }

    private void OnRendering(object? sender, EventArgs e) => _face.InvalidateVisual();

    internal static double? Read(Pixels picture)
    {
        uint value = 0;
        for (var i = 0; i < 32; i++)
        {
            var c = picture.At(20 + (i * Bit) + (Bit / 2), 20 + (Bit / 2));
            if (c.G is > 90 and < 165) return null;
            if (c.G >= 165) value |= 1u << i;
        }

        return value;
    }

    private sealed class Face(int width, int height) : FrameworkElement
    {
        internal bool Flash { get; set; }

        protected override void OnRender(DrawingContext drawingContext)
        {
            var dc = drawingContext;
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            dc.PushTransform(new ScaleTransform(1 / scale, 1 / scale));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x5C, 0x8A)), null, new Rect(0, 0, width, height));

            var now = Recorder.Now / 10000;
            for (var i = 0; i < 32; i++)
                dc.DrawRectangle(((now >> i) & 1) == 1 ? Brushes.White : Brushes.Black, null, new Rect(20 + (i * Bit), 20, Bit, Bit));

            for (var i = 0; i < Swatches.Length; i++)
                dc.DrawRectangle(new SolidColorBrush(Swatches[i].ToColor()), null, new Rect(SwatchLeft + (i * SwatchSize), SwatchTop, SwatchSize, SwatchSize));

            for (var i = 0; 120 + (i * 24) < height - 20; i++)
                dc.DrawText(Drawn.Line(ReadingTrial.Sample[(i + (int)(now / 400)) % ReadingTrial.Sample.Length], 16, "Segoe UI"), new Point(24 + (now / 5 % 300), 120 + (i * 24)));

            dc.DrawRectangle(Flash ? Brushes.White : Brushes.Black, null, new Rect(width / 2, 120, width / 4, height / 4));
            dc.DrawEllipse(Brushes.Orange, null, new Point(width * (0.6 + (0.3 * Math.Sin(now / 500.0))), height * 0.7), height * 0.1, height * 0.1);
        }
    }
}
