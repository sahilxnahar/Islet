// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Preview.Tests;

/// <summary>Opening, following, closing and everything around it.</summary>
internal static partial class Checks
{
    /// <summary>A list of files to walk through, which can be made to take its time.</summary>
    private sealed class Shelf : ISelection
    {
        internal List<string?> Files { get; init; } = [];
        internal int At { get; set; }
        internal int Count { get; set; } = 1;
        internal ManualResetEventSlim Answers { get; } = new(true);

        public Selected Read(FileList list)
        {
            var at = At;
            Answers.Wait();
            return new Selected(at < Files.Count ? Files[at] : null, at < Files.Count ? Count : 0);
        }

        public Selected Move(FileList list, int by)
        {
            At = Math.Clamp(At + by, 0, Files.Count - 1);
            return Read(list);
        }
    }

    private sealed class Listener : IOpener
    {
        internal List<string> Did { get; } = [];

        public string? Question(Facts facts) => Opener.CanRunSomething(facts.Ending) ? "sure?" : null;

        public void Open(Facts facts, Action<string?> done) => Did.Add("open " + facts.Name);

        public void ShowInFolder(Facts facts, Action<string?> done) => Did.Add("show " + facts.Name);

        public string? CopyPath(Facts facts)
        {
            Did.Add("copy " + facts.Name);
            return null;
        }
    }

    private static readonly FileList SomeList = new(1, 2);

    private static Previewer Previewer(Shelf shelf, IOpener? opener = null) => new(shelf, opener ?? new Listener()) { OffScreen = true, Now = static () => SomeList };

    private static void OpenerChecks()
    {
        static Facts Of(string name, bool folder = false) => new(@"C:\nowhere\" + name) { Name = name, IsFolder = folder };
        var opener = new Opener();
        var asks = "a.exe a.bat a.cmd a.ps1 a.msi a.lnk a.reg a.vbs a.js a.py a.jar a.docm a.xlsm a.url a.scr a.iso a.EXE a.exe.".Split(' ').Where(n => opener.Question(Of(n)) is null);
        Is("anything that can run something asks first", string.Join(" ", asks), "");
        var quiet = "a.txt a.jpg a.pdf a.docx a.mp4 a.zip a.csv".Split(' ').Where(n => opener.Question(Of(n)) is not null);
        Is("documents, pictures and films do not", string.Join(" ", quiet), "");
        Check("nor does a folder, whatever it is called", opener.Question(Of("setup.exe", folder: true)) is null);

        ProcessStartInfo? started = null;
        Answer(new Opener(i => started = i, isElevated: false), Of("a b.txt"), out var problem);
        Check("a file is opened by the shell, as it is", started is { FileName: @"C:\nowhere\a b.txt", Arguments: "", UseShellExecute: true, WorkingDirectory: @"C:\nowhere" } && problem is null, started?.FileName);
        Answer(new Opener(i => started = i, isElevated: false), Of("Reports", folder: true), out _);
        Is("a folder with a backslash, or Reports.exe beside it would start", started!.FileName, @"C:\nowhere\Reports\");

        started = null;
        Answer(new Opener(i => started = i, isElevated: true), Of("a.txt"), out problem);
        Check("nothing is started as administrator", started is null && problem!.Contains("administrator", StringComparison.Ordinal), problem);
        Answer(new Opener(static _ => throw new Win32Exception(2), isElevated: false), Of("a.txt"), out problem);
        Is("a file that is gone says so", problem, "It is no longer there.");
        Answer(new Opener(static _ => throw new Win32Exception(1223), isElevated: false), Of("a.txt"), out problem);
        Is("saying no to Windows is not a failure", problem, null);
        Answer(new Opener(static _ => throw new InvalidOperationException("x"), isElevated: false), Of("a.txt"), out problem);
        Is("whatever else goes wrong is a sentence", problem, "Windows could not open it.");

        static void Answer(Opener opener, Facts facts, out string? problem)
        {
            string? said = null;
            var done = false;
            opener.Open(facts, p => (said, done) = (p, true));
            PumpUntil(() => done);
            problem = said;
        }
    }

    private static void ShowChecks()
    {
        var shelf = new Shelf { Files = [Make("s1.txt", "first"), Make("s2.exe", "second")] };
        var opener = new Listener();
        using var previewer = Previewer(shelf, opener);

        shelf.At = 5;
        previewer.Show(SomeList);
        PumpFor(0.3);
        Check("nothing selected, nothing happens", !previewer.IsOpen);
        previewer.Show(default);
        PumpFor(0.1);
        Check("nor when nobody knows where", !previewer.IsOpen);

        shelf.At = 0;
        previewer.Show(SomeList);
        Check("a file that is selected is shown", PumpUntil(() => previewer.Window?.Shown is TextContent));
        var window = previewer.Window!;
        Check("with its name, kind, size and lines", window.Words.Name == "s1.txt" && window.Title == "s1.txt" && window.Words.About.EndsWith("5 bytes  ·  1 line", StringComparison.Ordinal), window.Words.About);
        Check("the window does not take the keyboard, and is not on the taskbar", window is { ShowActivated: false, ShowInTaskbar: false });

        Press(window, "Open");
        Press(window, "Show in folder");
        Press(window, "Copy path");
        Is("the three buttons do what they say", string.Join(", ", opener.Did), "open s1.txt, show s1.txt, copy s1.txt");
        Is("copying says that it did", window.Words.Note, "Copied.");

        opener.Did.Clear();
        shelf.At = 1;
        previewer.Follow();
        Check("the selection moves on, and so does the preview", PumpUntil(() => window.Words.Name == "s2.exe" && window.Shown is CardContent));
        Is("what was said about the last one is gone", window.Words.Note, "");
        Press(window, "Open");
        Check("something that can run asks first", opener.Did.Count == 0 && window.Words.Question == "sure?");
        window.Pressed(Key.Escape, null);
        Check("Escape answers no, and closes nothing", previewer.IsOpen && opener.Did.Count == 0 && window.Words.Question is null);
        Press(window, "Open");
        shelf.At = 0;
        previewer.Follow();
        PumpUntil(() => window.Words.Name == "s1.txt");
        Check("a question about one file is not left standing over the next", window.Words.Question is null && opener.Did.Count == 0);
        shelf.At = 1;
        previewer.Follow();
        PumpUntil(() => window.Words.Name == "s2.exe");
        Press(window, "Open");
        Press(window, "Open it");
        Is("and yes opens it", string.Join(", ", opener.Did), "open s2.exe");

        shelf.Count = 3;
        previewer.Follow();
        Check("several selected are counted", PumpUntil(() => window.Words.About.EndsWith("one of 3 selected", StringComparison.Ordinal)), window.Words.About);

        previewer.Close();
        Check("closed, it is gone", !previewer.IsOpen && window.Shown is null);
        previewer.Follow();
        PumpFor(0.2);
        Check("and a move of the selection does not bring it back", !previewer.IsOpen);

        static void Press(PreviewWindow window, string name)
        {
            window.UpdateLayout();
            var button = All<Button>(window).Last(b => b.Content as string == name);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
    }

    private static IEnumerable<T> All<T>(DependencyObject under) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(under).OfType<DependencyObject>())
        {
            if (child is T found) yield return found;
            foreach (var below in All<T>(child)) yield return below;
        }
    }

    private static void FollowChecks()
    {
        var shelf = new Shelf { Files = [.. Enumerable.Range(0, 60).Select(static i => (string?)Make($@"walk\{i:00}.txt", $"number {i}"))] };
        using var previewer = Previewer(shelf);
        previewer.Show(SomeList);
        PumpUntil(() => previewer.Window?.Shown is not null);
        var window = previewer.Window!;
        var drawn = 0;
        previewer.Drawn += () => drawn++;

        for (var i = 1; i < 60; i++)
        {
            shelf.At = i;
            previewer.Follow();
            Pump();
        }

        Check("an arrow key held down ends on the right file", PumpUntil(() => window.Words.Name == "59.txt"));
        PumpFor(0.2);
        Check("and reads few of those in between", drawn < 30, $"{drawn}");

        drawn = 0;
        for (var i = 0; i < 5; i++)
        {
            previewer.Follow();
            PumpFor(0.06);
        }

        Is("the same file again is not read again", drawn, 0);
        File.WriteAllText(shelf.Files[59]!, "changed");
        File.SetLastWriteTimeUtc(shelf.Files[59]!, DateTime.UtcNow.AddMinutes(1));
        previewer.Follow();
        Check("unless it was saved meanwhile", PumpUntil(() => window.Shown is TextContent { Lines: [{ Text: "changed" }] }));

        window.Pressed(Key.Left, null);
        Check("an arrow key in the preview goes to the file before", PumpUntil(() => window.Words.Name == "58.txt"));
        File.Delete(shelf.Files[57]!);
        shelf.At = 57;
        previewer.Follow();
        Check("a file that has just gone says so", PumpUntil(() => window.Words.Note == "It is no longer there."), window.Words.Note);
        shelf.Files[56] = null;
        shelf.At = 56;
        previewer.Follow();
        PumpFor(0.2);
        Is("something that is not a file leaves what is there", window.Words.Name, "57.txt");
    }

    private static void LatestWinsChecks()
    {
        var shelf = new Shelf { Files = [Make("w1.txt", "one"), Make("w2.txt", "two")] };
        using var previewer = Previewer(shelf);

        // The first question is still waiting for Explorer when the second is answered.
        shelf.Answers.Reset();
        previewer.Show(SomeList);
        PumpFor(0.1);
        shelf.At = 1;
        previewer.Show(SomeList);
        PumpFor(0.1);
        shelf.Answers.Set();
        Check("of two answers that come in late, the last one asked for is shown", PumpUntil(() => previewer.Window?.Words.Name == "w2.txt"));
        PumpFor(0.2);
        Is("and stays", previewer.Window!.Words.Name, "w2.txt");

        previewer.Close();
        shelf.Answers.Reset();
        previewer.Show(SomeList);
        PumpFor(0.1);
        previewer.Dispose();
        shelf.Answers.Set();
        PumpFor(0.3);
        Check("an answer that comes after it was switched off opens nothing", !previewer.IsOpen);
    }

    /// <summary>A pipe with nobody at the other end: opening it works, and reading waits forever.</summary>
    private static void StuckChecks()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Folder, "stuck")).FullName;
        var shelf = new Shelf { Files = [folder, Make("after.txt", "still here")] };
        using var previewer = Previewer(shelf);
        for (var i = 0; i < 400; i++) Directory.CreateDirectory(Path.Combine(folder, $"{i}", "a"));

        previewer.Show(SomeList);
        PumpUntil(() => previewer.Window?.Shown is not null);
        Check("what a folder adds up to is written under it", PumpUntil(() => previewer.Window!.Words.About.Contains("0 files in 800 folders", StringComparison.Ordinal)), previewer.Window!.Words.About);
        shelf.At = 1;
        previewer.Follow();
        PumpUntil(() => previewer.Window!.Words.Name == "after.txt");
        shelf.At = 0;
        previewer.Follow();
        PumpUntil(() => previewer.Window!.Shown is TableContent);
        var began = Stopwatch.GetTimestamp();
        shelf.At = 1;
        previewer.Follow();
        Check("a folder that is still being counted holds nothing up", PumpUntil(() => previewer.Window!.Words.Name == "after.txt" && previewer.Window.Shown is TextContent) && Stopwatch.GetElapsedTime(began).TotalSeconds < 1, $"{Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms, of which {previewer.Took.TotalMilliseconds:0} after settling");
        PumpFor(0.4);
        Check("and what it comes to is not written under the next file", previewer.Window!.Words.About.EndsWith("1 line", StringComparison.Ordinal), previewer.Window.Words.About);
    }

    private static void WindowKeyChecks()
    {
        var shelf = new Shelf { Files = [Make("k.txt", "x")] };
        using var previewer = Previewer(shelf);
        var steps = new List<int>();

        foreach (var (key, name) in new[] { (Key.Space, "Space"), (Key.Escape, "Escape") })
        {
            Open().Pressed(key, null);
            Check($"{name} closes it from inside too", !previewer.IsOpen);
        }

        var window = Open();
        Check("Space on a button presses the button", !window.Pressed(Key.Space, new Button()) && previewer.IsOpen);
        window.Pressed(Key.Escape, new Button());
        Check("Escape closes from there", !previewer.IsOpen);

        window = Open();
        window.Step += steps.Add;
        Check("arrows on a slider move the slider", !window.Pressed(Key.Left, new Slider()) && steps.Count == 0);
        foreach (var key in new[] { Key.Up, Key.Left, Key.Down, Key.Right }) window.Pressed(key, null);
        Is("anywhere else they go through the files", string.Join(" ", steps), "-1 -1 1 1");
        Check("a letter is nobody's", !window.Pressed(Key.A, null));

        PreviewWindow Open()
        {
            previewer.Show(SomeList);
            PumpUntil(() => previewer.Window?.Shown is not null);
            return previewer.Window!;
        }
    }

    private static void PlaceChecks()
    {
        var room = new Size(1536, 816);
        PictureContent Picture(int width, int height) => new(BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Gray8, null, new byte[width * height], width));

        var wide = Place.Wanted(Picture(4000, 1000), 1, room);
        var tall = Place.Wanted(Picture(1000, 4000), 1, room);
        Check("a wide picture gets a wide window", wide.Width > wide.Height * 2 && wide.Width <= room.Width, $"{wide}");
        Check("a tall one a tall one", tall.Height > tall.Width && tall.Height <= room.Height, $"{tall}");
        Check("a tiny one still has room for the buttons", Place.Wanted(Picture(16, 16), 1, room) is { Width: >= 480, Height: >= 300 });
        Is("on a sharper monitor a picture is no larger than it is", Place.Wanted(Picture(1200, 800), 2, room).Width, 640);

        foreach (var scale in new[] { 1, 1.25, 1.5, 2, 3 })
        {
            var work = new ScreenRect(-1920, 40, 0, 1080);
            var at = Place.Middle(new Size(5000, 5000), scale, work);
            Check($"it never leaves the monitor, at {scale:0.##}", at.Left >= work.Left && at.Top >= work.Top && at.Right <= work.Right && at.Bottom <= work.Bottom, $"{at}");
        }
    }

    private static void MemoryChecks()
    {
        var kept = OpenAndClose();
        PumpUntil(() =>
        {
            Tidy.Now();
            return !kept.Exists(static w => w.IsAlive);
        }, 5);
        Is("after closing, neither the window, the picture nor the pages are left", kept.Count(static w => w.IsAlive), 0);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<WeakReference> OpenAndClose()
        {
            var kept = new List<WeakReference>();
            var shelf = new Shelf { Files = [Make("m.png", Encoded(new PngBitmapEncoder(), 800, 600)), Make("m.pdf", Pdf(4)), Make("m.csv", "a,b\n1,2\n"), Make("m.cs", "class A;")] };
            using var previewer = Previewer(shelf);
            previewer.Show(SomeList);
            PumpUntil(() => previewer.Window?.Shown is not null);
            for (; shelf.At < shelf.Files.Count; shelf.At++)
            {
                previewer.Follow();
                PumpUntil(() => previewer.Window!.Words.Name == Path.GetFileName(shelf.Files[shelf.At]));
                kept.Add(new WeakReference(previewer.Window!.Shown));
                kept.Add(new WeakReference(previewer.Window.View));
            }

            kept.Add(new WeakReference(previewer.Window));
            previewer.Close();
            Pump();
            return kept;
        }
    }

    private static void ModuleChecks()
    {
        using var module = new PreviewModule { Selection = new Shelf(), Opener = new Listener() };
        Check("it is off until somebody switches it on", !module.EnabledByDefault);
        Check("off, there is no hook, no preview and no command", module.Keys is null && module.Previewer is null && !module.Commands().Any());
        module.Stop();

        module.Start();
        Check("on, there is", module.Keys is not null && module.Previewer is { IsOpen: false });
        var command = module.Commands().Single();
        Check("one command, which can be run from the palette", command is { Id: "preview.show", OpensWindow: true, Confirm: null or "" });
        Is("without File Explorer in front it says what to do", command.Run(new ModuleCommandContext(IntPtr.Zero, static _ => { })), "Select a file in File Explorer first.");
        var shortcut = ShortcutRegistry.Shared.Bindings.Single(static s => s.Action.Id == "preview.show").Action;
        Check("a shortcut without keys, so that it takes nobody's", shortcut.Default == default);

        module.UseSpace(false);
        Check("without the Space key there is no hook at all", module.Keys is null && module.Previewer is not null);
        module.Stop();
        module.Start();
        Check("which it remembers", module.Keys is null && !new PreviewModule().Options.UseSpace);
        module.UseSpace(true);
        Check("and back", module.Keys is not null);
        module.Stop();
        Check("switched off, everything is gone", module.Keys is null && module.Previewer is null && !ShortcutRegistry.Shared.Bindings.Any(static s => s.Action.Id == "preview.show"));

        Is("another program that shows files on Space is named", PreviewModule.OtherPreview(static name => name == "QuickLook"), "QuickLook");
        Is("without one there is nothing to say", PreviewModule.OtherPreview(static _ => false), null);

        File.WriteAllText(Path.Combine(Log.Directory, "preview.json"), "{ not json");
        Check("a damaged file of choices is the usual choices", PreviewOptions.Load().UseSpace);
    }

    private static void PageChecks()
    {
        using var module = new PreviewModule { Selection = new Shelf(), Opener = new Listener() };
        var page = (FrameworkElement)module.CreateSettingsView();
        page.Measure(new Size(640, double.PositiveInfinity));
        page.Arrange(new Rect(page.DesiredSize));
        var tick = All<CheckBox>(page).Single();
        Check("the page has one choice, with a name", tick.IsChecked == true && NameOf(tick).Length > 0);
        tick.IsChecked = false;
        Check("which is kept", !PreviewOptions.Load().UseSpace && module.Keys is null);
        tick.IsChecked = true;

        // Every control of the window, over every kind of content.
        var shelf = new Shelf
        {
            Files = [Make("n.png", Encoded(new PngBitmapEncoder(), 80, 60)), Make("n.pdf", Pdf(2)), Make("n.csv", "a,b\n1,2\n"), Make("n.md", "# hi"), Make("n.txt", "hi"), Make("n.zip", Zip(("a", "b"))), Make("n.exe", "x")],
        };
        using var previewer = Previewer(shelf);
        previewer.Show(SomeList);
        PumpUntil(() => previewer.Window?.Shown is not null);
        var nameless = new List<string>();
        for (; shelf.At < shelf.Files.Count; shelf.At++)
        {
            previewer.Follow();
            PumpUntil(() => previewer.Window!.Words.Name == Path.GetFileName(shelf.Files[shelf.At]));
            previewer.Window!.UpdateLayout();
            nameless.AddRange(All<Control>(previewer.Window).Where(static c => c is ButtonBase or RangeBase or ItemsControl or TextBoxBase && NameOf(c).Length == 0).Select(c => $"{shelf.Files[shelf.At]}: {c.GetType().Name}"));
        }

        Is("every control says what it is to a screen reader", string.Join(", ", nameless), "");

        static string NameOf(Control control) => UIElementAutomationPeer.CreatePeerForElement(control)?.GetName() ?? "";
    }

    private static void SourceChecks()
    {
        var folder = Source();
        var code = Directory.GetFiles(folder, "*.cs").ToDictionary(static f => Path.GetFileName(f), File.ReadAllText);
        string With(string word) => string.Join(" ", code.Where(c => c.Value.Contains(word, StringComparison.Ordinal)).Select(static c => c.Key));

        Is("only the button starts anything", With("Process.Start("), "Opener.cs");
        Is("nothing goes near the network", With("HttpClient") + With("WebRequest") + With("System.Net") + With("Sockets"), "");
        Is("nothing draws a web page or loads a preview handler", With("WebBrowser") + With("WebView") + With("IPreviewHandler") + With("XamlReader"), "");
        Is("nothing is written but the choices", With("AtomicFile") + With(" File.Write") + With("FileMode.Create") + With("File.Delete") + With("File.Move"), "PreviewOptions.cs");
        Is("PDF pages are not drawn the way that stops Islet from ever ending", With("RenderToStreamAsync("), "");
        Check("the files are opened in one place", With("CreateFile(") == "Disk.cs" && With("File.OpenRead") + With("File.Open(") == "", With("CreateFile("));
        Check("no more than a type of exception goes in the log", !code.Values.SelectMany(static c => c.Split('\n')).Any(static l => l.Contains("Log.Write", StringComparison.Ordinal) && (l.Contains("Path}", StringComparison.Ordinal) || l.Contains("path}", StringComparison.Ordinal))));

        static string Source([CallerFilePath] string here = "") => Path.GetDirectoryName(Path.GetDirectoryName(here))!;
    }
}
