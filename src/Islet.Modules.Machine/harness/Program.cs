// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Machine.Harness;

/// <summary>
/// The page in a window of its own, with the real palette.
///
/// Also <c>--dump</c>, which prints every fact and every verdict as text. That one
/// is the useful half: it is how the service was checked against this actual laptop
/// — the board, the single display, the two graphics adapters, the battery, the
/// fan report left by the elevated probe — without a window and without the host.
///
///   --dump             print the facts and the verdicts, then exit
///   --shot &lt;path&gt; render the window to a PNG and exit
///   --scroll &lt;n&gt;  scroll down n pixels before the picture is taken
///   --light            use the light palette instead of the dark one
///   --height &lt;n&gt;  window height, for a taller picture
///
/// Nothing here elevates, writes a setting or touches the network.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // The page's own probes come from the module, so register them either way.
        MachineProbes.Register();

        if (Array.IndexOf(args, "--dump") >= 0) return Dump();

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        LoadTheme(app, Array.IndexOf(args, "--light") >= 0);

        var module = new MachineModule();
        module.Start();

        var shot = ArgValue(args, "--shot");

        app.Startup += (_, _) =>
        {
            var view = (FrameworkElement)module.CreateWorkspaceView();

            var window = new Window
            {
                Title = "Islet — This machine (harness)",
                Width = 820,
                Height = int.TryParse(ArgValue(args, "--height"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var tall) ? tall : 980,
                Content = new Border { Padding = new Thickness(22), Child = view },
            };

            window.SetResourceReference(Control.BackgroundProperty, "Bg");
            app.MainWindow = window;
            window.Show();

            if (shot is null) return;

            // One idle pass, so the layout has run before the picture is taken.
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
            {
                Interval = TimeSpan.FromMilliseconds(500),
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();

                if (int.TryParse(ArgValue(args, "--scroll"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var down)
                    && FindScroller(view) is { } scroller)
                {
                    scroller.ScrollToVerticalOffset(down);
                    scroller.UpdateLayout();
                }

                Shoot(window, shot);
                app.Shutdown();
            };
            timer.Start();
        };

        return app.Run();
    }

    private static int Dump()
    {
        var facts = Capabilities.Current;

        Console.WriteLine(facts.Firmware.ModelLine);
        Console.WriteLine(MachineWording.Subtitle(facts));
        Console.WriteLine($"  board     {facts.Firmware.BoardLine}");
        Console.WriteLine($"  firmware  {facts.Firmware.BiosLine}");
        Console.WriteLine($"  windows   {WindowsVersion.Describe()}");
        Console.WriteLine($"  chassis   {facts.Chassis.Kind} — {facts.Chassis.Evidence}");
        Console.WriteLine($"  battery   {MachineWording.Battery(facts.Battery, facts.Chassis)}");

        foreach (var screen in facts.Screens) Console.WriteLine($"  screen    {MachineWording.Display(screen)}");
        foreach (var adapter in facts.Adapters)
            Console.WriteLine($"  graphics  {adapter.Name} — {MachineWording.AdapterKind(adapter.Class)}");
        foreach (var drive in facts.Drives) Console.WriteLine($"  drive     {drive.Drive} {MachineWording.Drive(drive)}");

        Console.WriteLine();
        foreach (var (question, finding) in facts.Answers)
        {
            Console.WriteLine($"  {question,-22}{finding.Headline}");
            Console.WriteLine($"      {finding.Detail}");
            Console.WriteLine($"      ← {finding.Probe}");
        }

        var verdicts = MachineQuestions.Verdicts(facts);
        Console.WriteLine();
        Console.WriteLine(MachineWording.VerdictSummary(verdicts));
        foreach (var verdict in verdicts)
            Console.WriteLine($"  {verdict.ModuleId,-11}{verdict.Name,-44}{verdict.Finding.Headline}");

        return 0;
    }

    /// <summary>The page's own scroller, so a picture can be taken of its lower half.</summary>
    private static ScrollViewer? FindScroller(DependencyObject root)
    {
        if (root is ScrollViewer found) return found;

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindScroller(System.Windows.Media.VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        }

        return null;
    }

    private static void Shoot(Window window, string path)
    {
        var width = (int)Math.Ceiling(window.ActualWidth);
        var height = (int)Math.Ceiling(window.ActualHeight);
        if (width <= 0 || height <= 0) return;

        var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
        using var file = File.Create(path);
        encoder.Save(file);

        Console.WriteLine($"wrote {path}");
    }

    private static void LoadTheme(Application app, bool light)
    {
        var folder = FindThemeFolder();
        if (folder is null)
        {
            Console.Error.WriteLine("could not find Theme.xaml; the window will be unstyled");
            return;
        }

        foreach (var name in new[] { light ? "Theme.Light.xaml" : "Theme.Dark.xaml", "Theme.xaml" })
        {
            using var stream = File.OpenRead(Path.Combine(folder, name));
            if (XamlReader.Load(stream) is ResourceDictionary dictionary)
            {
                app.Resources.MergedDictionaries.Add(dictionary);
            }
        }
    }

    private static string? FindThemeFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Islet.App");
            if (File.Exists(Path.Combine(candidate, "Theme.xaml"))) return candidate;

            directory = directory.Parent;
        }

        return null;
    }

    private static string? ArgValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
