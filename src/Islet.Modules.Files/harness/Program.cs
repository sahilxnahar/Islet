// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Files.Harness;

/// <summary>
/// The real page, outside the Islet host, worked the way a screen reader works it: through
/// UI Automation, with no mouse and no keyboard. The window is off every screen and never
/// takes the focus from whoever is using the computer.
///
///   --page &lt;folder&gt; [--light]   work all three tools on files made for the run, save a
///                                  picture of each, and check every control has a name
///
/// It stops before the button that sends files to the Recycle Bin; run-checks.ps1 -Live
/// does that part.
/// </summary>
internal static class Program
{
    private static int _failed;
    private static string _pictures = "";
    private static Window _window = null!;
    private static readonly List<string> Bindings = [];

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // Started a second time by this program, to hold one of its files open.
        if (args is ["--hold", var file])
        {
            using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            var holder = new Window { Title = "Harness", Left = -20000, Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false };
            holder.Loaded += (_, _) => holder.Dispatcher.BeginInvoke(() => Console.WriteLine("ready"));
            ThreadPool.QueueUserWorkItem(_ => { Console.In.ReadLine(); Environment.Exit(0); });
            new Application().Run(holder);
            return 0;
        }

        if (args.Length < 2 || args[0] != "--page") { Console.Error.WriteLine("--page <folder for the pictures> [--light]"); return 2; }

        _pictures = Directory.CreateDirectory(args[1]).FullName;
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(new Listener());
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, args.Contains("--light"));

        var root = Path.Combine(Path.GetTempPath(), "islet-files-harness-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        root = Disk.RealFolder(root)!;

        app.Dispatcher.InvokeAsync(async () =>
        {
            // Nothing here may wait for ever, whatever goes wrong.
            var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            limit.Tick += (_, _) => { Console.WriteLine("FAILED out of time"); Environment.Exit(1); };
            limit.Start();

            try { await Work(root); }
            catch (Exception ex) { Expect($"no exception, but {ex}", false); }
            finally { app.Shutdown(); }
        });
        app.Run();

        Expect($"no binding errors {string.Join(" / ", Bindings.Distinct().Take(3))}", Bindings.Count == 0);
        Directory.Delete(root, recursive: true);
        return _failed == 0 ? 0 : 1;
    }

    private sealed class Listener : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message) => Bindings.Add(message ?? "");
    }

    private static async Task Work(string root)
    {
        var module = new FilesModule();
        var commands = module.Commands().ToDictionary(c => c.Id);
        Expect("three commands", commands.Count == 3);

        // The palette opens a page that has not been built yet, and then one that has.
        object? page = null;
        var context = new ModuleCommandContext(IntPtr.Zero, _ => page ??= module.CreateWorkspaceView());
        commands["files.in-use"].Run(context);
        var view = (FilesView)page!;

        var frame = new Border { Padding = new Thickness(22), Child = view };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        _window = new Window
        {
            Title = "Islet — Files (harness)", Width = 860, Height = 1000, Left = -20000, Top = 0, ShowActivated = false,
            ShowInTaskbar = false, WindowStyle = WindowStyle.None, Content = frame,
        };
        _window.Show();
        Expect("a command opens the page at its own tool", Find<InUseView>().Any());
        commands["files.rename"].Run(context);
        await Settle();
        Expect("and moves a page that is already open", Find<RenameView>().Any());

        await Rename(root);
        await Duplicates(root, commands["files.duplicates"], context);
        await InUse(root, commands["files.in-use"], context);
    }

    // ---- rename ------------------------------------------------------------

    private static async Task Rename(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "photos")).FullName;
        for (var i = 1; i <= 12; i++) File.WriteAllText(Path.Combine(folder, $"IMG_{i}.JPG"), $"{i}");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "notes");

        var view = Find<RenameView>().Single();
        CheckNames("rename, empty");
        await view.AddAsync([folder]);
        Named<TextBox>("Find in the name").Text = "IMG_";
        Named<TextBox>("Replace it with").Text = "Beach?";
        await Until(() => view.IsSettled && view.Plan.Rows.Count == 13);
        Expect("a name that is not allowed stops the button", view.Plan.Refused == 12 && !Named<Button>("Rename 0 files", any: true).IsEnabled);
        await Picture("rename-refused");

        Named<TextBox>("Replace it with").Text = "Beach ";
        Named<ComboBox>("Number").SelectedIndex = 1;
        Named<ComboBox>("Date").SelectedIndex = 2;
        await Until(() => view.IsSettled && view.Plan.Ready == 13);
        CheckNames("rename, everything open");
        await Picture("rename");
        Expect("2 before 10", view.Plan.Rows[1].OldName == "IMG_2.JPG" && view.Plan.Rows[1].NewName.StartsWith("002 Beach 2 ", StringComparison.Ordinal));

        Press(Named<Button>("Rename 13 files"));
        await Until(() => view.IsSettled && !File.Exists(Path.Combine(folder, "IMG_1.JPG")));
        await Until(() => Find<Button>().Any(b => AutomationProperties.GetName(b) == "Undo the last rename (13 files)" && b.IsVisible));
        Expect("renamed, and the list is empty", Directory.GetFiles(folder, "*Beach*").Length == 12 && view.Plan.Rows.Count == 0);
        await Picture("rename-done");

        Press(Named<Button>("Undo the last rename (13 files)"));
        await Until(() => view.IsSettled && File.Exists(Path.Combine(folder, "IMG_1.JPG")));
        Expect("undone", Directory.GetFiles(folder, "IMG_*").Length == 12 && File.ReadAllText(Path.Combine(folder, "IMG_12.JPG")) == "12");
        await Until(() => !Find<Button>().Any(b => b.IsVisible && ((b.Content as string) ?? "").StartsWith("Undo", StringComparison.Ordinal)));
        Expect("and undo is not offered again", true);

        // Islet killed in the middle, and the page opened afterwards.
        var journal = new RenameJournal();
        var items = RenameList.Collect([folder], false, []).Items;
        var steps = 0;
        try
        {
            new RenameRunner(journal, (from, to) => ++steps == 6 ? throw new InvalidOperationException() : Disk.Move(from, to))
                .Run(RenamePlan.Build(items, new RenameRules { Find = "IMG", Replace = "X" }));
        }
        catch (InvalidOperationException) { }

        var second = new RenameView();
        ((Border)_window.Content).Child = second;
        await Until(() => Find<Button>().Any(b => b.IsVisible && (b.Content as string) == "Put the old names back"));
        await Picture("rename-interrupted");
        Press(Named<Button>("Put the old names back"));
        await Until(() => second.IsSettled && Directory.GetFiles(folder, "IMG_*").Length == 12);
        Expect("an interrupted rename is offered back when the page opens", true);

        // Enough files to show whether the list makes a control for every one.
        var many = Directory.CreateDirectory(Path.Combine(root, "many")).FullName;
        for (var i = 0; i < 3000; i++) File.WriteAllText(Path.Combine(many, $"f{i}.txt"), "");
        var watch = Stopwatch.StartNew();
        await second.AddAsync([many]);
        await Until(() => second.IsSettled && second.Plan.Rows.Count == 3000);
        await Settle();
        Expect($"3,000 files shown in {watch.ElapsedMilliseconds} ms as {Find<ListBoxItem>().Count()} rows", Find<ListBoxItem>().Count() < 100);
    }

    // ---- duplicates --------------------------------------------------------

    private static async Task Duplicates(string root, ModuleCommand command, ModuleCommandContext context)
    {
        // The module's own page first, to see it opens; then one that is allowed into TEMP.
        command.Run(context);
        var view = new DuplicatesView(_ => false);
        ((Border)_window.Content).Child = view;

        var folder = Directory.CreateDirectory(Path.Combine(root, "twice", "Old laptop")).Parent!.FullName;
        var film = new byte[3_000_000];
        new Random(1).NextBytes(film);
        foreach (var name in new[] { "holiday.mp4", "holiday (1).mp4", @"Old laptop\holiday.mp4" }) File.WriteAllBytes(Path.Combine(folder, name), film);
        File.WriteAllText(Path.Combine(folder, "letter.txt"), "Dear");
        File.WriteAllText(Path.Combine(folder, "letter copy.txt"), "Dear");
        File.SetLastWriteTime(Path.Combine(folder, "holiday (1).mp4"), DateTime.Now.AddDays(-30));

        view.Add([folder]);
        await view.ScanAsync();
        await Settle();
        CheckNames("duplicates");
        Expect("two sets, nothing ticked", view.Sets.Count == 2 && Boxes().Count == 5 && Boxes().TrueForAll(b => b.IsChecked == false));
        Expect("and nothing to press", !Button("Move to the Recycle Bin").IsEnabled);

        // Through UI Automation, as a screen reader does it.
        var films = Boxes().Take(3).ToList();
        foreach (var box in films) Toggle(box);
        await Settle();
        Expect("the third of three will not be ticked, and its box shows it", films.Select(b => b.IsChecked == true).SequenceEqual([true, true, false]));
        Expect("and the page says why", Find<TextBlock>().Any(t => t.Text.StartsWith("One copy has to stay", StringComparison.Ordinal)));
        Expect("the button can be pressed now", Button("Move to the Recycle Bin").IsEnabled);
        await Picture("duplicates");

        Press(Button("Move to the Recycle Bin"));
        await Settle();
        Expect("it asks first", Find<Button>().Any(b => b.IsVisible && (b.Content as string) == "Keep them"));
        await Picture("duplicates-question");
        Press(Button("Keep them"));
        await Settle();
        Expect("and keeping them keeps them", Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length == 5);

        Press(Button("Tick all but the oldest"));
        await Settle();
        Expect("all but the oldest", view.Sets[0].Rows.Where(r => !r.IsHeading && !r.Ticked).Single().Title == "holiday (1).mp4");
        Press(Button("Clear the ticks"));
        await Settle();
        Expect("cleared", Boxes().TrueForAll(b => b.IsChecked == false));
    }

    private static List<CheckBox> Boxes() => [.. Find<CheckBox>().Where(b => b.IsVisible && AutomationProperties.GetName(b).StartsWith("Remove ", StringComparison.Ordinal))];

    // ---- in use ------------------------------------------------------------

    private static async Task InUse(string root, ModuleCommand command, ModuleCommandContext context)
    {
        command.Run(context);
        var view = new InUseView();
        ((Border)_window.Content).Child = view;

        var folder = Directory.CreateDirectory(Path.Combine(root, "open")).FullName;
        var file = Path.Combine(folder, "report.docx");
        File.WriteAllText(file, "x");

        await view.AskAsync(file);
        Expect("nothing has it open", Find<TextBlock>().Any(t => t.Text == "Windows says no program has this file open."));

        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
        start.ArgumentList.Add("--hold");
        start.ArgumentList.Add(file);
        using var holder = Process.Start(start)!;
        try
        {
            await holder.StandardOutput.ReadLineAsync();
            await view.AskAsync(folder);
            await Settle();
            CheckNames("in use");
            await Picture("in-use");

            Press(Button("Ask it to close"));
            await Settle();
            Expect("it says what closing means first", !holder.HasExited && Button("Leave it open").IsVisible);
            await Picture("in-use-question");
            Press(Find<Button>().Single(b => b.IsVisible && AutomationProperties.GetName(b).StartsWith("Yes, ask", StringComparison.Ordinal)));
            await Until(() => holder.HasExited);
            await Until(() => Find<TextBlock>().Any(t => t.Text.EndsWith("has closed.", StringComparison.Ordinal)));
            Expect("it closed, and the page says so", true);
        }
        finally
        {
            if (!holder.HasExited) holder.Kill();
        }
    }

    // ---- small pieces ------------------------------------------------------

    private static void Expect(string what, bool good)
    {
        if (!good) _failed++;
        Console.WriteLine($"{(good ? "ok    " : "FAILED")} {what}");
    }

    private static async Task Settle()
    {
        await Task.Delay(50);
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        _window.UpdateLayout();
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200; i++)
        {
            await Settle();
            if (done()) return;
        }

        throw new TimeoutException("the page never got there");
    }

    private static IEnumerable<T> Find<T>() where T : DependencyObject => Below(_window).OfType<T>();

    private static T Named<T>(string name, bool any = false) where T : Control =>
        any ? Find<T>().First(c => AutomationProperties.GetName(c).StartsWith("Rename", StringComparison.Ordinal))
            : Find<T>().Single(c => c.IsVisible && (AutomationProperties.GetName(c) == name || ((c as ContentControl)?.Content as string) == name));

    private static Button Button(string text) => Find<Button>().Single(b => b.IsVisible && (b.Content as string) == text);

    private static void Press(Button button)
    {
        if (!button.IsEnabled) throw new InvalidOperationException($"{button.Content} is not enabled");
        ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
    }

    private static void Toggle(CheckBox box) => ((IToggleProvider)new CheckBoxAutomationPeer(box)).Toggle();

    private static void CheckNames(string where)
    {
        var names = Find<Control>().Where(c => c.Focusable && c.IsVisible && c is not ScrollViewer)
            .Select(c => (Control: c, Name: UIElementAutomationPeer.CreatePeerForElement(c)?.GetName() ?? "")).ToList();
        var bad = names.Where(n => !n.Name.Any(char.IsLetter)).Select(n => n.Control.GetType().Name)
            .Concat(names.GroupBy(n => (n.Name, n.Control.GetType())).Where(g => g.Count() > 1).Select(g => $"{g.Count()} times {g.Key.Name}")).ToList();
        Expect($"{where}: {names.Count} controls, each with a name of its own {string.Join("; ", bad)}", bad.Count == 0);
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }

    private static async Task Picture(string name)
    {
        await Settle();
        var bitmap = new RenderTargetBitmap((int)_window.ActualWidth, (int)_window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(_window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(_pictures, name + ".png"));
        encoder.Save(file);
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
}
