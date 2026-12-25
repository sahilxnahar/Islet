// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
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

namespace Islet.Modules.Storage.Harness;

/// <summary>
/// The parts only a real Windows can answer. It prints sizes, counts and times, and never the name
/// of anything it found.
/// Usage: scan FOLDER [WORKERS] | page FOLDER | memory | cost | bin | cloud | pictures FOLDER [dark|light [LANGUAGE]]
/// </summary>
internal static partial class Program
{
    private const double Mega = 1048576;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // In another language, for the pictures. Read once, when the first text is asked for.
        if (args is ["pictures", _, _, var language])
        {
            Directory.CreateDirectory(Log.Directory);
            File.WriteAllText(Path.Combine(Log.Directory, "language.json"), $$"""{ "Language": "{{language}}" }""");
        }

        // As Islet does.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        switch (args.FirstOrDefault())
        {
            case "scan" when args.Length > 1: Scan(args[1], args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 2); break;
            case "page" when args.Length > 1: Page(args[1]); break;
            case "memory": Memory(); break;
            case "cost": Cost(); break;
            case "bin": Bin(); break;
            case "cloud": Cloud(); break;
            case "pictures" when args.Length > 1: Pictures(app, args[1], args.Length > 2 ? args[2] : null); break;
            default: Console.WriteLine("scan FOLDER [WORKERS] | page FOLDER | memory | cost | bin | cloud | pictures FOLDER [dark|light [LANGUAGE]]"); return 2;
        }

        if (File.Exists(Log.FilePath)) Console.WriteLine(File.ReadAllText(Log.FilePath));
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(saw is null ? "" : $"  ({saw})")}");
    }

    // ---- what it costs ----

    /// <summary>Private memory, after everything that can be let go of has been.</summary>
    private static double Settled()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        return Private();
    }

    private static double Private()
    {
        using var me = Process.GetCurrentProcess();
        return me.PrivateMemorySize64 / Mega;
    }

    private static double Processor()
    {
        using var me = Process.GetCurrentProcess();
        return me.TotalProcessorTime.TotalSeconds;
    }

    /// <summary>The scanner by itself.</summary>
    private static void Scan(string folder, int workers)
    {
        if (Disk.RealPath(Path.GetFullPath(folder)) is not { } root) throw new ArgumentException("not there", nameof(folder));
        var before = Settled();
        var processor = Processor();
        using var scan = new DiskScan(root, workers);
        var most = 0.0;
        while (!scan.Finished.Wait(50)) most = Math.Max(most, Private());
        var used = Processor() - processor;
        Console.WriteLine($"  {scan.State} in {scan.Took.TotalSeconds:0.0} s with {workers} threads, {used:0.0} s of processor");
        Console.WriteLine($"  memory: {before:0} MB before, {most - before:+0} MB at its highest, {Settled() - before:+0.0} MB with the result kept");
        Tell(scan.Tree);
        if (Disk.IsDrive(root) && DriveUse.Of(root) is { } drive)
            Console.WriteLine($"  Windows says used {drive.Used / Mega:N0} MB, its table {drive.Table / Mega:N0} MB, not accounted for {drive.Missing(scan.Tree.Tally.Size) / Mega:N0} MB ({100.0 * drive.Missing(scan.Tree.Tally.Size) / drive.Used:0.0}%)");
        GC.KeepAlive(scan);
    }

    private static void Tell(DiskTree tree)
    {
        var t = tree.Tally;
        Console.WriteLine($"  {t.Files:N0} files in {t.Folders:N0} folders, {t.Size / Mega:N0} MB on the disk, {t.Length / Mega:N0} MB long, floor {tree.Floor:N0}");
        Console.WriteLine($"  refused {t.Refused:N0}, links {t.Links:N0}, second names {t.SecondNames:N0} ({t.SecondNamesSize / Mega:N0} MB), online files {t.OnlineFiles:N0}, online folders {t.OnlineFolders:N0}, squeezed {t.Squeezed:N0} by {t.SqueezedBy / Mega:N0} MB, longest path {t.LongestPath:N0}");
    }

    /// <summary>The page with a scan in it, in a window nobody sees, and what is left once it is closed.</summary>
    private static void Page(string folder)
    {
        var module = new StorageModule();
        module.Start();

        // Once first, so that what is counted is a page and not the first use of everything.
        Round("C:\\Windows\\Fonts", quiet: true);
        Wait(1);
        var before = Settled();
        for (var i = 0; i < 4; i++)
        {
            Round(folder, quiet: i > 0);
            Wait(1);
            Console.WriteLine($"  after closing, time {i + 1}: {Settled() - before:+0.0;-0.0} MB against before it was opened");
        }

        void Round(string where, bool quiet)
        {
            var from = quiet ? 0 : Private();
            var (window, view) = Hidden(module, StoragePage.Disk);
            view.Disk!.Choose(Path.GetFullPath(where));
            view.Disk.Begin();
            var (most, longest, last) = (0.0, 0.0, Stopwatch.GetTimestamp());
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Send, (_, _) =>
            {
                longest = Math.Max(longest, Stopwatch.GetElapsedTime(last).TotalMilliseconds);
                last = Stopwatch.GetTimestamp();
            }, Dispatcher.CurrentDispatcher);
            var scan = view.Disk.Scan!;
            while (!scan.Finished.IsCompleted)
            {
                Wait(0.1);
                most = Math.Max(most, Private());
            }

            Wait(0.5);
            timer.Stop();
            if (!quiet)
            {
                Console.WriteLine($"  {scan.State} in {scan.Took.TotalSeconds:0.0} s; at its highest {most - from:+0} MB; the page never stood still for more than {longest:0} ms");
                foreach (var list in Enum.GetValues<DiskList>())
                {
                    var began = Stopwatch.GetTimestamp();
                    view.Disk.Pick(list);
                    Console.WriteLine($"  {list}: {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
                    Wait(0.1);
                }

                Tell(scan.Tree);
            }

            window.Close();
            view.Forget();
        }
    }

    private static (Window Window, StorageView View) Hidden(StorageModule module, StoragePage page)
    {
        var view = (StorageView)module.CreateWorkspaceView();
        view.Show(page);
        var window = new Window
        {
            Content = view, Width = 900, Height = 900, Left = -30000, Top = -30000, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        window.Show();
        Wait(0.3);
        return (window, view);
    }

    // ---- memory ----

    /// <summary>Whether the parts are believable, on the memory of this PC.</summary>
    private static void Memory()
    {
        var table = new ProcessTable();
        var began = Stopwatch.GetTimestamp();
        var rows = table.Read();
        var first = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        began = Stopwatch.GetTimestamp();
        rows = table.Read();
        var second = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        var (programs, compressed) = Programs.Group(rows, new ProgramNames().Of);
        var lists = MemoryNow.Lists();
        Check("Windows says what its memory is", lists is not null);
        if (lists is not { } all) return;
        var now = MemoryNow.From(all, programs.Sum(static p => p.Private), compressed);
        Console.WriteLine($"  {rows.Count} processes in {programs.Count} programs, read in {first:0} ms, then {second:0} ms");
        Console.WriteLine($"  programs {now.Programs / Mega:N0}, Windows and shared {now.System / Mega:N0}, compressed {now.Compressed / Mega:N0}, cache {now.Cache / Mega:N0}, free {now.Free / Mega:N0}, of {now.Total / Mega:N0} MB; for devices {now.KeptForDevices / Mega:N0}");
        Is("the parts are the whole", now.Programs + now.System + now.Compressed + now.Cache + now.Free, now.Total);

        // Told by Windows by another way: what is available is the free and the cache.
        var status = new NativeMethods.MemoryStatus { Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatus>() };
        _ = NativeMethods.GlobalMemoryStatus(ref status);
        var available = (long)status.AvailablePhysical;
        Check("in use is what Task Manager says", Math.Abs(now.InUse - (now.Total - available)) < 200 * Mega, $"{now.InUse / Mega:N0} and {(now.Total - available) / Mega:N0} MB");

        // One process of our own that takes a known amount.
        var mine = rows.First(static r => r.Id == Environment.ProcessId).Private;
        var block = Marshal.AllocHGlobal(100 * 1048576);
        unsafe { NativeMemory.Fill((void*)block, 100 * 1048576, 7); }
        var more = table.Read().First(static r => r.Id == Environment.ProcessId).Private - mine;
        Marshal.FreeHGlobal(block);
        Check("100 MB more in this process show as 100 MB more", Math.Abs(more - (100 * Mega)) < 8 * Mega, $"{more / Mega:0.0} MB");
    }

    private static void Is(string what, long saw, long wanted) => Check(what, saw == wanted, $"{saw:N0}");

    /// <summary>What the live page costs while it is looked at, and that it costs nothing afterwards.</summary>
    private static void Cost()
    {
        const int Seconds = 20;
        var module = new StorageModule();
        module.Start();
        var (warm, warmView) = Hidden(module, StoragePage.Memory);
        Wait(3);
        warm.Close();
        warmView.Forget();
        Wait(1);
        var before = Settled();
        var none = Processor();
        Wait(5);
        none = (Processor() - none) / 5;

        var (window, view) = Hidden(module, StoragePage.Memory);
        Wait(3);
        var (began, reads) = (Processor(), view.Memory!.Reads);
        Wait(Seconds);
        var used = Processor() - began;
        reads = view.Memory.Reads - reads;
        Console.WriteLine($"  shown for {Seconds} s: {used * 1000:0} ms of processor, {used / Seconds * 100:0.00}% of one core, {used * 1000 / Math.Max(1, reads):0} ms a look, {reads} looks; without it {none * 100:0.00}%");
        var last = view.Memory.Now!;
        var table = new ProcessTable();
        table.Read();
        var steps = new (string What, Action Do)[]
        {
            ("reading the processes", () => table.Read()), ("reading the lists", () => MemoryNow.Lists()),
            ("putting it on the page", () => view.Memory.Put([.. view.Memory.Pair.List.Shown.Select(static i => i.What).OfType<ProgramUse>().Select(static p => p with { Private = p.Private + 300_000 })], last)),
        };
        foreach (var (what, act) in steps)
        {
            var from = Stopwatch.GetTimestamp();
            for (var i = 0; i < 10; i++)
            {
                act();
                window.UpdateLayout();
            }

            Console.WriteLine($"  {what}: {Stopwatch.GetElapsedTime(from).TotalMilliseconds / 10:0.0} ms");
        }

        Console.WriteLine($"  memory with it open: {Settled() - before:+0.0;-0.0} MB");

        view.Show(StoragePage.Disk);
        var still = view.Memory;
        var at = still.Reads;
        Wait(5);
        Check("on the other tab it does not look", still.Reads <= at + 1 && !still.IsFollowing, $"{still.Reads - at} looks");
        window.Close();
        view.Forget();
        (view, still, window) = (null!, null, null!);
        Wait(1);
        Console.WriteLine($"  after closing: {Settled() - before:+0.0;-0.0} MB");
    }

    // ---- the real Recycle Bin ----

    /// <summary>
    /// One small file and one small folder of our own go in and are put back by hand. Nothing else in the bin
    /// is looked at.
    /// </summary>
    private static void Bin()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Log.Directory, "files", "Storage check " + Guid.NewGuid().ToString("N")[..8])).FullName;
        File.WriteAllText(Path.Combine(folder, "one.txt"), "still wanted");
        Directory.CreateDirectory(Path.Combine(folder, "below"));
        File.WriteAllText(Path.Combine(folder, "below", "two.txt"), "this one too");
        var remover = new Remover(static () => Places.OfThisPc(), new Recycler());
        var seen = remover.Examine(folder, default);
        Check("a temporary folder is refused, as part of AppData", seen.Refusal is not null, seen.Refusal);

        var bin = new Recycler();
        Check("the bin says that it would take it", bin.Refusal(folder, 4096, folder.Length + 20) is null, bin.Refusal(folder, 4096, folder.Length + 20));
        var went = bin.Send(folder);
        Check("the folder goes", went is not null && !Directory.Exists(folder));

        var (place, note) = InBin(folder);
        Check("and it is in the Recycle Bin, where the shell said", place is not null && place.Equals(went, StringComparison.OrdinalIgnoreCase));
        if (place is null || note is null) return;
        Directory.Move(place, folder);
        File.Delete(note);
        Check("put back, everything is as it was", File.ReadAllText(Path.Combine(folder, "one.txt")) == "still wanted" && File.ReadAllText(Path.Combine(folder, "below", "two.txt")) == "this one too");
    }

    /// <summary>Where ours is: the note beside each thing in the bin has its old path in it. Only the name we made is looked for.</summary>
    private static (string? Place, string? Note) InBin(string path)
    {
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        var bin = Path.Combine(Path.GetPathRoot(path)!, "$Recycle.Bin", sid);
        foreach (var note in Directory.EnumerateFiles(bin, "$I*").Where(static n => File.GetLastWriteTimeUtc(n) > DateTime.UtcNow.AddMinutes(-2)))
        {
            if (!Encoding.Unicode.GetString(File.ReadAllBytes(note)).Contains(path, StringComparison.OrdinalIgnoreCase)) continue;
            return (Path.Combine(bin, "$R" + Path.GetFileName(note)[2..]), note);
        }

        return (null, null);
    }

    // ---- pictures ----

    private static void Pictures(Application app, string folder, string? only)
    {
        Directory.CreateDirectory(folder);
        foreach (var light in new[] { false, true })
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var tone = light ? "light" : "dark";
            if (only is not null && only != tone) continue;
            var module = new StorageModule { OpenMemory = static () => PretendMemory };
            Picture((FrameworkElement)module.CreateWorkspaceView(), 760, 0, Path.Combine(folder, $"off-{tone}.png"));
            module.Start();
            Picture((FrameworkElement)module.CreateWorkspaceView(), 760, 0, Path.Combine(folder, $"start-{tone}.png"));

            foreach (var list in Enum.GetValues<DiskList>())
            {
                var (view, disk) = Pretend(module);
                disk.Pick(list);
                Picture(view, 760, 0, Path.Combine(folder, $"disk-{list}-{tone}.png"));
            }

            var (inside, page) = Pretend(module);
            page.Go(page.Pair.List.Shown.First());
            page.Pair.List.SelectedIndex = 0;
            Picture(inside, 760, 0, Path.Combine(folder, $"disk-inside-{tone}.png"));
            (inside, page) = Pretend(module);
            Picture(inside, 480, 0, Path.Combine(folder, $"disk-narrow-{tone}.png"));

            var memory = (StorageView)module.CreateWorkspaceView();
            memory.Show(StoragePage.Memory);
            Picture(memory, 760, 0, Path.Combine(folder, $"memory-{tone}.png"), v =>
            {
                Until(() => memory.Memory!.Now is not null);
                memory.Memory!.Pair.List.SelectedIndex = 1;
            });
        }
    }

    /// <summary>A page with a scan of an empty folder in it, filled with things nobody has.</summary>
    private static (StorageView View, DiskView Disk) Pretend(StorageModule module)
    {
        var view = (StorageView)module.CreateWorkspaceView();
        var disk = view.Disk!;
        var root = Directory.CreateDirectory(Path.Combine(Log.Directory, "Drive")).FullName;
        disk.Choose(root);
        disk.Begin();
        Until(() => disk.Scan!.Finished.IsCompleted);
        var tree = disk.Scan!.Tree;
        ulong number = 1000;
        var next = new List<int>();

        int[] Folders(int id, params (string Name, bool Online)[] names)
        {
            next.Clear();
            var batch = new DiskTree.Batch();
            foreach (var name in names) batch.Folders.Add(name);
            tree.Take(id, FolderState.Read, batch, 20, next);
            return [.. next];
        }

        void Files(int id, params (string Name, double Mb, int Days)[] files)
        {
            var batch = new DiskTree.Batch { Links = id % 3 };
            foreach (var (name, mb, days) in files)
                batch.Files.Add(new DiskTree.Batch.Found(name, (long)(mb * Mega), (long)(mb * Mega * 1.05), DateTime.UtcNow.AddDays(-days).ToFileTimeUtc(), number++, 0, Kinds.Of(name), false));
            for (var i = 0; i < 400; i++) batch.Files.Add(new DiskTree.Batch.Found(null, 20_000 + (i * 90), 24_000, 0, number++, 0, Kind.Other, false));
            tree.Take(id, FolderState.Read, batch, 60, next);
        }

        var top = Folders(0, ("Films", false), ("Pictures", false), ("Games", false), ("Work", false), ("Music", false), ("Backups", false), ("Old laptop", false), ("Locked away", false), ("Kept online", true));
        var films = Folders(top[0], ("Holidays", false), ("Series", false), ("Documentaries", false));
        Files(films[0], ("Beach 2019.mp4", 8400, 1800), ("Mountains 2021.mp4", 6100, 1200), ("Garden party.mov", 2200, 300));
        Files(films[1], ("Episode 1.mkv", 3100, 90), ("Episode 2.mkv", 3050, 90), ("Episode 3.mkv", 2990, 88), ("Episode 4.mkv", 3020, 85));
        Files(films[2], ("Oceans.mkv", 5200, 700));
        var pictures = Folders(top[1], ("2023", false), ("2024", false), ("2025", false), ("Scans", false));
        Files(pictures[0], ("Panorama.tif", 900, 800), ("IMG_0001.CR3", 45, 800));
        Files(pictures[1], ("Wedding.zip", 4300, 500), ("Album.psd", 1200, 480));
        Files(pictures[2], ("IMG_2201.CR3", 48, 40));
        Files(pictures[3], ("Letters.pdf", 640, 900));
        var games = Folders(top[2], ("Space Farmers", false), ("Chess", false));
        Files(games[0], ("world.pak", 12400, 20), ("sound.pak", 3900, 20), ("SpaceFarmers.exe", 110, 20));
        Files(games[1], ("chess.exe", 85, 400));
        Files(top[3], ("Plans.dwg", 310, 12), ("Budget with a rather long name that does not fit anywhere.xlsx", 24, 3), ("Presentation.pptx", 220, 30));
        Files(top[4], ("Concert.flac", 720, 2000), ("Lessons.wav", 510, 1500));
        Files(top[5], ("Laptop image.vhdx", 15800, 420), ("Phone.zip", 2600, 60));
        Files(top[6], ("Setup of something.exe", 430, 2400), ("Mail.pst", 3800, 1900));
        tree.Take(top[7], FolderState.Refused, new DiskTree.Batch(), 20, next);
        disk.Pick(DiskList.Kinds);
        disk.Pick(DiskList.Folders);
        return (view, disk);
    }

    private static (IReadOnlyList<ProcessRow> Rows, MemoryLists? Lists) PretendMemory()
    {
        var rows = new List<ProcessRow>();
        void Add(string name, params int[] mb)
        {
            var first = rows.Count + 10;
            foreach (var one in mb) rows.Add(new ProcessRow(rows.Count + 10, rows.Count + 10 == first ? 0 : first, 0, name + ".exe", $@"C:\Pretend\{name}\{name}.exe", (long)(one * Mega)));
        }

        Add("Browser", 420, 310, 280, 260, 190, 150, 90, 60);
        Add("Photo editor", 1350);
        Add("Office", 340, 80);
        Add("Chat", 260, 140, 90);
        Add("Music player", 180, 60);
        Add("Mail", 210);
        Add("Notes", 45);
        for (var i = 0; i < 60; i++) Add($"Service {i + 1}", 3 + (i % 17));
        rows.Add(new ProcessRow(5000, 0, 0, "Memory Compression", null, (long)(900 * Mega)));
        return (rows, new MemoryLists((long)(16000 * Mega), (long)(1900 * Mega), (long)(4300 * Mega), (long)(16384 * Mega)));
    }

    /// <summary>Drawn in memory. Nothing appears on the screen.</summary>
    /// <param name="height">Nothing for as tall as it wants to be.</param>
    private static void Picture(FrameworkElement view, double width, double height, string file, Action<FrameworkElement>? first = null)
    {
        const int Tallest = 2400;
        var frame = new Border { Child = view, Width = width + 32, Padding = new Thickness(16) };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        System.Windows.Documents.TextElement.SetFontFamily(frame, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        System.Windows.Documents.TextElement.SetFontSize(frame, TypeScale.Body);
        using var source = new HwndSource(new HwndSourceParameters("picture", (int)width + 32, Tallest) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = frame };
        Wait(0.4);
        first?.Invoke(view);
        Wait(0.3);
        frame.Measure(new Size(width + 32, Tallest));
        frame.Arrange(new Rect(0, 0, width + 32, height > 0 ? height : Math.Min(Tallest, frame.DesiredSize.Height)));
        Wait(0.4);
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

    private static void Until(Func<bool> so)
    {
        for (var began = Stopwatch.GetTimestamp(); !so() && Stopwatch.GetElapsedTime(began).TotalSeconds < 30;) Wait(0.05);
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
