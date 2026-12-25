// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Convert.Tests;

/// <summary>
/// Headless checks for Convert. Safe to run while Islet is live: every picture is made here, in a
/// throwaway folder, and nothing is shown on the screen.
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
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        // By hand: "--memory 200" for a long batch, "--draw folder" for pictures of the page, and a
        // language after that, such as hi, to see that nothing is cut off.
        if (args is ["--memory", var count]) return MeasureMemory(int.Parse(count, CultureInfo.InvariantCulture));
        if (args is ["--draw", _, var language]) File.WriteAllText(Path.Combine(Directory.CreateDirectory(Log.Directory).FullName, "language.json"), $$"""{ "Language": "{{language}}" }""");
        if (args is ["--draw", var folder, ..]) return DrawPage(folder);

        Action[] sections =
        [
            PlanChecks, NameChecks, UprightChecks, FormatChecks, KeepChecks, ResizeChecks, LimitChecks, MarkChecks, DetailChecks,
            OtherKindsDetailChecks, ProfileChecks, PrintColourChecks, SeeThroughChecks, HugeChecks, AnimatedChecks, DamagedChecks, HeicChecks, FileNameChecks,
            PdfChecks, PdfPictureChecks, PagesChecks, BatchChecks, StopChecks, FilmChecks, MemoryChecks, PageChecks, PageRunChecks, CommandChecks,
        ];

        // "2/3" for the second third of them, so that they can be run side by side. Each run has
        // a data folder of its own.
        var (part, parts) = args is [{ Length: 3 } which] && which[1] == '/' ? (which[0] - '0', which[2] - '0') : (1, 1);
        var only = args is [{ Length: > 3 } name] ? name : null;
        for (var i = part - 1; i < sections.Length; i += parts)
            if (only is null || sections[i].Method.Name.StartsWith(only, StringComparison.OrdinalIgnoreCase)) Run(sections[i]);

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

    // ---- running the module ----

    private static readonly ConvertTarget Same = new("", "", HasQuality: true) { KeepsFormat = true };
    private static readonly ConvertTarget OnePdf = new("PDF", ".pdf", HasQuality: true) { Joins = true };

    private static ConvertTarget To(Guid container)
    {
        var format = Formats.Writable.First(f => f.ContainerFormat == container);
        return new ConvertTarget(format.Name, format.Extension, format.HasQuality, Image: format);
    }

    /// <summary>Tells at once, where <see cref="Progress{T}"/> tells some time later.</summary>
    private sealed class Told(Action<ConvertOutcome>? also = null) : IProgress<ConvertOutcome>
    {
        internal List<ConvertOutcome> All { get; } = [];

        public void Report(ConvertOutcome value)
        {
            lock (All) All.Add(value);
            also?.Invoke(value);
        }
    }

    private static int _folders;

    /// <summary>An empty folder for what comes out.</summary>
    private static string Out() => Directory.CreateDirectory(Path.Combine(Folder, $"out {++_folders}")).FullName;

    private static ConvertOutcome One(string file, ConvertTarget target, PictureSteps? steps = null, int quality = 90, string? into = null)
    {
        var told = new Told();
        ConvertJob.RunAsync([file], target, new ConvertOptions(quality, into ?? Out()) { Steps = steps ?? PictureSteps.Nothing }, told, default).GetAwaiter().GetResult();
        return told.All.Single();
    }

    // ---- reading back, with nothing of the module's own ----

    private sealed record Seen(int Width, int Height, byte[] Dots, PixelFormat Format, Guid Container, ColorContext? Profile, int Frames)
    {
        internal (int Red, int Green, int Blue, int Alpha) At(double x, double y)
        {
            var at = ((Math.Min(Height - 1, (int)(y * Height)) * Width) + Math.Min(Width - 1, (int)(x * Width))) * 4;
            return (Dots[at + 2], Dots[at + 1], Dots[at], Dots[at + 3]);
        }

        /// <summary>The letters of the four corners' colours, row by row.</summary>
        internal string Corners => string.Concat(Name(At(0.25, 0.25)), Name(At(0.75, 0.25)), Name(At(0.25, 0.75)), Name(At(0.75, 0.75)));

        private static string Name((int Red, int Green, int Blue, int Alpha) dot) => (dot.Red > 128, dot.Green > 128, dot.Blue > 128) switch
        {
            (true, false, false) => "R",
            (false, true, false) => "G",
            (false, false, true) => "B",
            (true, true, false) => "Y",
            (true, true, true) => "W",
            (false, false, false) => "K",
            _ => "?",
        };
    }

    private static Seen See(string path)
    {
        using var file = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        return new(frame.PixelWidth, frame.PixelHeight, DotsOf(frame), frame.Format, decoder.CodecInfo.ContainerFormat,
            ProfileIn(frame), decoder.Frames.Count);
    }

    private static ColorContext? ProfileIn(BitmapFrame frame)
    {
        try
        {
            return frame.ColorContexts is { Count: > 0 } all ? all[0] : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static byte[] DotsOf(BitmapSource picture)
    {
        var plain = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var dots = new byte[plain.PixelWidth * plain.PixelHeight * 4];
        plain.CopyPixels(dots, plain.PixelWidth * 4, 0);
        return dots;
    }

    /// <summary>What a program that respects the profile would show.</summary>
    private static Seen SeeInColour(string path)
    {
        var seen = See(path);
        if (seen.Profile is null) return seen;
        using var file = File.OpenRead(path);
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        var shown = new ColorConvertedBitmap(frame, seen.Profile, new ColorContext(PixelFormats.Bgra32), PixelFormats.Bgr24);
        return seen with { Dots = DotsOf(shown) };
    }

    private static string Hash(string path) => System.Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static bool Holds(string path, string text)
    {
        var bytes = File.ReadAllBytes(path);
        return bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0 || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) >= 0;
    }

    private static double Difference(byte[] one, byte[] other)
    {
        if (one.Length != other.Length) return 255;
        long sum = 0;
        for (var i = 0; i < one.Length; i++) sum += Math.Abs(one[i] - other[i]);
        return (double)sum / one.Length;
    }

    private static string[] FilesIn(string folder) => [.. Directory.GetFiles(folder).Select(static f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
}
