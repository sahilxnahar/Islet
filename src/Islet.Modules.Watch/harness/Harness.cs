// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Islet.Core;
using Windows.Graphics.Capture;

namespace Islet.Modules.Watch.Harness;

/// <summary>
/// Drives a real capture against a real window and reports what it cost.
///
/// Two things cannot be checked headlessly and both of them are the dangerous ones.
/// The first is whether the hand-rolled Direct3D virtual-table binding is actually
/// pointing at the methods it claims to: a wrong slot number compiles perfectly and
/// then corrupts memory. The second is the cost over time, which is the whole reason
/// this module was allowed to exist in the form it has.
///
/// Usage:
///   Harness refcount          — whether FromAbi takes its own COM reference
///   Harness probe &lt;seconds&gt;   — capture Notepad, report frames and memory
/// </summary>
internal static partial class Harness
{
    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        var command = args.Length > 0 ? args[0] : "probe";
        var seconds = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var s) ? s : 30;

        if (!Capture.IsSupported)
        {
            Console.WriteLine("Graphics capture is not supported on this machine.");
            return 2;
        }

        if (command == "device") return DeviceCost();
        if (command == "raw") return RawDevice(args);
        if (command == "wpf") return WpfExperiment(args);
        if (command == "host") return Host(args);
        if (command == "occlude") return Occlude(args);
        if (command == "cost") return Cost(args);

        return command switch
        {
            "refcount" => RefCount(),
            "windows" => ListWindows(),
            _ => Probe(seconds),
        };
    }

    /// <summary>
    /// The one piece of COM lifetime in this module that is not written down anywhere
    /// readable: whether MarshalInspectable&lt;T&gt;.FromAbi adds its own reference, or
    /// adopts the one it was given.
    ///
    /// Getting it the wrong way round is either a leak of one COM object per attach
    /// or a use-after-free that will not reliably crash, so it is measured rather
    /// than assumed. AddRef returns the new count and Release returns the count after
    /// the decrement, so a count can be read without changing it.
    /// </summary>
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static int RefCount()
    {
        var window = FirstCapturableWindow();
        if (window is null)
        {
            Console.WriteLine("No window to test against.");
            return 2;
        }

        using var factory = WinRT.ActivationFactory.Get(
            "Windows.Graphics.Capture.GraphicsCaptureItem", Interop.IidCaptureItemInterop);

        var create = Interop.Bind<Interop.CreateForWindowFn>(factory.ThisPtr, Interop.SlotCreateForWindow);
        var hr = create(factory.ThisPtr, window.Handle, in Interop.IidGraphicsCaptureItem, out var itemPtr);
        if (hr < 0 || itemPtr == IntPtr.Zero)
        {
            Console.WriteLine($"CreateForWindow failed: 0x{hr:X8}");
            return 1;
        }

        var before = Count(itemPtr);
        var item = WinRT.MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPtr);
        var after = Count(itemPtr);

        Console.WriteLine($"window      : {window.Title}");
        Console.WriteLine($"size        : {item.Size.Width} x {item.Size.Height}");
        Console.WriteLine($"refs before : {before}");
        Console.WriteLine($"refs after  : {after}");
        Console.WriteLine(after > before
            ? "FromAbi took its own reference. Releasing ours is correct."
            : "FromAbi ADOPTED the reference. Releasing ours would be a use-after-free.");

        // Leave the extra reference alone here on purpose: this process is about to
        // exit and the point was to read the counts, not to be tidy.
        GC.KeepAlive(item);
        return after > before ? 0 : 1;

        static int Count(IntPtr pointer)
        {
            Marshal.AddRef(pointer);
            return Marshal.Release(pointer);
        }
    }

    private static int ListWindows()
    {
        foreach (var window in WindowList.Visible())
        {
            Console.WriteLine($"  0x{window.Handle:X}  {window.Process,-20}  {window.Title}");
        }

        return 0;
    }

    /// <summary>
    /// Captures a region of a window for as long as it is told to, and prints the
    /// process's own memory at intervals.
    ///
    /// Private working set is the number that matters here, not the managed heap:
    /// the things that leak in this pipeline — capture sessions, frame pools, staging
    /// textures, Direct3D surfaces — are all unmanaged, and a managed-heap reading
    /// would stay flat while the process grew.
    /// </summary>
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static int Probe(int seconds)
    {
        var self = Process.GetCurrentProcess();

        Console.WriteLine($"baseline before any capture : {Mb(self)} MB private");

        using var device = CaptureDevice.Create();
        if (device is null)
        {
            Console.WriteLine("No Direct3D device.");
            return 2;
        }

        Console.WriteLine($"after the Direct3D device   : {Mb(self)} MB private");

        var target = Environment.GetEnvironmentVariable("WATCH_TARGET");
        var window = target is null
            ? FirstCapturableWindow()
            : WindowList.Visible().Find(w => w.Title.Contains(target, StringComparison.OrdinalIgnoreCase));

        if (window is null)
        {
            Console.WriteLine("No window to capture. Open Notepad, or set WATCH_TARGET.");
            return 2;
        }

        Console.WriteLine($"watching                    : {window.Title} ({window.Process})");

        // A still first, because the picker takes one and it is the largest single
        // allocation the module ever makes: a whole window, not a region.
        var still = StillFrame.GrabAsync(device, window.Handle).GetAwaiter().GetResult();
        if (still is null)
        {
            Console.WriteLine("The still frame came back empty; the window drew nothing.");
            return 1;
        }

        Console.WriteLine($"still                       : {still.Width} x {still.Height}");
        WritePreview(still);

        // A strip across the middle, the shape of a progress bar or a log line.
        var region = new PixelRect(8, still.Height / 2, Math.Min(480, still.Width - 16), 120);
        region = PixelRect.Clamp(region, still.Width, still.Height);
        Console.WriteLine($"region                      : {region.Width} x {region.Height} at {region.X},{region.Y}");

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var beforeWatch = Mb(self);
        Console.WriteLine($"before the watch starts     : {beforeWatch} MB private");

        using var grabber = FrameGrabber.Attach(device, window.Handle, window.Title, region, 4);
        if (grabber is null)
        {
            Console.WriteLine("Attach failed.");
            return 1;
        }

        var frames = 0;
        var closed = false;
        grabber.FrameReady += (_, _) => Interlocked.Increment(ref frames);
        grabber.SourceClosed += (_, _) => closed = true;

        var clock = Stopwatch.StartNew();
        var lastReport = 0;

        while (clock.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(500);

            // Read the way the island does, so the lock and the copy are exercised
            // rather than merely present.
            grabber.Read((pixels, w, h) => GC.KeepAlive(pixels.Length + w + h));

            var elapsed = (int)clock.Elapsed.TotalSeconds;
            if (elapsed < lastReport + 15) continue;

            lastReport = elapsed;
            Console.WriteLine(
                $"  t+{elapsed,4}s  frames {frames,6}  {Mb(self),7} MB private  " +
                $"({Mb(self) - beforeWatch:+0.0;-0.0;0.0} MB over)  managed {Managed(),6} MB" +
                (closed ? "  [window closed]" : string.Empty));
        }

        var running = Mb(self);
        Console.WriteLine($"while running               : {running} MB private  ({running - beforeWatch:+0.0;-0.0;0.0} over)");
        Console.WriteLine($"frames drawn                : {frames} in {seconds}s = {frames / (double)seconds:0.00}/s");

        grabber.Dispose();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Thread.Sleep(1500);
        GC.Collect();

        var afterStop = Mb(self);
        Console.WriteLine($"after the watch is stopped  : {afterStop} MB private  ({afterStop - beforeWatch:+0.0;-0.0;0.0} over)");

        return 0;
    }

    private static WindowEntry? FirstCapturableWindow()
    {
        var windows = WindowList.Visible();
        return windows.Find(w => w.Process.Equals("notepad", StringComparison.OrdinalIgnoreCase))
               ?? (windows.Count > 0 ? windows[0] : null);
    }

    /// <summary>
    /// Writes the still to a BMP so the capture can be looked at rather than trusted.
    /// A bottom-up 32-bit BMP is four lines of header and needs no imaging stack.
    /// </summary>
    private static void WritePreview(Still still)
    {
        var path = Path.Combine(Path.GetTempPath(), "islet-watch-still.bmp");

        using var file = File.Create(path);
        using var writer = new BinaryWriter(file);

        var stride = Scaling.Stride(still.Width);
        var size = stride * still.Height;

        writer.Write((ushort)0x4D42);
        writer.Write(54 + size);
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(still.Width);
        writer.Write(still.Height);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write(size);
        writer.Write(2835);
        writer.Write(2835);
        writer.Write(0);
        writer.Write(0);

        for (var row = still.Height - 1; row >= 0; row--) writer.Write(still.Pixels, row * stride, stride);

        Console.WriteLine($"still written to            : {path}");
    }

    private static double Mb(Process self)
    {
        self.Refresh();
        return Math.Round(self.PrivateMemorySize64 / 1024d / 1024d, 1);
    }

    private static double Managed() => Math.Round(GC.GetTotalMemory(false) / 1024d / 1024d, 1);

    /// <summary>
    /// What the Direct3D device alone costs, separated from everything built on it.
    ///
    /// Worth its own mode because it is by far the largest single item in the module
    /// and the only one a redesign could plausibly remove. Private bytes and working
    /// set are both reported: a graphics driver commits a great deal it never touches,
    /// so the two numbers tell very different stories and only quoting one of them is
    /// how memory claims get made that do not survive checking.
    /// </summary>
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static int DeviceCost()
    {
        var self = Process.GetCurrentProcess();
        Report(self, "cold");

        using (var device = CaptureDevice.Create())
        {
            if (device is null) return 2;

            Report(self, "device created");
            Thread.Sleep(3000);
            Report(self, "device idle, +3s");
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Thread.Sleep(1000);

        Report(self, "device disposed");
        return 0;
    }

    private static void Report(Process self, string what)
    {
        self.Refresh();
        Console.WriteLine(
            $"{what,-24} private {self.PrivateMemorySize64 / 1024d / 1024d,7:0.0} MB   " +
            $"working set {self.WorkingSet64 / 1024d / 1024d,7:0.0} MB   " +
            $"modules {self.Modules.Count,4}");
    }

    /// <summary>
    /// The cost of one raw Direct3D device, with the driver type, creation flags and
    /// feature level chosen on the command line.
    ///
    /// Measured one variant per process run, because the first device in a process
    /// loads the graphics driver and every later measurement in that process is then
    /// measuring something else.
    /// </summary>
    private static int RawDevice(string[] args)
    {
        var driver = args.Length > 1 && args[1] == "warp" ? Interop.DriverTypeWarp : Interop.DriverTypeHardware;
        var flags = args.Length > 2
            ? uint.Parse(args[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : Interop.CreateDeviceBgraSupport;
        var level = args.Length > 3
            ? uint.Parse(args[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : 0;

        var self = Process.GetCurrentProcess();
        Report(self, "cold");

        var levels = IntPtr.Zero;
        uint levelCount = 0;
        if (level != 0)
        {
            levels = Marshal.AllocHGlobal(sizeof(uint));
            Marshal.WriteInt32(levels, (int)level);
            levelCount = 1;
        }

        var hr = Interop.D3D11CreateDevice(
            IntPtr.Zero, driver, IntPtr.Zero, flags, levels, levelCount, Interop.D3D11SdkVersion,
            out var device, out var got, out var context);

        if (levels != IntPtr.Zero) Marshal.FreeHGlobal(levels);

        if (hr < 0)
        {
            Console.WriteLine($"D3D11CreateDevice failed: 0x{hr:X8}");
            return 1;
        }

        Thread.Sleep(2000);
        Report(self, $"driver={(driver == Interop.DriverTypeWarp ? "warp" : "hw")} flags=0x{flags:X} fl=0x{got:X}");

        Interop.Release(ref context);
        Interop.Release(ref device);
        return 0;
    }

    /// <summary>
    /// The experiment the whole design rests on: what a watch costs inside a process
    /// that has already drawn a WPF window, with a hardware device and with the
    /// software one, measured against a window that is actually changing.
    ///
    /// A console program gets this wrong in both directions. It overstates the cost,
    /// because it pays to load the graphics driver that Islet's own renderer has
    /// already loaded. And it understates the work, because a still window presents
    /// no frames and so exercises nothing.
    ///
    /// Usage: wpf [hw|warp] [seconds]. Set WATCH_TARGET to pick the window by title.
    /// </summary>
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static int WpfExperiment(string[] args)
    {
        var software = args.Length <= 1 || args[1] != "hw";
        var seconds = args.Length > 2 && int.TryParse(args[2], CultureInfo.InvariantCulture, out var s) ? s : 20;

        var self = Process.GetCurrentProcess();
        Report(self, "cold");

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        var window = new System.Windows.Window
        {
            Width = 420,
            Height = 300,
            Title = "Islet watch harness",
            Content = new System.Windows.Controls.TextBlock { Text = "rendering" },
        };

        var started = 0;

        window.ContentRendered += async (_, _) =>
        {
            if (Interlocked.Exchange(ref started, 1) != 0) return;

            await Task.Delay(500).ConfigureAwait(true);
            Report(self, "WPF window drawn");

            var cpuBefore = self.TotalProcessorTime;
            var baseline = Snapshot(self);

            using var device = CaptureDevice.Create(!software);
            if (device is null)
            {
                Console.WriteLine("no device");
                app.Shutdown();
                return;
            }

            Report(self, software ? "WARP device created" : "hardware device created");

            var target = Target();
            if (target is null)
            {
                Console.WriteLine("no window to watch; set WATCH_TARGET");
                app.Shutdown();
                return;
            }

            Console.WriteLine($"watching                 {target.Title} ({target.Process})");

            using var grabber = FrameGrabber.Attach(
                device, target.Handle, target.Title, new PixelRect(0, 0, 480, 160), 4);

            if (grabber is null)
            {
                Console.WriteLine("attach failed");
                app.Shutdown();
                return;
            }

            var frames = 0;
            grabber.FrameReady += (_, _) => Interlocked.Increment(ref frames);

            Report(self, "watch attached");

            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                await Task.Delay(1000).ConfigureAwait(true);
                grabber.Read((pixels, w, h) => GC.KeepAlive(pixels.Length + w + h));

                if ((int)clock.Elapsed.TotalSeconds % 10 != 0) continue;
                Report(self, $"  t+{(int)clock.Elapsed.TotalSeconds}s frames {frames}");
            }

            var cpu = self.TotalProcessorTime - cpuBefore;
            var running = Snapshot(self);

            Console.WriteLine();
            Console.WriteLine($"frames drawn             {frames} in {seconds}s = {frames / (double)seconds:0.00}/s");
            Console.WriteLine($"CPU while watching       {cpu.TotalSeconds:0.00}s = {cpu.TotalSeconds / seconds * 100:0.0}% of one core");
            Console.WriteLine($"over baseline            private {running.Private - baseline.Private:+0.0;-0.0;0.0} MB   working set {running.Working - baseline.Working:+0.0;-0.0;0.0} MB");

            app.Shutdown();
        };

        window.Show();
        app.Run();
        return 0;
    }

    private static WindowEntry? Target()
    {
        var wanted = Environment.GetEnvironmentVariable("WATCH_TARGET");
        var windows = WindowList.Visible();

        return wanted is null
            ? windows.Find(w => w.Process.Equals("notepad", StringComparison.OrdinalIgnoreCase))
            : windows.Find(w => w.Title.Contains(wanted, StringComparison.OrdinalIgnoreCase));
    }

    private static (double Private, double Working) Snapshot(Process self)
    {
        self.Refresh();
        return (self.PrivateMemorySize64 / 1024d / 1024d, self.WorkingSet64 / 1024d / 1024d);
    }
    /// <summary>
    /// Runs the module for real: the island, the workspace page, the picker and a
    /// live watch, in a WPF process with Islet's own theme loaded.
    ///
    /// Not the app. It deliberately starts two modules and nothing else, with a fresh
    /// <see cref="Settings"/> that is never saved, so it can be run beside a real
    /// Islet without touching that copy's settings. What it is for is driving the
    /// parts no headless check can reach — hovering the island, dragging a rectangle,
    /// covering the watched window with another one — and reporting what the process
    /// costs while it happens.
    ///
    /// Usage: host [minutes]
    /// </summary>
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static int Host(string[] args)
    {
        var minutes = args.Length > 1 && double.TryParse(args[1], CultureInfo.InvariantCulture, out var m) ? m : 10;

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };

        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Islet.App"));
        foreach (var sheet in new[] { "Theme.Dark.xaml", "Theme.xaml" })
        {
            var path = Path.Combine(root, sheet);
            app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            {
                Source = new Uri(path, UriKind.Absolute),
            });
        }

        // A throwaway Settings, never saved: a real Islet may be running beside this.
        var settings = new Settings();

        var island = new Islet.Modules.DynamicIsland.DynamicIslandModule(settings) { StartExpanded = true };
        var watch = new WatchModule();

        island.Start();
        watch.Start();

        var self = Process.GetCurrentProcess();
        var cpuAt = self.TotalProcessorTime;
        var startedAt = Stopwatch.StartNew();

        var readout = new System.Windows.Controls.TextBlock
        {
            FontSize = 12,
            Margin = new System.Windows.Thickness(16, 10, 16, 14),
            FontFamily = new System.Windows.Media.FontFamily("Consolas, monospace"),
        };
        readout.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Muted");

        var page = new System.Windows.Controls.DockPanel();
        System.Windows.Controls.DockPanel.SetDock(readout, System.Windows.Controls.Dock.Bottom);
        page.Children.Add(readout);
        page.Children.Add((System.Windows.UIElement)watch.CreateWorkspaceView());

        var shell = new System.Windows.Window
        {
            Title = "Islet watch harness",
            Width = 860,
            Height = 620,
            Content = new System.Windows.Controls.Border
            {
                Padding = new System.Windows.Thickness(24, 20, 24, 0),
                Child = page,
            },
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
        };
        shell.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Bg");
        shell.Loaded += (_, _) =>
            DarkTitleBar.Apply(new System.Windows.Interop.WindowInteropHelper(shell).Handle);

        var baseline = Snapshot(self);
        Console.WriteLine($"baseline (island + empty watch module)   private {baseline.Private:0.0} MB   working set {baseline.Working:0.0} MB");

        var tick = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(10),
        };

        tick.Tick += (_, _) =>
        {
            var now = Snapshot(self);
            var cpu = self.TotalProcessorTime - cpuAt;
            var line =
                $"t+{startedAt.Elapsed.TotalMinutes,5:0.0}m   private {now.Private,7:0.0} MB ({now.Private - baseline.Private:+0.0;-0.0;0.0})   " +
                $"working set {now.Working,7:0.0} MB ({now.Working - baseline.Working:+0.0;-0.0;0.0})   " +
                $"CPU {cpu.TotalSeconds / Math.Max(1, startedAt.Elapsed.TotalSeconds) * 100,5:0.0}% of a core";

            Console.WriteLine(line);
            readout.Text = line;

            if (startedAt.Elapsed.TotalMinutes < minutes) return;

            tick.Stop();
            Console.WriteLine();
            Console.WriteLine("stopping the watch module");
            watch.Stop();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var after = Snapshot(self);
            Console.WriteLine($"after Stop()   private {after.Private:0.0} MB ({after.Private - baseline.Private:+0.0;-0.0;0.0})   working set {after.Working:0.0} MB ({after.Working - baseline.Working:+0.0;-0.0;0.0})");
        };

        tick.Start();
        shell.Show();
        app.Run();

        watch.Dispose();
        island.Stop();
        return 0;
    }
    /// <summary>
    /// The occlusion test, run without anybody at the keyboard.
    ///
    /// This is the claim the whole module rests on — that a watched window keeps
    /// feeding the island while something else is sitting on top of it — and it is
    /// the one claim no headless check can make. So it is done for real: attach a
    /// watch to a window that is printing the time, count the frames, then put an
    /// opaque window exactly over the watched one and count again.
    ///
    /// The frame count is the evidence. The screenshots are the illustration: one of
    /// the covering window where the watched window used to be visible, and one of
    /// the island still showing the time ticking inside it. Only those two rectangles
    /// are captured, both of windows this harness owns or started, so nothing else on
    /// the desktop is photographed.
    ///
    /// Usage: occlude [seconds-per-phase]. WATCH_TARGET picks the window.
    /// </summary>
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static int Occlude(string[] args)
    {
        var phase = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var p) ? p : 12;
        var outputDir = Environment.GetEnvironmentVariable("WATCH_SHOTS") ?? Path.GetTempPath();

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        LoadTheme(app);

        var settings = new Settings();
        var island = new Islet.Modules.DynamicIsland.DynamicIslandModule(settings) { StartExpanded = true };
        var watch = new WatchModule();

        island.Start();
        watch.Start();

        var target = Target();
        if (target is null)
        {
            Console.WriteLine("No window to watch; set WATCH_TARGET.");
            return 2;
        }

        if (!Interop.GetWindowRect(target.Handle, out var targetRect))
        {
            Console.WriteLine("Could not measure the target window.");
            return 2;
        }

        Console.WriteLine($"target        {target.Title} ({target.Process})");
        Console.WriteLine($"target rect   {targetRect.Left},{targetRect.Top} {targetRect.Right - targetRect.Left}x{targetRect.Bottom - targetRect.Top}");

        // A strip across the window, which is the shape of a progress bar or the tail
        // of a log — the thing anybody would actually watch.
        var size = WindowSizeOf(target.Handle);
        var region = PixelRect.Clamp(new PixelRect(10, size.Height - 190, size.Width - 20, 170), size.Width, size.Height);

        watch.AddWatch(new WatchEntry
        {
            Name = "Harness ticker",
            Pattern = WindowPattern.Suggest(target.Title),
            Process = target.Process,
            Region = region,
            FrameWidth = size.Width,
            FrameHeight = size.Height,
            Fps = 4,
        });

        Console.WriteLine($"region        {region.Width}x{region.Height} at {region.X},{region.Y}");

        var cover = BuildCover(targetRect);

        // Queued on the dispatcher rather than started here. Before Application.Run
        // there is no WPF synchronisation context, so every await in RunPhases would
        // resume on a pool thread and the first touch of a window would throw.
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => _ = RunPhases()));

        app.Run();
        return 0;

        async System.Threading.Tasks.Task RunPhases()
        {
          try
          {
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(phase)).ConfigureAwait(true);

            var runner = watch.Runner;
            var visibleFrames = runner?.FramesTaken ?? 0;
            Console.WriteLine($"frames with the window in the open : {visibleFrames}");

            Shot(outputDir, "island-visible.png", IslandRect());

            // Put the cover over it. Topmost and shown without activation would be
            // tidier still, but a plain Show is enough: the point is that the watched
            // window is no longer the one on screen at those coordinates.
            cover.Show();
            cover.Activate();

            // And now place it for real, in the coordinate system the target rectangle
            // was measured in. A little larger than the window on every side, so there
            // is no sliver of it left along an edge.
            var coverHandle = new System.Windows.Interop.WindowInteropHelper(cover).Handle;
            MoveWindow(
                coverHandle,
                targetRect.Left - 10,
                targetRect.Top - 10,
                targetRect.Right - targetRect.Left + 20,
                targetRect.Bottom - targetRect.Top + 20,
                true);

            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(true);

            var coveredAt = runner?.FramesTaken ?? 0;

            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(phase)).ConfigureAwait(true);

            var afterCover = (runner?.FramesTaken ?? 0) - coveredAt;
            Console.WriteLine($"frames while completely covered    : {afterCover}");
            Console.WriteLine($"the window is behind the cover     : {!IsOnTop(target.Handle)}");

            Shot(outputDir, "desktop-covered.png", targetRect);
            Shot(outputDir, "island-covered.png", IslandRect());

            Console.WriteLine();
            Console.WriteLine(afterCover > 0
                ? "PASS — the island kept receiving frames from a window nothing could see."
                : "FAIL — frames stopped when the window was covered.");

            cover.Close();
            watch.Stop();
            island.Stop();
            app.Shutdown();
          }
          catch (Exception ex)
          {
              // Fire-and-forget means an exception here would otherwise vanish and
              // leave the harness sitting there looking like a hang.
              Console.WriteLine("FAILED: " + ex);
              Console.Out.Flush();
              app.Shutdown();
          }
        }
    }

    private static void LoadTheme(System.Windows.Application app)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Islet.App"));

        foreach (var sheet in new[] { "Theme.Dark.xaml", "Theme.xaml" })
        {
            app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            {
                Source = new Uri(Path.Combine(root, sheet), UriKind.Absolute),
            });
        }
    }

    /// <summary>
    /// The capture item's idea of the window's size, which is what a region is
    /// measured in.
    ///
    /// The grab is pushed onto a pool thread and waited for there. Blocking on it
    /// directly is fine before Application.Run and a deadlock after it: inside the
    /// dispatcher there is a synchronisation context, the continuation inside
    /// GrabAsync is posted back to the thread that is sitting in GetResult, and the
    /// two-second timeout never gets a chance to run either. Task.Run has no such
    /// context, so the continuation lands on the pool and the wait completes.
    /// </summary>
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static (int Width, int Height) WindowSizeOf(IntPtr window)
    {
        return System.Threading.Tasks.Task.Run(Measure).GetAwaiter().GetResult();

        async System.Threading.Tasks.Task<(int Width, int Height)> Measure()
        {
            using var device = CaptureDevice.Create();
            if (device is null) return (0, 0);

            var still = await StillFrame.GrabAsync(device, window).ConfigureAwait(false);
            return still is null ? (0, 0) : (still.Width, still.Height);
        }
    }

    /// <summary>
    /// Moves a window in physical pixels.
    ///
    /// WPF's own Left and Top are device-independent units, and GetWindowRect answers
    /// in physical pixels. On this machine, at 125%, placing the covering window with
    /// WPF put it 40 pixels right and 107 down of where it was asked to go  14 enough
    /// that the watched window was still showing along two edges, which would have
    /// made the screenshot prove nothing.
    /// </summary>
    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool MoveWindow(IntPtr window, int x, int y, int width, int height, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool repaint);

    private static System.Windows.Window BuildCover(Interop.Rect over)
    {
        var text = new System.Windows.Controls.TextBlock
        {
            Text = "This window is sitting on top of the watched one.\n" +
                   "Nothing of it is visible on screen any more.",
            FontSize = 20,
            TextAlignment = System.Windows.TextAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Foreground = System.Windows.Media.Brushes.White,
        };

        return new System.Windows.Window
        {
            Title = "Covering window",
            WindowStyle = System.Windows.WindowStyle.None,
            Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x5B, 0x21, 0x6B)),
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = over.Left,
            Top = over.Top,
            Width = over.Right - over.Left,
            Height = over.Bottom - over.Top,
            Content = text,

            // Deliberately NOT topmost. It has to cover the watched window, and the
            // island is topmost: making this one topmost too would put it over the
            // island as well and photograph the wrong thing.
            Topmost = false,
        };
    }

    /// <summary>
    /// Just the island, so only that rectangle is photographed.
    ///
    /// The island window is deliberately larger than the island it draws  14 560 by
    /// however tall, with a null background so the empty part takes no hit tests  14
    /// and photographing all of it would include whatever happens to be behind those
    /// transparent margins. So the window rectangle is trimmed back to the 440-wide
    /// pill, converted to physical pixels by the window's own scale.
    /// </summary>
    private static Interop.Rect IslandRect()
    {
        foreach (System.Windows.Window window in System.Windows.Application.Current.Windows)
        {
            if (window.Title != "Islet") continue;

            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero || !Interop.GetWindowRect(handle, out var rect)) continue;

            var scale = System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleX;
            if (scale <= 0) scale = 1;

            var inset = (int)Math.Round((560 - 452) / 2d * scale);
            return new Interop.Rect
            {
                Left = rect.Left + inset,
                Top = rect.Top,
                Right = rect.Right - inset,
                Bottom = rect.Top + (int)Math.Round(330 * scale),
            };
        }

        return default;
    }

    private static bool IsOnTop(IntPtr window)
    {
        var top = Interop.GetTopWindow(IntPtr.Zero);
        var guard = 0;

        while (top != IntPtr.Zero && guard++ < 64)
        {
            if (!Interop.IsWindowVisible(top))
            {
                top = Interop.GetWindow(top, Interop.GwHwndNext);
                continue;
            }

            return top == window;
        }

        return false;
    }

    /// <summary>
    /// Photographs one rectangle of the screen. Only ever called with the bounds of a
    /// window this harness owns or started.
    /// </summary>
    private static void Shot(string directory, string name, Interop.Rect rect)
    {
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0) return;

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);

        using var bitmap = new System.Drawing.Bitmap(width, height);
        using (var canvas = System.Drawing.Graphics.FromImage(bitmap))
        {
            canvas.CopyFromScreen(rect.Left, rect.Top, 0, 0, new System.Drawing.Size(width, height));
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine($"wrote         {path}");
        Console.Out.Flush();
    }
    /// <summary>
    /// What one running watch costs, isolated from everything around it.
    ///
    /// The isolation is the whole point and it is easy to get wrong. A reading taken
    /// the moment the modules start and compared with one taken five minutes later
    /// measures WPF warming up, the workspace page being built and the theme loading,
    /// and attributes all of it to the watch. So the baseline here is taken a full
    /// minute after the island is on screen and the page is drawn, with nothing
    /// watched; then one watch runs for as long as it is told; then it is stopped and
    /// the process is measured again, which is what catches a leak.
    ///
    /// The island is held open throughout, so the watch runs at its full frame rate
    /// rather than the one frame a second it drops to behind a closed pill. This is
    /// the expensive case, not the typical one.
    ///
    /// Usage: cost [minutes-of-watching]
    /// </summary>
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static int Cost(string[] args)
    {
        var minutes = args.Length > 1 && double.TryParse(args[1], CultureInfo.InvariantCulture, out var m) ? m : 5;

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        LoadTheme(app);

        var settings = new Settings();
        var island = new Islet.Modules.DynamicIsland.DynamicIslandModule(settings) { StartExpanded = true };
        var watch = new WatchModule();

        island.Start();
        watch.Start();

        var self = Process.GetCurrentProcess();

        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => _ = Run()));
        app.Run();
        return 0;

        async System.Threading.Tasks.Task Run()
        {
            Console.WriteLine("settling for 60s with no watch…");
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(60)).ConfigureAwait(true);

            Settle();
            var baseline = Snapshot(self);
            var cpuMark = self.TotalProcessorTime;
            Console.WriteLine($"baseline, island open, no watch   private {baseline.Private,7:0.0} MB   working set {baseline.Working,7:0.0} MB");

            var target = Target();
            if (target is null)
            {
                Console.WriteLine("No window to watch; set WATCH_TARGET.");
                app.Shutdown();
                return;
            }

            var size = WindowSizeOf(target.Handle);
            var region = PixelRect.Clamp(
                new PixelRect(10, size.Height - 190, size.Width - 20, 170), size.Width, size.Height);

            watch.AddWatch(new WatchEntry
            {
                Name = "Cost probe",
                Pattern = WindowPattern.Suggest(target.Title),
                Process = target.Process,
                Region = region,
                FrameWidth = size.Width,
                FrameHeight = size.Height,
                Fps = 4,
            });

            Console.WriteLine($"watching {target.Title}: {region.Width}x{region.Height} at 4 fps, window {size.Width}x{size.Height}");

            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalMinutes < minutes)
            {
                await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

                var now = Snapshot(self);
                Console.WriteLine(
                    $"  t+{clock.Elapsed.TotalMinutes,5:0.0}m  frames {watch.Runner?.FramesTaken,7}   " +
                    $"private {now.Private,7:0.0} ({now.Private - baseline.Private:+0.0;-0.0;0.0})   " +
                    $"working set {now.Working,7:0.0} ({now.Working - baseline.Working:+0.0;-0.0;0.0})");
            }

            var cpu = self.TotalProcessorTime - cpuMark;
            var running = Snapshot(self);
            var frames = watch.Runner?.FramesTaken ?? 0;

            Console.WriteLine();
            Console.WriteLine($"with one watch running            private {running.Private,7:0.0} MB ({running.Private - baseline.Private:+0.0;-0.0;0.0})   working set {running.Working,7:0.0} MB ({running.Working - baseline.Working:+0.0;-0.0;0.0})");
            Console.WriteLine($"frames                            {frames} in {clock.Elapsed.TotalSeconds:0}s = {frames / clock.Elapsed.TotalSeconds:0.00}/s");
            Console.WriteLine($"processor time                    {cpu.TotalSeconds:0.0}s over {clock.Elapsed.TotalSeconds:0}s = {cpu.TotalSeconds / clock.Elapsed.TotalSeconds * 100:0.0}% of one core");

            // Stopping the watch, not the module: this is the question of whether the
            // capture lets go of what it took.
            watch.SetActive(null);
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            Settle();

            var stopped = Snapshot(self);
            Console.WriteLine($"after the watch is stopped        private {stopped.Private,7:0.0} MB ({stopped.Private - baseline.Private:+0.0;-0.0;0.0})   working set {stopped.Working,7:0.0} MB ({stopped.Working - baseline.Working:+0.0;-0.0;0.0})");

            watch.Stop();
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Settle();

            var off = Snapshot(self);
            Console.WriteLine($"after the module is stopped       private {off.Private,7:0.0} MB ({off.Private - baseline.Private:+0.0;-0.0;0.0})   working set {off.Working,7:0.0} MB ({off.Working - baseline.Working:+0.0;-0.0;0.0})");

            island.Stop();
            app.Shutdown();
        }

        static void Settle()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }
}
