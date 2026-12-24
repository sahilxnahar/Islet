// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.FolderRules.Harness;

/// <summary>
/// The parts only a real Windows can answer, on folders made here and nowhere else.
/// Usage: watch | bin | large | idle | pictures FOLDER
/// </summary>
internal static class Program
{
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // As Islet does.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        switch (args.FirstOrDefault())
        {
            case "watch": Watch(); break;
            case "bin": Bin(); break;
            case "large": Large(); break;
            case "idle": Idle(); break;
            case "pictures" when args.Length > 1: Pictures(app, args[1]); break;
            default: Console.WriteLine("watch | bin | large | idle | pictures FOLDER"); return 2;
        }

        if (File.Exists(Log.FilePath)) Console.WriteLine(File.ReadAllText(Log.FilePath));
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(saw is null ? "" : $"  ({saw})")}");
    }

    private static string Folder(string name) => Directory.CreateDirectory(Path.Combine(Log.Directory, "files", name)).FullName;

    private static string In(string folder) => string.Join(", ", Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).Order());

    /// <summary>The real thing, except that a temporary folder may be tidied, which the real one refuses.</summary>
    /// <param name="ahead">How far the clock is ahead, so that what was made just now has settled.</param>
    private static FolderRulesModule Module(List<string> told, TimeSpan ahead = default) => new()
    {
        OpenPace = () => new Clock(ahead),
        OpenPlaces = static () => new Places([], Path.Combine(Log.Directory, "nobody"), static () => []),
        ShowNotice = told.Add,
    };

    private sealed class Clock(TimeSpan ahead) : IPace
    {
        private readonly WindowsPace _real = new();

        public DateTime UtcNow => _real.UtcNow + ahead;

        public void Arm(TimeSpan? after, Action due) => _real.Arm(after, due);

        public void Away(Action work, Action back) => _real.Away(work, back);

        public void Here(Action what) => _real.Here(what);

        public IDisposable? Watch(string folder, bool below, Action changed) => _real.Watch(folder, below, changed);
    }

    // ---- real time ----

    /// <summary>Takes about two minutes: a first look, and a second because the file had not settled at the first.</summary>
    private static void Watch()
    {
        var (folder, to) = (Folder("Downloads"), Folder("Sorted"));
        var told = new List<string>();
        using var module = Module(told);
        module.Start();
        module.SwitchOn(new FolderRule { Name = "Sort", Folder = folder, To = to, Sub = SubFolder.Type }, new Plan(), doThem: true);

        // As Chrome does: under another name while it comes, bit by bit, then renamed.
        var arriving = Path.Combine(folder, "Report.pdf.crdownload");
        using (var writing = new FileStream(arriving, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            for (var i = 0; i < 20; i++)
            {
                writing.Write(new byte[50_000]);
                writing.Flush();
                Wait(0.3);
            }
        }

        File.Move(arriving, Path.Combine(folder, "Report.pdf"));
        var there = Stopwatch.GetTimestamp();

        // And one that a program keeps open all the time.
        var busy = new FileStream(Path.Combine(folder, "Letter.docx"), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        busy.Write(new byte[1000]);
        busy.Flush();

        var moved = Path.Combine(to, "Documents", "Report.pdf");
        while (!File.Exists(moved) && Stopwatch.GetElapsedTime(there).TotalSeconds < 150) Wait(0.5);
        var after = Stopwatch.GetElapsedTime(there).TotalSeconds;
        Wait(0.5);
        Check("a finished download is moved, and not before it has settled", File.Exists(moved) && after >= Planner.Settled.TotalSeconds - 1, $"{after:0} s after it was complete");
        Check("whole", new FileInfo(moved) is { Exists: true, Length: 1_000_000 });
        Check("what a program has open stays", In(folder) == "Letter.docx", In(folder));
        Check("it was said once", told.Count == 1, string.Join(" | ", told));
        busy.Dispose();
        module.Undo(module.LastRun()!);
        Wait(1);
        Check("undone", In(folder) == "Letter.docx, Report.pdf", In(folder));
        module.Stop();
    }

    // ---- the real Recycle Bin ----

    /// <summary>One small file of our own goes in and comes out again. Nothing else in the bin is looked at.</summary>
    private static void Bin()
    {
        var folder = Folder("Old things");
        var path = Path.Combine(folder, "Folder rules check.txt");
        File.WriteAllText(path, "still wanted");
        var told = new List<string>();
        using var module = Module(told, TimeSpan.FromMinutes(5));
        module.Start();
        var rule = new FolderRule { Name = "Old", Folder = folder, Do = Deed.Recycle, Days = 2 };
        Plan? plan = null;
        module.Keeper.Preview(rule, p => plan = p, default);
        Until(() => plan is not null);
        Check("new today, so it is not for the bin", plan!.Refused is null && plan.Steps.Count == 0, plan.Refused);

        File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-3));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-3));
        plan = null;
        module.Keeper.Preview(rule, p => plan = p, default);
        Until(() => plan is not null);
        Lately? how = null;
        module.SwitchOn(rule, plan!, doThem: true, h => how = h);
        Until(() => how is not null);
        Check("three days old, it goes", how is { Done: 1 } && !File.Exists(path), how?.Refused);
        if (module.LastRun() is not { } run) return;

        var place = run.Files[0].To;
        Check("into the Recycle Bin, and it is there", place.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) && File.Exists(place));
        var undone = false;
        module.Undo(run, (_, _) => undone = true);
        Until(() => undone);
        Check("and it comes back as it was", File.Exists(path) && File.ReadAllText(path) == "still wanted");
        Check("with nothing of it left in the bin", !File.Exists(place) && !File.Exists(place.Replace("$R", "$I", StringComparison.Ordinal)));
        module.Stop();
    }

    // ---- many files ----

    private static void Large()
    {
        const int Many = 5000;
        var (folder, to) = (Folder("Downloads"), Folder("Sorted"));
        for (var i = 0; i < Many; i++) File.WriteAllText(Path.Combine(folder, $"File {i:0000}.{(i % 3 == 0 ? "jpg" : i % 3 == 1 ? "pdf" : "zip")}"), "x");
        var places = new Places([], Path.Combine(Log.Directory, "nobody"), static () => []);
        var history = History.Load();
        var later = DateTime.UtcNow.AddHours(1);
        var rule = new FolderRule { Folder = folder, To = to, Sub = SubFolder.Type };
        Plan plan = new();
        foreach (var time in new[] { "first", "second" })
        {
            var began = Stopwatch.GetTimestamp();
            plan = new Planner(places, () => later).Make(rule, [], [], history.IsHandled, default);
            Console.WriteLine($"  looking at {Many} files, {time} time: {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms, {plan.Steps.Count} to move");
        }

        var start = Stopwatch.GetTimestamp();
        var run = new Runner(history, new Recycler(), () => later).Do(rule, plan.Steps, asked: true, default);
        Console.WriteLine($"  moving them: {Stopwatch.GetElapsedTime(start).TotalSeconds:0.0} s, {run!.Done} done");
        Check("all of them", run.Done == Many && Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).Count() == Many);
        start = Stopwatch.GetTimestamp();
        var (_, not) = new Runner(history, new Recycler(), () => later).Undo(run);
        Console.WriteLine($"  and back: {Stopwatch.GetElapsedTime(start).TotalSeconds:0.0} s");
        Check("all of them back", not.Count == 0 && Directory.EnumerateFiles(folder).Count() == Many);
    }

    // ---- what waiting costs ----

    private static void Idle()
    {
        var me = Process.GetCurrentProcess();
        Wait(2);
        var before = Now();
        using var module = Module([]);
        module.Start();
        Wait(3);
        Tell("on, with no rule", before);

        module.SwitchOn(new FolderRule { Folder = Folder("a"), To = Folder("b") }, new Plan(), doThem: true);
        module.SwitchOn(new FolderRule { Folder = Folder("c"), To = Folder("d"), Days = 3 }, new Plan(), doThem: true);
        Wait(Keeper.AfterChange.TotalSeconds + 5);
        Tell("two rules on, one about age", before);
        var began = Now();
        Wait(30);
        var now = Now();
        Console.WriteLine($"  processor in 30 s of waiting: {now.Cpu - began.Cpu:0} ms");
        module.Stop();
        Wait(2);
        Tell("off again", before);

        (double Memory, int Threads, double Cpu) Now()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            me.Refresh();
            return (me.PrivateMemorySize64 / 1048576.0, me.Threads.Count, me.TotalProcessorTime.TotalMilliseconds);
        }

        void Tell(string what, (double Memory, int Threads, double Cpu) from)
        {
            var at = Now();
            Console.WriteLine($"  {what}: {at.Memory - from.Memory:+0.0;-0.0} MB, {at.Threads - from.Threads:+0;-0;0} threads");
        }
    }

    // ---- pictures ----

    private static void Pictures(Application app, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var light in new[] { false, true })
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var tone = light ? "light" : "dark";
            var (downloads, pictures) = (Folder($"{tone} Downloads"), Folder($"{tone} Pictures"));
            foreach (var (name, text) in new[] { ("Holiday 1.jpg", "1"), ("Holiday 2.jpg", "22"), ("Garden.png", "3"), ("Invoice March.pdf", "4"), ("Setup.exe", "5"), ("Film.mp4.crdownload", "6"), ("Radio.lnk", "7") })
            {
                var path = Path.Combine(downloads, name);
                File.WriteAllText(path, text);
                File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-40));
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-40));
            }

            foreach (var file in Directory.GetFiles(Log.Directory, "folder-rules*")) File.Delete(file);
            using var module = Module([], TimeSpan.FromMinutes(5));
            Picture((FrameworkElement)module.CreateWorkspaceView(), 760, 0, Path.Combine(folder, $"empty-{tone}.png"));
            module.Start();
            var sort = new FolderRule { Name = "Pictures by month", Folder = downloads, Groups = [Group.Pictures], To = pictures, Sub = SubFolder.Month };
            var old = new FolderRule { Folder = downloads, Groups = [Group.Installers], Do = Deed.Recycle, Days = 30 };
            var date = new FolderRule { Name = "Date in front of invoices", Folder = downloads, Words = ["invoice"], Do = Deed.Rename, Pattern = "{date} {name}" };

            var page = (FolderRulesView)module.CreateWorkspaceView();
            page.Edit(sort, isNew: true);
            Picture(page, 760, 0, Path.Combine(folder, $"editor-{tone}.png"));
            page = (FolderRulesView)module.CreateWorkspaceView();
            page.Edit(date, isNew: true);
            Picture(page, 760, 0, Path.Combine(folder, $"editor-rename-{tone}.png"));

            page = (FolderRulesView)module.CreateWorkspaceView();
            page.SeeWhat(sort);
            Wait(0.5);
            Picture(page, 760, 0, Path.Combine(folder, $"plan-{tone}.png"));

            Do(module, sort);
            Do(module, date);
            module.SaveOff(old);
            File.Delete(Path.Combine(pictures, In(pictures).Split(", ")[0]));
            page = (FolderRulesView)module.CreateWorkspaceView();
            Picture(page, 760, 0, Path.Combine(folder, $"rules-{tone}.png"));
            Picture((FrameworkElement)module.CreateSettingsView(), 760, 0, Path.Combine(folder, $"settings-{tone}.png"));

            // The two notices, without a window of theirs.
            var said = new FolderNotice(static _ => { }, static () => { });
            said.Say(Wording.Did(sort, 3), module.LastRun());
            Notice(said, $"notice-{tone}.png");
            said = new FolderNotice(static _ => { }, static () => { });
            said.Say(Wording.Asks(sort, 214), null);
            Notice(said, $"notice-asks-{tone}.png");
            module.Stop();

            void Notice(FolderNotice notice, string file)
            {
                var inside = (FrameworkElement)notice.Content;
                notice.Content = null;
                Picture(inside, 392, 0, Path.Combine(folder, file));
                notice.Close();
            }
        }

        static void Do(FolderRulesModule module, FolderRule rule)
        {
            Plan? plan = null;
            module.Keeper.Preview(rule, p => plan = p, default);
            Until(() => plan is not null);
            Lately? how = null;
            module.SwitchOn(rule, plan!, doThem: true, h => how = h);
            Until(() => how is not null);
        }
    }

    /// <summary>Drawn in memory. Nothing appears on the screen.</summary>
    /// <param name="height">Nothing for as tall as it wants to be.</param>
    private static void Picture(FrameworkElement view, double width, double height, string file)
    {
        const int Tallest = 2400;
        var frame = new Border { Child = view, Width = width + 32, Padding = new Thickness(16) };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        System.Windows.Documents.TextElement.SetFontFamily(frame, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        System.Windows.Documents.TextElement.SetFontSize(frame, TypeScale.Body);
        using var source = new HwndSource(new HwndSourceParameters("picture", (int)width + 32, Tallest) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = frame };
        Wait(0.6);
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
