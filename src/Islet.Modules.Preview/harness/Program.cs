// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Preview.Harness;

/// <summary>
/// The parts only a real Windows can answer.
/// Usage: live | kinds [.pdf,.mp4] | play [FOLDER] | idle | pictures FOLDER
/// A folder of samples, with a film and an HEIC in it, can be named in ISLET_SAMPLES.
/// </summary>
internal static partial class Program
{
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // As Islet does. With the graphics card, a new window took anything up to ten seconds here.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        MediaView.Volume = 0;

        switch (args.FirstOrDefault())
        {
            case "live": Live(); break;
            case "kinds": KindByKind(args.ElementAtOrDefault(1) ?? ""); break;
            case "play": Play(args.ElementAtOrDefault(1)); break;
            case "idle": Idle(); break;
            case "pictures" when args.Length > 1: Pictures(app, args[1]); break;
            default: Console.WriteLine("live | kinds [.pdf,.mp4] | play [FOLDER] | idle | pictures FOLDER"); return 2;
        }

        if (File.Exists(Log.FilePath)) Console.WriteLine(File.ReadAllText(Log.FilePath));
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(saw is null ? "" : $"  ({saw})")}");
    }

    // ---- files to look at ----

    /// <summary>One of each, made here. A film needs a sample from outside.</summary>
    private static string Samples()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Log.Directory, "Garden project")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "Photos"));
        File.WriteAllText(Path.Combine(folder, "Photos", "readme.txt"), "x");

        Save(new JpegBitmapEncoder { QualityLevel = 90 }, 1600, 1067, "Sunset.jpg");
        Save(new JpegBitmapEncoder { QualityLevel = 90 }, 6000, 4000, "Large photo.jpg");
        Save(new PngBitmapEncoder(), 64, 64, "Icon.png");
        File.WriteAllBytes(Path.Combine(folder, "Plan.pdf"), Pdf(40));
        File.WriteAllText(Path.Combine(folder, "Notes.txt"), "Things to buy\r\n\r\n  - compost\r\n  - two trellises\r\n  - tomato seeds\r\n\r\nAsk about the water butt on Tuesday.\r\n");
        File.WriteAllText(Path.Combine(folder, "Watering.cs"), """
            using System;

            namespace Garden;

            /* Waters the beds in the evening,
               unless it has rained. */
            public sealed class Watering(IWeather weather)
            {
                private const int Litres = 40;

                // Asked once a day.
                public string Tonight() => weather.RainedToday ? "nothing to do" : $"{Litres} litres";
            }
            """);
        File.WriteAllText(Path.Combine(folder, "Readme.md"), """
            # The garden

            What we want to grow **this year**, and *when*. The plan is in [the drawing](https://example.com/plan).

            ## Before March

            - [x] Order the seeds
            - [ ] Mend the fence
              - posts first
            1. Dig the first bed
            2. Then the second

            > Nothing goes in the ground before the last frost.

            ```sh
            water --bed 1 --litres 40
            ```

            | Bed | Plant | Weeks |
            |---|---|---|
            | 1 | Tomatoes | 12 |
            | 2 | Beans | 8 |

            ![The first bed](https://example.com/bed.jpg)
            """);
        File.WriteAllText(Path.Combine(folder, "Costs.csv"), "Date,What,Where,Amount\n" + string.Concat(Enumerable.Range(1, 400).Select(static i => $"2026-0{1 + (i % 9)}-{10 + (i % 18)},\"Item {i}, large\",Garden centre,{i * 3.15:0.00}\n")));
        File.WriteAllBytes(Path.Combine(folder, "Birdsong.wav"), Wav(30));
        File.WriteAllText(Path.Combine(folder, "Setup.exe"), "not a program");
        using (var log = new StreamWriter(Path.Combine(folder, "Pump.log")))
            for (var i = 0; i < 700_000; i++) log.WriteLine($"{i:000000} the pump is running, pressure {i % 97}");
        using (var zip = ZipFile.Open(Path.Combine(folder, "Pictures.zip"), ZipArchiveMode.Create))
            for (var i = 0; i < 2000; i++) zip.CreateEntry($"2026/picture {i:0000}.jpg");

        if (Environment.GetEnvironmentVariable("ISLET_SAMPLES") is { } from)
            foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        return folder;

        void Save(BitmapEncoder encoder, int width, int height, string name)
        {
            var drawing = new DrawingVisual();
            using (var draw = drawing.RenderOpen())
            {
                draw.DrawRectangle(new LinearGradientBrush(Color.FromRgb(20, 30, 90), Color.FromRgb(250, 150, 60), 90), null, new Rect(0, 0, width, height));
                draw.DrawEllipse(Brushes.LightYellow, null, new Point(width * 0.62, height * 0.6), height * 0.12, height * 0.12);
                draw.DrawRectangle(new SolidColorBrush(Color.FromRgb(18, 40, 30)), null, new Rect(0, height * 0.78, width, height * 0.22));
            }

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var to = File.Create(Path.Combine(folder, name));
            encoder.Save(to);
        }
    }

    private static byte[] Pdf(int pages)
    {
        var text = new StringBuilder("%PDF-1.4\n");
        var places = new List<int>();
        Put("<< /Type /Catalog /Pages 2 0 R >>");
        Put($"<< /Type /Pages /Count {pages} /Kids [{string.Join(" ", Enumerable.Range(0, pages).Select(static i => $"{4 + (i * 2)} 0 R"))}] >>");
        Put("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (var i = 0; i < pages; i++)
        {
            Put($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {5 + (i * 2)} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            var draw = $"BT /F1 30 Tf 60 760 Td (The garden, page {i + 1}) Tj /F1 13 Tf " + string.Concat(Enumerable.Range(1, 30).Select(static n => $"0 -22 Td (Line {n}: where the beds go, how wide they are, and what grows there.) Tj ")) + "ET";
            Put($"<< /Length {draw.Length} >>\nstream\n{draw}\nendstream");
        }

        var table = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"xref\n0 {places.Count + 1}\n0000000000 65535 f \n");
        foreach (var place in places) text.Append(CultureInfo.InvariantCulture, $"{place:0000000000} 00000 n \n");
        text.Append(CultureInfo.InvariantCulture, $"trailer << /Size {places.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF");
        return Encoding.ASCII.GetBytes(text.ToString());

        void Put(string what)
        {
            places.Add(text.Length);
            text.Append(CultureInfo.InvariantCulture, $"{places.Count} 0 obj\n{what}\nendobj\n");
        }
    }

    private static byte[] Wav(int seconds)
    {
        var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write("RIFF"u8);
        writer.Write(36 + (16000 * seconds));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(16000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(16000 * seconds);
        writer.Write(new byte[16000 * seconds]);
        writer.Flush();
        return bytes.ToArray();
    }

    // ---- what it costs ----

    private sealed class Shelf : ISelection
    {
        internal string? File { get; set; }

        public Selected Read(FileList list) => new(File, 1);

        public Selected Move(FileList list, int by) => Read(list);
    }

    /// <summary>
    /// From asking to having it drawn, for each kind, and what is left after closing. The windows
    /// are real ones, shown without taking the keyboard, each for a moment.
    /// </summary>
    private static void KindByKind(string only)
    {
        var folder = Samples();
        var files = Directory.GetFileSystemEntries(folder).Where(f => only.Length == 0 || only.Split(',').Contains(Path.GetExtension(f))).Order(StringComparer.Ordinal).ToList();
        var shelf = new Shelf();
        using var previewer = new Previewer(shelf, new Opener()) { Now = static () => new FileList(1, 2) };
        using var me = Process.GetCurrentProcess();

        // The first one pays for WPF, which Islet has loaded already.
        shelf.File = Path.Combine(folder, "Icon.png");
        Show();
        previewer.Close();
        Wait(1.5);
        Console.WriteLine($"  before: {Memory():0.0} MB");

        foreach (var file in files)
        {
            shelf.File = file;
            var took = new List<double>();
            var most = 0.0;
            for (var i = 0; i < 3; i++)
            {
                took.Add(Show());
                most = Math.Max(most, Memory());
                previewer.Close();
                Wait(0.4);
            }

            Console.WriteLine($"  {Path.GetFileName(file),-18} {took[0],5:0} ms, then {took[1],4:0} and {took[2],4:0}   {most,6:0.0} MB while open");
        }

        Wait(2);
        Console.WriteLine($"  after closing the last: {Memory():0.0} MB, {me.HandleCount} handles, {me.Threads.Count} threads");
        for (var round = 0; round < 3; round++)
        {
            foreach (var file in files)
            {
                shelf.File = file;
                Show();
                previewer.Close();
                Wait(0.1);
            }

            Wait(2);
            Console.WriteLine($"  and after all of them again: {Memory():0.0} MB, {me.HandleCount} handles, {me.Threads.Count} threads");
        }

        double Show()
        {
            var began = Stopwatch.GetTimestamp();
            double? took = null;
            previewer.Drawn += Drawn;
            previewer.Show(new FileList(1, 2));
            for (var i = 0; i < 1000 && took is null; i++) Wait(0.005);
            previewer.Drawn -= Drawn;
            return took ?? -1;

            // Drawn, and on its way to the screen.
            void Drawn() => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, () => took = Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        }

        double Memory()
        {
            me.Refresh();
            return me.PrivateMemorySize64 / 1048576.0;
        }
    }

    private static void Idle()
    {
        Wait(21);
        var bare = Count();
        using var module = new PreviewModule();
        module.Start();
        Wait(4);
        var on = Count();
        Wait(20);
        var later = Count();
        module.Stop();
        Wait(1);
        Console.WriteLine($"  before:       {bare}\n  switched on:  {on}\n    over twenty seconds: {(later.Cpu - on.Cpu).TotalMilliseconds:0} ms of processor time (this loop's own included)\n  switched off: {Count()}");

        static Cost Count()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var me = Process.GetCurrentProcess();
            return new Cost(me.Threads.Count, me.HandleCount, me.PrivateMemorySize64 / 1048576.0, me.TotalProcessorTime);
        }
    }

    private readonly record struct Cost(int Threads, int Handles, double PrivateMb, TimeSpan Cpu)
    {
        public override string ToString() => $"{Threads} threads, {Handles} handles, {PrivateMb:0.0} MB private";
    }

    // ---- sound and film ----

    /// <summary>Plays without sound, in a window that does not take the keyboard.</summary>
    private static void Play(string? pictures)
    {
        var folder = Samples();
        var shelf = new Shelf();
        using var previewer = new Previewer(shelf, new Opener()) { OffScreen = true, Now = static () => new FileList(1, 2) };
        foreach (var file in Directory.GetFiles(folder).Where(static f => Kinds.Of(new Facts(f) { Name = Path.GetFileName(f) }) is Kind.Sound or Kind.Video))
        {
            var name = Path.GetFileName(file);
            Console.WriteLine(name);
            shelf.File = file;
            previewer.Show(new FileList(1, 2));
            for (var i = 0; i < 100 && previewer.Window?.Shown is null; i++) Wait(0.05);
            previewer.Window!.Show();
            for (var i = 0; i < 100 && previewer.Window?.View is not MediaView { Now.Ready: true }; i++) Wait(0.05);
            if (previewer.Window?.View is not MediaView view)
            {
                Check("it is something to play", false, previewer.Window?.Words.Note);
                continue;
            }

            Check("it is ready, and has not begun by itself", view.Now is { Ready: true, IsPlaying: false } && view.Now.At == TimeSpan.Zero, $"{view.Now}");
            Wait(0.7);
            Snap("before");
            view.Toggle();
            Wait(1.5);
            Check("it plays", view.Now.IsPlaying && view.Now.At.TotalSeconds is > 0.5 and < 2.5, $"{view.Now.At.TotalSeconds:0.0} s");
            File.Move(file, file + ".renamed");
            Check("the file can be renamed meanwhile", true);
            File.Move(file + ".renamed", file);
            Snap("playing");
            view.Toggle();
            Wait(0.4);
            var at = view.Now.At;
            Wait(0.5);
            Check("it stops", !view.Now.IsPlaying && view.Now.At == at, $"{at.TotalSeconds:0.0} s");
            previewer.Close();
            Wait(0.5);

            void Snap(string when)
            {
                if (pictures is null) return;
                Directory.CreateDirectory(pictures);
                Of(previewer.Window!, Path.Combine(pictures, $"{Path.GetFileNameWithoutExtension(name)}-{when}.png"));
            }
        }
    }

    /// <summary>Of our own window and nothing behind it: a film is drawn by Windows and not by WPF.</summary>
    private static void Of(Window window, string file)
    {
        var handle = new WindowInteropHelper(window).Handle;
        GetClientRect(handle, out var size);
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, size.Right, size.Bottom);
        var old = SelectObject(memory, bitmap);
        PrintWindow(handle, memory, 3);
        SelectObject(memory, old);
        var picture = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        DeleteObject(bitmap);
        DeleteDC(memory);
        _ = ReleaseDC(IntPtr.Zero, screen);
        SaveTo(picture, file);
    }

    private static void SaveTo(BitmapSource picture, string file)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var to = File.Create(file);
        encoder.Save(to);
        Console.WriteLine($"  {file}");
    }

    // ---- pictures ----

    private static void Pictures(Application app, string folder)
    {
        Directory.CreateDirectory(folder);
        var samples = Samples();
        foreach (var light in (bool[])[false, true])
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var tone = light ? "light" : "dark";
            foreach (var file in new[] { "Sunset.jpg", "Plan.pdf", "Notes.txt", "Watering.cs", "Readme.md", "Costs.csv", "Pictures.zip", "Photos", "Birdsong.wav", "Setup.exe" })
            {
                var facts = Disk.FactsOf(Path.Combine(samples, file));
                var content = Loader.Load(facts, 1920, default);
                var window = new PreviewWindow(new Opener());
                window.Show(facts, content, file == "Costs.csv" ? 3 : 1);
                content.Later?.Invoke(window.ShowAbout, default);
                if (file == "Setup.exe")
                {
                    window.UpdateLayout();
                    Find(window)!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                }

                var all = (FrameworkElement)window.Content;
                window.Content = null;
                var size = Place.Wanted(content, 1, new Size(1400, 860));
                Picture(all, size.Width, size.Height - 32, Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(file)}-{tone}.png"));
                window.Close();
            }

            using var module = new PreviewModule();
            Picture((FrameworkElement)module.CreateSettingsView(), 760, 0, Path.Combine(folder, $"settings-{tone}.png"));
        }

        static Button? Find(DependencyObject under)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(under).OfType<DependencyObject>())
            {
                if (child is Button { Content: "Open" } button) return button;
                if (Find(child) is { } found) return found;
            }

            return null;
        }
    }

    /// <summary>Drawn in memory. Nothing appears on the screen.</summary>
    /// <param name="height">Nothing for as tall as it wants to be.</param>
    private static void Picture(FrameworkElement view, double width, double height, string file)
    {
        var frame = new Border { Child = view, Width = width, Padding = new Thickness(height > 0 ? 0 : 16) };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        TextElement(frame);
        using var source = new HwndSource(new HwndSourceParameters("picture", (int)width, height > 0 ? (int)height : 1700) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = frame };
        Wait(0.2);
        frame.Measure(new Size(width, height > 0 ? height : 1700));
        frame.Arrange(new Rect(0, 0, width, height > 0 ? height : frame.DesiredSize.Height));
        Wait(0.6);
        for (var i = 0; i < 50 && ((view as DockPanel)?.Children[^1] as ContentControl)?.Content is PdfView { Drawn: 0 }; i++) Wait(0.1);
        Wait(0.2);
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        SaveTo(bitmap, file);

        static void TextElement(Border frame)
        {
            System.Windows.Documents.TextElement.SetFontFamily(frame, new FontFamily("Segoe UI Variable Text, Segoe UI"));
            System.Windows.Documents.TextElement.SetFontSize(frame, TypeScale.Body);
        }
    }

    private static void LoadTheme(Application app, bool light)
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            var folder = Path.Combine(at.FullName, "src", "Islet.App");
            if (!File.Exists(Path.Combine(folder, "Theme.xaml"))) continue;

            foreach (var name in new[] { light ? "Theme.Light.xaml" : "Theme.Dark.xaml", "Theme.xaml" })
            {
                using var stream = File.OpenRead(Path.Combine(folder, name));
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
            }

            return;
        }
    }

    /// <summary>Waits with the dispatcher running, which is where every event arrives.</summary>
    private static void Wait(double seconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(IntPtr window, out Box size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(IntPtr window, IntPtr to, uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr window, IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateCompatibleDC(IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr SelectObject(IntPtr dc, IntPtr thing);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr thing);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(IntPtr dc);
}
