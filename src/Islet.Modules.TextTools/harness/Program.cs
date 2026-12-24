// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.TextTools.Harness;

/// <summary>
/// The parts only a real Windows can answer. It types only into windows that it opened itself,
/// and only while one of them is in front.
/// </summary>
internal static partial class Program
{
    private const string Usage = "reading | whole | mouse | edge | order | order-edge | speech | idle | order-idle | pictures FOLDER";

    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        switch (args)
        {
            case ["reading"]: Live(ReadingLive); break;
            case ["whole"]: Live(WholeLive); break;
            case ["mouse"]: Live(MouseLive); break;
            case ["edge"]: Live(EdgeLive); break;
            case ["order"]: Live(OrderLive); break;
            case ["order-edge"]: Live(OrderInEdge); break;
            case ["window", var kind]: return TestWindow.Run(kind);
            case ["speech"]: Speech(); break;
            case ["idle"]: Idle(); break;
            case ["order-idle"]: OrderIdle(); break;
            case ["pictures", var folder]: Pictures(folder); break;
            default: Console.WriteLine(Usage); return 2;
        }

        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(saw is null ? "" : $"  ({saw})")}");
    }

    // ---- the voices ----

    /// <summary>The real engine with every voice there is, at no volume.</summary>
    private static void Speech()
    {
        var installed = Voices.Installed();
        Console.WriteLine($"  voices: {string.Join("; ", installed.Select(v => $"{v.Described} [{v.Language}]"))}");
        Console.WriteLine($"  before:        {Cost()}");
        foreach (var voice in installed)
        {
            using var speaker = new Sapi(volume: 0);
            var done = new ManualResetEventSlim();
            var good = false;
            var began = Stopwatch.GetTimestamp();
            speaker.Say("One two.", voice, 2.5, ok =>
            {
                good = ok;
                done.Set();
            });
            var ended = done.Wait(15000);
            Check($"{voice.Name} reads to the end", ended && good, $"{Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        }

        using (var speaker = new Sapi(volume: 0))
        {
            var ended = 0;
            speaker.Say("This is a rather long sentence that would go on for several seconds if nobody stopped it, and it is about nothing at all.", installed[0], 1, _ => Interlocked.Increment(ref ended));
            Thread.Sleep(500);
            Console.WriteLine($"  while reading: {Cost()}");
            speaker.Pause();
            Thread.Sleep(9000);
            Check("paused, it does not go on", ended == 0);
            speaker.Resume();
            var began = Stopwatch.GetTimestamp();
            while (Volatile.Read(ref ended) == 0 && Stopwatch.GetElapsedTime(began).TotalSeconds < 20) Thread.Sleep(20);
            Check("and then it does, to the end", ended == 1, $"{Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s more");
            speaker.Say("Another long sentence that is stopped in the middle, which has to happen at once and not at its end.", installed[0], 1, _ => { });
            Thread.Sleep(300);
        }

        Thread.Sleep(1500);
        Console.WriteLine($"  after:         {Cost()}");
        using var me = Process.GetCurrentProcess();
        Console.WriteLine($"  speech libraries still loaded: {string.Join(' ', me.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).Where(n => n.Contains("sapi", StringComparison.OrdinalIgnoreCase) || n.Contains("speech", StringComparison.OrdinalIgnoreCase) || n.Contains("MSTTS", StringComparison.OrdinalIgnoreCase)))}");
    }

    private static string Cost()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var me = Process.GetCurrentProcess();
        return $"{me.Threads.Count} threads, {me.PrivateMemorySize64 / 1048576.0:0.0} MB private, {me.TotalProcessorTime.TotalMilliseconds:0} ms of processor so far";
    }

    // ---- what it costs to have it switched on ----

    private static void Idle()
    {
        // Islet has the shortcuts' thread already, and here it starts with the first shortcut.
        ShortcutRegistry.Shared.Add(new ShortcutAction("harness.any", "Tools", "Any", default), static () => { });
        Wait(15);
        Console.WriteLine($"  before:                       {Cost()}");
        var module = new TextToolsModule();
        module.Start();
        Wait(20);
        Console.WriteLine($"  switched on:                  {Cost()}");
        module.ShowByItself(true);
        Wait(20);
        Console.WriteLine($"  and with the bar by itself:   {Cost()}");
        module.Stop();
        Wait(1);
        Console.WriteLine($"  switched off again:           {Cost()}");
    }

    // ---- pictures ----

    private sealed class Silence : ISpeaker
    {
        public void Say(string sentence, Voice voice, double speed, Action<bool> done)
        {
        }

        public void Pause()
        {
        }

        public void Resume()
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>A program that has some text selected and cannot change it.</summary>
    private sealed class Page(string text) : IPc
    {
        public Target? InFront() => new Target(1, 1, 1);

        public Target? From(IntPtr window) => InFront();

        public bool BringBack(Target target) => true;

        public bool IsBeyondReach(Target target) => false;

        public bool IsTerminal(Target target) => false;

        public Field? Ask(Target target) => new("1", false, text.Length == 0 ? [] : [text], false, true, []);

        public ScreenRect? Caret(Target target) => null;

        public bool KeysAreUp() => true;

        public bool PressCopy() => true;

        public bool PressPaste() => true;

        public uint Sequence => 1;

        public bool WaitForCopy(uint before) => false;

        public KeepResult Keep(out Kept? kept)
        {
            kept = null;
            return KeepResult.Busy;
        }

        public bool Swap(Kept kept, out string? text)
        {
            text = null;
            return false;
        }

        public Offered Offer(string text, Kept kept, Func<bool> paste) => Offered.NotOffered;

        public void LetGo(Kept kept)
        {
        }

        public bool Copy(string text) => true;

        public void Wait(int milliseconds)
        {
        }
    }

    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        foreach (var light in (bool[])[false, true])
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var name = light ? "light" : "dark";

            Bar($"bar-{name}.png", "https://example.com/a  and\r\nmore words", static bar =>
            {
                bar.Press(BarKey.Next);
                bar.Press(BarKey.Next);
            });
            Bar($"bar-count-{name}.png", "The quick brown fox jumps over the lazy dog.\r\nTwice.", static bar => Do(bar, "Count words and characters"));
            Bar($"bar-readonly-{name}.png", "Nothing on this page can be changed, because it is a page and not a document that is being edited.", static bar => Do(bar, "UPPER CASE"));
            Bar($"bar-nothing-{name}.png", "", static _ => { });

            OrderPictures(folder, name);

            var module = new TextToolsModule { Pc = new Page("x"), OpenSpeaker = static () => new Silence(), ShowsWindows = false };
            module.Start();
            Picture(new TextToolsSettingsView(module), 760, Path.Combine(folder, $"page-{name}.png"));
            module.ReadAloud("Could you move the meeting to Thursday afternoon, and tell the others that the draft will be ready by then? And this is the next one.");
            Reading($"reading-{name}.png");
            module.Reader!.Pause();
            Reading($"reading-paused-{name}.png");
            module.ReadAloud("दोपहर के बाद ठीक रहेगा।");
            Reading($"reading-novoice-{name}.png");
            module.Stop();

            void Reading(string file)
            {
                var notice = new ReadingNotice(module, module.Reader!);
                Inside(notice, 360, file);
            }
        }

        static void Do(BarControl bar, string what) => bar.Do(bar.Items.ToList().FindIndex(i => i.Name == what));

        void Bar(string file, string text, Action<BarControl> then)
        {
            var pc = new Page(text);
            var bar = new BarControl(pc, new Grabber(pc), new TextToolsOptions(), static _ => { }, static _ => { });
            _ = bar.SummonAsync();
            while (bar.Stage == BarStage.Working) Wait(0.02);
            then(bar);
            while (bar.Stage == BarStage.Working) Wait(0.02);
            Inside(new BarWindow(bar), double.NaN, file);
        }

        void Inside(Window window, double width, string file)
        {
            var content = (FrameworkElement)window.Content;
            window.Content = null;
            if (double.IsNaN(width))
            {
                content.HorizontalAlignment = HorizontalAlignment.Left;
                content.VerticalAlignment = VerticalAlignment.Top;
                width = 360;
            }

            Picture(content, width, Path.Combine(folder, file));
            window.Close();
        }
    }

    /// <summary>Drawn in memory. Nothing appears on the screen.</summary>
    private static void Picture(FrameworkElement view, double width, string file)
    {
        const double Highest = 2600;
        var frame = new System.Windows.Controls.Border { Child = view, Padding = new Thickness(16), Width = width + 32, SnapsToDevicePixels = true };
        System.Windows.Documents.TextElement.SetFontFamily(frame, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        System.Windows.Documents.TextElement.SetFontSize(frame, 14);
        frame.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Bg");
        using var source = new HwndSource(new HwndSourceParameters("picture", (int)width + 32, (int)Highest) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = frame };
        frame.Measure(new Size(width + 32, Highest));
        frame.Arrange(new Rect(0, 0, width + 32, Math.Min(Highest, frame.DesiredSize.Height)));
        Wait(0.3);
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var to = File.Create(file);
        encoder.Save(to);
        Console.WriteLine($"  {Path.GetFileName(file)}");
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
}
