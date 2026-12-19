// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Islet.Modules.Upkeep.Harness;

/// <summary>
/// Shows the module's pages in a window of their own, with the real palette, so
/// they can be looked at and photographed without being registered in the host.
///
/// Also runs the two jobs that cannot be done headlessly without touching real
/// folders: <c>--scan</c> prints what a real scan of this machine measures, and
/// <c>--winget</c> prints what the real winget on this machine says and what the
/// parser made of it. Neither deletes anything.
///
///   --page cleanup|updates   which page to show (default cleanup)
///   --shot &lt;path&gt;      render to a PNG and exit
///   --scan                   measure every category and print the numbers
///   --winget                 run winget upgrade, print the output and the parse
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (Array.IndexOf(args, "--scan") >= 0) return Scan();
        if (Array.IndexOf(args, "--winget") >= 0) return Winget();

        var clean = ArgValue(args, "--clean");
        if (clean is not null) return Clean(clean);

        if (Array.IndexOf(args, "--recycle-probe") >= 0) return RecycleProbe();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app);

        var module = new UpkeepModule();
        module.Start();

        var page = ArgValue(args, "--page") ?? "cleanup";
        var shot = ArgValue(args, "--shot");

        app.Startup += (_, _) =>
        {
            var view = (FrameworkElement)module.CreateWorkspaceView();

            // The host window gives a workspace page its padding; standing on its
            // own the page would otherwise sit against the frame.
            var window = new Window
            {
                Title = "Islet — Upkeep (harness)",
                Width = 760,
                Height = 900,
                Content = new Border { Padding = new Thickness(22), Child = view },
            };

            window.SetResourceReference(Control.BackgroundProperty, "Bg");
            window.Show();

            var updates = page.Equals("updates", StringComparison.OrdinalIgnoreCase);
            if (updates) Click(view, "App updates");

            // Drive the page far enough to be worth a picture. A screenshot of an
            // empty list with one button on it says nothing about either feature.
            if (Array.IndexOf(args, "--run") >= 0)
            {
                var started = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
                {
                    Interval = TimeSpan.FromMilliseconds(400),
                };

                started.Tick += (_, _) =>
                {
                    started.Stop();
                    var pressed = Click(view, updates ? "Check for updates" : "Look at what is there");
                    Console.WriteLine($"pressed: {pressed}");
                };

                started.Start();
            }

            if (shot is not null)
            {
                // Give the page time to run whatever the click started before the
                // picture is taken. A screenshot of a half-filled list proves less
                // than nothing.
                var delay = int.TryParse(ArgValue(args, "--after"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var seconds) ? seconds : 2;

                var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
                {
                    Interval = TimeSpan.FromSeconds(delay),
                };

                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    Capture(window, shot);
                    app.Shutdown();
                };

                timer.Start();
            }
        };

        return app.Run();
    }

    /// <summary>
    /// Presses a button or ticks a box by the text on its face, so a run can be
    /// driven far enough to be worth photographing.
    /// </summary>
    internal static bool Click(DependencyObject root, string label)
    {
        foreach (var button in Descendants(root).OfType<ButtonBase>())
        {
            if (button.Content is not string text) continue;
            if (!text.Contains(label, StringComparison.OrdinalIgnoreCase)) continue;

            if (button is System.Windows.Controls.Primitives.ToggleButton toggle) toggle.IsChecked = true;
            else button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            return true;
        }

        return false;
    }

    private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;

            foreach (var further in Descendants(child)) yield return further;
        }
    }

    // ---- the jobs that need real folders ----

    private static int Scan()
    {
        var runner = new CleanupRunner();

        Console.WriteLine("Allowlist roots that survived construction:");
        foreach (var root in runner.Allowlist.Roots) Console.WriteLine($"  {root}");

        Console.WriteLine();
        Console.WriteLine($"{"category",-22} {"size",12}  state");

        long total = 0;
        foreach (var scan in runner.Scan())
        {
            var size = scan.Available ? FolderSize.Describe(scan.Bytes) : "—";
            if (scan.Available) total += scan.Bytes;

            Console.WriteLine($"{scan.Category.Key,-22} {size,12}  " +
                (scan.Available ? $"{scan.Files} file(s)" : "unavailable") +
                (scan.Reason is null ? string.Empty : $" — {scan.Reason}"));

            foreach (var root in scan.UsableRoots) Console.WriteLine($"    {root}");
        }

        Console.WriteLine();
        Console.WriteLine($"total across everything reachable: {FolderSize.Describe(total)}");
        return 0;
    }

    /// <summary>
    /// Really cleans one category, on this machine, and prints both measurements.
    ///
    /// This deletes files. It is here because a cleanup that has only ever been
    /// run against a folder made for the occasion has not been run: the thing worth
    /// proving is that the before-and-after figure is a second measurement of a real
    /// folder and goes down when something was locked.
    /// </summary>
    private static int Clean(string key)
    {
        var runner = new CleanupRunner();

        var category = runner.Categories.FirstOrDefault(c =>
            string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

        if (category is null)
        {
            Console.Error.WriteLine($"no such category: {key}");
            Console.Error.WriteLine($"have: {string.Join(", ", runner.Categories.Select(c => c.Key))}");
            return 1;
        }

        if (category.IsRecycleBin)
        {
            // Not from here. Emptying somebody's Recycle Bin to see whether the
            // code works is not a test, it is a loss.
            Console.Error.WriteLine("the Recycle Bin is not emptied by the harness.");
            return 1;
        }

        var before = runner.ScanOne(category);
        Console.WriteLine($"before: {FolderSize.Describe(before.Bytes)} in {before.Files} file(s)");
        foreach (var root in before.UsableRoots) Console.WriteLine($"  {root}");

        var outcome = runner.Clean([category.Key])[0];

        Console.WriteLine();
        Console.WriteLine($"after:   {FolderSize.Describe(outcome.BytesAfter)}");
        Console.WriteLine($"removed: {FolderSize.Describe(outcome.BytesRemoved)} " +
            (outcome.WentToRecycleBin ? "(to the Recycle Bin)" : "(deleted)"));
        Console.WriteLine($"entries: {outcome.EntriesRemoved} removed, {outcome.EntriesSkipped} skipped");
        Console.WriteLine($"refused: {outcome.Refused}");

        return 0;
    }

    /// <summary>
    /// Sends one small file of our own to the Recycle Bin and checks the bin noticed.
    ///
    /// SHFileOperation is hand-marshalled native code: if the struct layout were
    /// wrong it would not fail loudly, it would do something else. The only way to
    /// know it is right is to watch a real file land in a real Recycle Bin. One
    /// clearly-named file is left behind on purpose — this does not empty anything.
    /// </summary>
    private static int RecycleProbe()
    {
        var before = Recycler.Query();
        Console.WriteLine($"bin before: known={before.Known} {before.Items} item(s), {FolderSize.Describe(before.Bytes)}");

        var probe = Path.Combine(Path.GetTempPath(), "islet-upkeep-recycle-probe.txt");
        File.WriteAllText(probe, "Written by the Islet Upkeep harness to check that recycling works.");

        var sent = Recycler.SendToRecycleBin([probe]);
        Console.WriteLine($"sent: {sent}; still on disk: {File.Exists(probe)}");

        var after = Recycler.Query();
        Console.WriteLine($"bin after:  known={after.Known} {after.Items} item(s), {FolderSize.Describe(after.Bytes)}");
        Console.WriteLine($"delta: {after.Items - before.Items} item(s)");

        return sent && !File.Exists(probe) && after.Items == before.Items + 1 ? 0 : 1;
    }

    private static int Winget()
    {
        Console.WriteLine($"winget: {WingetRunner.Path() ?? "not found"}");
        if (!WingetRunner.IsAvailable) return 1;

        var list = WingetRunner.ListUpgrades();

        Console.WriteLine($"parsed {list.Upgrades.Count} upgrade(s), {list.UnreadableRows} unreadable row(s)");
        foreach (var upgrade in list.Upgrades)
        {
            var (exists, version) = WingetRunner.Confirm(upgrade.Id, upgrade.Source);

            Console.WriteLine(
                $"  {upgrade.Name,-26} {upgrade.Id,-30} {upgrade.CurrentVersion,-16} -> {upgrade.AvailableVersion,-16} " +
                $"[{upgrade.Source}] confirmed={exists} dsc-version={version ?? "-"}" +
                (upgrade.IdIsTruncated ? " TRUNCATED" : string.Empty) +
                (upgrade.RequiresExplicitTargeting ? " EXPLICIT" : string.Empty));
        }

        return 0;
    }

    // ---- plumbing ----

    /// <summary>
    /// The real palette and the real styles, loaded from the repository rather than
    /// from the Islet assembly, so this does not have to build Islet.App.
    /// </summary>
    private static void LoadTheme(Application app)
    {
        var folder = FindThemeFolder();
        if (folder is null)
        {
            Console.Error.WriteLine("could not find Theme.xaml; the window will be unstyled");
            return;
        }

        foreach (var name in new[] { "Theme.Dark.xaml", "Theme.xaml" })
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

    private static void Capture(Window window, string path)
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

    private static string? ArgValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
