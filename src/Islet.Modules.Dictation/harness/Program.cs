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
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation.Harness;

/// <summary>The parts only a real Windows can answer. It never listens to the microphone.</summary>
internal static partial class Program
{
    private const string Usage = "speech FOLDER CLIP... | download FOLDER | whole FOLDER CLIP | typing | sound CLIP | idle | pictures FOLDER";

    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        switch (args)
        {
            case ["speech", var folder, .. var clips]: Speak(folder, clips); break;
            case ["download", var folder]: Download(folder); break;
            case ["whole", var folder, var clip]: Whole(folder, clip); break;
            case ["typing"]: Typing(); break;
            case ["window", var kind]: return TestWindow.Run(kind);
            case ["sound", var clip]: Sound(clip); break;
            case ["idle"]: Idle(); break;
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

    /// <summary>16-bit, one channel, 16 kHz.</summary>
    private static short[] Clip(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var at = 12;
        while (Encoding.ASCII.GetString(bytes, at, 4) != "data") at += 8 + BitConverter.ToInt32(bytes, at + 4);
        var length = Math.Min(BitConverter.ToInt32(bytes, at + 4), bytes.Length - at - 8) / 2;
        var sound = new short[length];
        Buffer.BlockCopy(bytes, at + 8, sound, 0, length * 2);
        return sound;
    }

    // ---- the real engine ----

    private static void Speak(string folder, string[] clips)
    {
        var store = new EngineStore(folder);
        Check("the engine and the model are there", store.IsReady);
        using var speech = new Speech(() => Speech.Program(store)) { Lingers = TimeSpan.FromSeconds(3) };
        var last = 0;
        foreach (var argument in clips)
        {
            // "hi-IN=clip.wav" asks for a language.
            var parts = argument.Split('=', 2);
            var (language, clip) = parts.Length == 2 ? (parts[0], parts[1]) : ("", parts[0]);
            var sound = Clip(clip);
            var warm = speech.IsRunning;
            var began = Stopwatch.GetTimestamp();
            speech.Begin(language);
            for (var at = 0; at < sound.Length; at += 640) speech.Hear(sound[at..Math.Min(sound.Length, at + 640)]);
            string text;
            try
            {
                text = speech.EndAsync().GetAwaiter().GetResult();
            }
            catch (SpeechException ex)
            {
                Check(clip, false, ex.Message);
                continue;
            }

            var took = Stopwatch.GetElapsedTime(began);
            last = speech.ProcessId ?? 0;
            using var process = Process.GetProcessById(last);
            process.Refresh();
            var modules = process.Modules.Cast<ProcessModule>().Select(m => m.ModuleName.ToLowerInvariant()).ToList();
            var network = modules.Where(m => m is "ws2_32.dll" or "winhttp.dll" or "wininet.dll" or "mswsock.dll" or "dnsapi.dll" or "system.net.http.dll" or "system.net.sockets.dll").ToList();
            Console.WriteLine($"  {Path.GetFileNameWithoutExtension(clip)} [{language}] {sound.Length / 16000.0:0.0} s: {took.TotalMilliseconds:0} ms {(warm ? "" : "from nothing")}, " +
                $"private {process.PrivateMemorySize64 >> 20} MB, most {process.PeakPagedMemorySize64 >> 20} MB, working set {process.WorkingSet64 >> 20} MB, network libraries: {(network.Count == 0 ? "none" : string.Join(' ', network))}");
            Console.WriteLine($"      {text}");
        }

        var waited = Stopwatch.GetTimestamp();
        while (speech.IsRunning && Stopwatch.GetElapsedTime(waited).TotalSeconds < 10) Thread.Sleep(50);
        Check("the process left by itself", !Process.GetProcessesByName("Islet.Dictation").Any(p => p.Id == last), $"{Stopwatch.GetElapsedTime(waited).TotalSeconds:0.0} s after the last answer, told to wait 3");
    }

    // ---- the real download ----

    /// <summary>Stopped once on the way, to see it go on.</summary>
    private static void Download(string folder)
    {
        var store = new EngineStore(folder);
        var began = Stopwatch.GetTimestamp();
        var stopped = false;
        store.Changed += () =>
        {
            if (stopped || store.Downloaded < 150_000_000) return;
            stopped = true;
            store.StopDownload();
        };
        store.DownloadAsync().GetAwaiter().GetResult();
        if (stopped)
        {
            Check("stopped on the way, part of it is kept", store is { IsReady: false, HasPart: true, Problem: StoreProblem.None }, $"{store.Downloaded / 1e6:0} MB");
            store.DownloadAsync().GetAwaiter().GetResult();
        }

        Check("both came and are what they should be", store.IsReady, $"{store.Problem}, {Stopwatch.GetElapsedTime(began).TotalSeconds:0} s");
        using var held = new Held(EngineFiles.Hold(store.EngineFolder));
        Check("the programs pass the check that is made before they are loaded", held.Files is not null);
    }

    private sealed class Held(List<FileStream>? files) : IDisposable
    {
        internal List<FileStream>? Files { get; } = files;

        public void Dispose() => EngineFiles.LetGo(Files ?? []);
    }

    /// <summary>What it costs to have it switched on.</summary>
    private static void Idle()
    {
        SystemEventsAlready();
        Wait(22);
        var before = Count();
        var module = new DictationModule();
        module.Start();
        Wait(22);
        Console.WriteLine($"  before:       {before}");
        Console.WriteLine($"  switched on:  {Count()}");
        module.Stop();

        static string Count()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var me = Process.GetCurrentProcess();
            return $"{me.Threads.Count} threads, {me.PrivateMemorySize64 / 1048576.0:0.0} MB private, {Process.GetProcessesByName("Islet.Dictation").Length} speech processes";
        }

        // Islet has this thread already.
        static void SystemEventsAlready() => Microsoft.Win32.SystemEvents.UserPreferenceChanged += static (_, _) => { };
    }

    // ---- pictures ----

    private sealed class Still : ISpeech, IMicrophone, IDesk
    {
        private Action<short[]>? _heard;

        internal Delivery Answer { get; set; }

        public void Begin(string language)
        {
        }

        public void Hear(short[] sound)
        {
        }

        public Task<string> EndAsync() => Task.FromResult("Could you move the meeting to Thursday afternoon, and tell the others that the draft will be ready by then? दोपहर के बाद ठीक रहेगा।");

        public void Cancel()
        {
        }

        public void Dispose()
        {
        }

        public void Open(Action<short[]> heard, Action<MicrophoneProblem> failed) => _heard = heard;

        public void Close()
        {
        }

        internal void Say() => _heard!([.. Enumerable.Repeat((short)5000, 32000)]);

        public Target? InFront() => new Target(1, 1, 1);

        public Target? From(IntPtr window) => InFront();

        public Task<bool> IsPasswordAsync(Target target) => Task.FromResult(false);

        public Task<Delivery> TypeAsync(Target target, string text, CancellationToken stop) => Task.FromResult(Answer);

        public bool IsDown(uint key) => false;

        public bool Copy(string text) => true;
    }

    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var light in (bool[])[false, true])
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var name = light ? "light" : "dark";

            var still = new Still { Answer = Delivery.Gone };
            var module = new DictationModule { Microphone = still, Desk = still, OpenSpeech = _ => still, ShowsNotice = false };
            module.Start();
            Picture(new DictationSettingsView(module), 760, Path.Combine(folder, $"dictation-{name}.png"));

            // As it is when everything is there: files of the right size, with nothing in them.
            var store = new EngineStore(Path.Combine(Log.Directory, "pretend-" + name));
            Directory.CreateDirectory(store.EngineFolder);
            foreach (var file in EngineFiles.All) Sized(Path.Combine(store.EngineFolder, file.Name), file.Size);
            Sized(store.ModelPath, store.Model.Size);
            var ready = new DictationModule { Microphone = still, Desk = still, OpenSpeech = _ => still, OpenStore = () => store, ShowsNotice = false };
            ready.Start();
            Picture(new DictationSettingsView(ready), 760, Path.Combine(folder, $"dictation-ready-{name}.png"));

            var post = new Queue<Action>();
            var dictation = new Dictation(still, still, still, new DictationOptions(), post.Enqueue);
            dictation.Press();
            still.Say();
            Notice(dictation, $"dictation-listening-{name}.png");
            dictation.Finish();
            Thread.Sleep(50);
            Notice(dictation, $"dictation-working-{name}.png");
            while (post.Count > 0) post.Dequeue()();
            Notice(dictation, $"dictation-kept-{name}.png");
            dictation.Refuse("There is no speech engine yet. The Dictation page in Islet downloads one.");
            Notice(dictation, $"dictation-trouble-{name}.png");
            module.Stop();
            ready.Stop();
        }

        void Notice(Dictation dictation, string file)
        {
            var notice = new DictationNotice(dictation);
            notice.Tick();
            var content = (FrameworkElement)notice.Content;
            notice.Content = null;
            Picture(content, 340, Path.Combine(folder, file));
            notice.Close();
        }

        static void Sized(string path, long size)
        {
            // Sparse, so that half a gigabyte of nothing takes no room and no time.
            using var file = File.Create(path);
            file.Close();
            using var process = Process.Start(new ProcessStartInfo("fsutil", $"sparse setflag \"{path}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
            process.WaitForExit();
            using var again = File.OpenWrite(path);
            again.SetLength(size);
        }
    }

    /// <summary>Drawn in memory. Nothing appears on the screen.</summary>
    private static void Picture(FrameworkElement view, double width, string file)
    {
        var frame = new System.Windows.Controls.Border { Child = view, Padding = new Thickness(16), Width = width + 32 };
        frame.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Bg");
        using var source = new HwndSource(new HwndSourceParameters("picture", (int)width + 32, 1600) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 })
        {
            RootVisual = frame,
        };
        frame.Measure(new Size(width + 32, 1800));
        frame.Arrange(new Rect(0, 0, width + 32, Math.Min(1800, frame.DesiredSize.Height)));
        Wait(0.4);
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var to = File.Create(file);
        encoder.Save(to);
        Console.WriteLine($"  {file}");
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
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background,
            (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}
