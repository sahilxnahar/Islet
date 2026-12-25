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
///   --page cleanup|updates|install   which page to show (default cleanup)
///   --words &lt;text&gt;    with --page install and --run, what to search for
///   --shot &lt;path&gt;      render to a PNG and exit
///   --scan                   measure every category and print the numbers
///   --survey                 run the whole disk survey — every row, every size,
///                            the leftover sweep and the build-output hunt — and
///                            print it the way the page would show it
///   --winget                 run winget upgrade, print the output and the parse
///   --apps [word]            print the merged installed list, optionally filtered
///   --leftovers &lt;name&gt; run the leftover hunt for one application and print
///                            everything it found, refusals included
///   --uninstall &lt;name&gt; run that application's own uninstaller, wait, read the
///                            list again, then hunt — this removes a program
///   --remove-leftover &lt;path&gt;  send one named path to the Recycle Bin through the
///                            same gate the page uses
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (Array.IndexOf(args, "--scan") >= 0) return Scan();
        if (Array.IndexOf(args, "--survey") >= 0) return Survey();
        if (Array.IndexOf(args, "--winget") >= 0) return Winget();

        // How many apps the list for another PC would hold, and whether it reads back.
        if (Array.IndexOf(args, "--list") >= 0)
        {
            var list = AppList.Read(WingetRunner.WholeList(null));
            Console.WriteLine($"{list?.Ids.Count} apps, {list?.Refused} refused, VLC {list?.Ids.Contains("VideoLAN.VLC")}");
            return 0;
        }

        // What a saved list says of this PC when it is opened again.
        if (ArgValue(args, "--open-list") is { } saved && AppList.Read(File.ReadAllText(saved)) is { } opened)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var known = WingetRunner.InstalledPackages() ?? [];
            var here = WingetRunner.InstalledOf(opened.Ids, known, id => WingetRunner.IsInstalled(id), null);
            Console.WriteLine($"{opened.Ids.Count} apps, {opened.Ids.Count(known.Contains)} known at once, {here.Count} here, {clock.Elapsed.TotalSeconds:F1} s");
            foreach (var id in opened.Ids.Where(id => !here.Contains(id))) Console.WriteLine($"  not here: {id}");
            return 0;
        }

        var clean = ArgValue(args, "--clean");
        if (clean is not null) return Clean(clean);

        if (Array.IndexOf(args, "--recycle-probe") >= 0) return RecycleProbe();

        if (Array.IndexOf(args, "--apps") >= 0) return Apps(ArgValue(args, "--apps"));

        var leftovers = ArgValue(args, "--leftovers");
        if (leftovers is not null) return Leftovers(leftovers);

        var uninstall = ArgValue(args, "--uninstall");
        if (uninstall is not null) return Uninstall(uninstall);

        var remove = ArgValue(args, "--remove-leftover");
        if (remove is not null) return RemoveLeftover(remove);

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
                Height = int.TryParse(ArgValue(args, "--height"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var tall) ? tall : 900,
                Content = new Border { Padding = new Thickness(22), Child = view },

                // A picture needs no keyboard, and somebody may be typing.
                ShowActivated = shot is null,
            };

            window.SetResourceReference(Control.BackgroundProperty, "Bg");
            window.Show();

            var updates = page.Equals("updates", StringComparison.OrdinalIgnoreCase);
            var messaging = page.Equals("messaging", StringComparison.OrdinalIgnoreCase);

            if (updates) Click(view, "App updates");
            if (messaging) Click(view, "Chat downloads");

            var install = page.Equals("install", StringComparison.OrdinalIgnoreCase);
            if (install)
            {
                Click(view, "Get apps");
                view.UpdateLayout();
                if (Descendants(view).OfType<TextBox>().FirstOrDefault(b => !b.IsReadOnly) is { } words)
                {
                    words.Text = ArgValue(args, "--words") ?? "vlc";
                }
            }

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
                    var pressed = Click(view, updates ? "Check for updates" : install ? "Search" : "Look at what is there");

                    // The chat downloads page has a second step worth photographing:
                    // the preview, which is the whole safety argument made visible.
                    // Nothing it does removes anything.
                    if (messaging)
                    {
                        var second = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
                        {
                            Interval = TimeSpan.FromMilliseconds(2500),
                        };

                        second.Tick += (_, _) =>
                        {
                            second.Stop();
                            Console.WriteLine(
                                $"preview pressed: {Click(view, "Show me exactly what would go")}");

                            // The preview lands below the fold on any ordinary
                            // window, and it is the part worth looking at.
                            if (Array.IndexOf(args, "--bottom") >= 0)
                            {
                                foreach (var scroller in Descendants(view).OfType<ScrollViewer>())
                                {
                                    scroller.UpdateLayout();
                                    scroller.ScrollToEnd();
                                }
                            }
                        };

                        second.Start();
                    }
                    Console.WriteLine($"pressed: {pressed}");

                    // --bottom on any page: scroll to the end once whatever the
                    // click started has had time to finish, so a long page can be
                    // photographed where the interesting part is.
                    if (!messaging && Array.IndexOf(args, "--bottom") >= 0)
                    {
                        var later = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
                        {
                            Interval = TimeSpan.FromSeconds(
                                int.TryParse(ArgValue(args, "--scroll-after"), NumberStyles.Integer,
                                    CultureInfo.InvariantCulture, out var wait) ? wait : 20),
                        };

                        later.Tick += (_, _) =>
                        {
                            later.Stop();
                            foreach (var scroller in Descendants(view).OfType<ScrollViewer>())
                            {
                                scroller.UpdateLayout();
                                scroller.ScrollToVerticalOffset(
                                    scroller.ScrollableHeight * ScrollFraction(args));
                            }
                        };

                        later.Start();
                    }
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

    /// <summary>How far down the page --bottom scrolls, 0 to 1. Default all the way.</summary>
    private static double ScrollFraction(string[] args) =>
        double.TryParse(ArgValue(args, "--fraction"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var fraction) ? Math.Clamp(fraction, 0, 1) : 1;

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

    // ---- the uninstaller, read-only ----

    /// <summary>
    /// Prints the merged installed list. Reads four sources and writes nothing.
    /// An optional word filters it, which is how you find one entry among three
    /// hundred without scrolling a console.
    /// </summary>
    private static int Apps(string? needle)
    {
        var apps = InstalledApps.List();

        Console.WriteLine($"{apps.Count} applications, from the registry (both hives, both views), " +
                          "the Store packages and winget.");
        Console.WriteLine();

        var shown = 0;
        foreach (var app in apps)
        {
            if (!string.IsNullOrWhiteSpace(needle)
                && app.Name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0
                && (app.Publisher ?? string.Empty).IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            shown++;

            Console.WriteLine($"  {app.Name}");
            Console.WriteLine($"      publisher  {app.Publisher ?? "—"}");
            Console.WriteLine($"      version    {app.Version ?? "—"}");
            Console.WriteLine($"      installed  {AppName.Describe(app.InstalledOn)}");
            Console.WriteLine($"      size       {(app.SizeBytes > 0 ? FolderSize.Describe(app.SizeBytes) : "—")}");
            Console.WriteLine($"      found in   {app.OriginSummary}");

            if (app.InstallLocation is { Length: > 0 }) Console.WriteLine($"      folder     {app.InstallLocation}");
            if (app.WingetId is { Length: > 0 }) Console.WriteLine($"      winget id  {app.WingetId}");
            if (app.AppxFullName is { Length: > 0 }) Console.WriteLine($"      package    {app.AppxFullName}");
            if (app.RegistryKeyPath is { Length: > 0 }) Console.WriteLine($"      key        {app.RegistryKeyPath}");

            Console.WriteLine($"      uninstall  {UninstallRunner.ManualCommandFor(app)}");

            if (app.NeedsElevation) Console.WriteLine($"      ELEVATION  {app.ElevationReason}");
        }

        if (!string.IsNullOrWhiteSpace(needle)) Console.WriteLine($"\n{shown} matched \u201c{needle}\u201d.");

        return 0;
    }

    /// <summary>
    /// Runs the leftover hunt for one application and prints what it found —
    /// including everything it refuses, with the refusal, which is most of what
    /// is worth looking at.
    ///
    /// It removes nothing. The hunt reads folders, the registry, the scheduled
    /// task list and the services list, and writes nowhere.
    /// </summary>
    private static int Leftovers(string name)
    {
        var apps = InstalledApps.List();

        var app = apps.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
                  ?? apps.FirstOrDefault(a => a.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

        if (app is null)
        {
            // The interesting case: an application that is no longer installed,
            // which is exactly when the hunt runs for real. Enough of an entry is
            // made from the name alone to drive it.
            Console.WriteLine($"Nothing installed is called \u201c{name}\u201d. Hunting as though it had just been removed.");
            app = new InstalledApp { Name = name };
        }
        else
        {
            Console.WriteLine($"\u201c{app.Name}\u201d is still installed. Hunting anyway, which is what the page " +
                              "would refuse to do \u2014 this is the harness, not the page.");
        }

        return Hunt(app, apps);
    }

    /// <summary>
    /// The hunt for an application we already hold, which is how the page does it:
    /// the entry read <em>before</em> the uninstaller ran still has the install
    /// folder in it, and that folder is the strongest evidence there is. Looking
    /// the application up again afterwards loses exactly that.
    /// </summary>
    private static int Hunt(InstalledApp app, IReadOnlyList<InstalledApp> apps)
    {
        Console.WriteLine($"  name as matched:  {app.NormalisedName}");
        Console.WriteLine($"  matchable:        {(AppName.CanMatchByName(app.Name) ? "yes" : "no \u2014 " + AppName.WhyNameCannotMatch(app.Name))}");
        Console.WriteLine($"  install folder:   {app.InstallLocation ?? "—"}");
        Console.WriteLine();

        var others = apps.Where(a => !InstalledApps.IsTheSameApp(a, app)).ToList();
        var found = new LeftoverHunt().Find(app, others);

        if (found.Count == 0)
        {
            Console.WriteLine("Nothing found.");
            return 0;
        }

        foreach (var leftover in found)
        {
            Console.WriteLine($"  [{leftover.Kind}] {leftover.Target}");
            Console.WriteLine($"      evidence   {leftover.Evidence}");
            Console.WriteLine($"      size       {(leftover.SizeBytes >= 0 ? FolderSize.Describe(leftover.SizeBytes) : "—")}" +
                              (leftover.Contents is { Length: > 0 } ? $"  ({leftover.Contents})" : string.Empty));
            Console.WriteLine($"      why        {leftover.Why}");

            if (leftover.RefusedReason is { Length: > 0 }) Console.WriteLine($"      REFUSED    {leftover.RefusedReason}");
            if (leftover.NeedsElevation) Console.WriteLine($"      ELEVATION  {leftover.ManualCommand}");

            Console.WriteLine($"      tickable   {(leftover.CanRemove ? "yes" : "no")}");
        }

        Console.WriteLine();
        Console.WriteLine($"{found.Count} found, {found.Count(l => l.CanRemove)} of them removable.");
        return 0;
    }

    /// <summary>
    /// The whole uninstall flow for one application, without a window: run the
    /// publisher's uninstaller, wait for it, read the installed list again to see
    /// whether it actually went, and then hunt.
    ///
    /// This removes an application. It is here because a page that has only ever
    /// been driven against made-up folders has not been driven: the thing worth
    /// proving is that the vendor's own uninstaller runs, that the list is read
    /// again rather than the exit code believed, and that the hunt then finds what
    /// the uninstaller left.
    /// </summary>
    private static int Uninstall(string name)
    {
        var apps = InstalledApps.List();

        var app = apps.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
                  ?? apps.FirstOrDefault(a => a.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

        if (app is null)
        {
            Console.WriteLine($"Nothing installed is called \u201c{name}\u201d.");
            return 1;
        }

        Console.WriteLine($"Removing \u201c{app.Name}\u201d with: {UninstallRunner.ManualCommandFor(app)}");

        if (app.NeedsElevation)
        {
            Console.WriteLine($"Refused: {app.ElevationReason}");
            return 1;
        }

        var outcome = UninstallRunner.Run(app, Console.WriteLine);
        Console.WriteLine($"  route {outcome.Route}, started {outcome.Started}, finished {outcome.Finished}, exit {outcome.ExitCode}");
        if (outcome.Message is { Length: > 0 }) Console.WriteLine($"  {outcome.Message}");

        if (!outcome.Finished) return 1;

        var fresh = InstalledApps.List();
        var still = UninstallRunner.StillInstalled(app, fresh);
        Console.WriteLine(still
            ? "  it is STILL in the installed list"
            : "  it is gone from the installed list");

        if (still) return 1;

        Console.WriteLine();

        // The entry as it was read before the uninstaller ran, because that is
        // the one with the install folder in it.
        return Hunt(app, fresh);
    }

    /// <summary>
    /// Removes one leftover by its exact path, through the same gate and the same
    /// Recycle Bin the page uses. Nothing is matched or guessed here: the path is
    /// given, and if the gate refuses it nothing happens.
    /// </summary>
    private static int RemoveLeftover(string path)
    {
        var gate = Allowlist.OfLeftoverContainers();

        var leftover = new Leftover
        {
            Kind = LeftoverKind.Folder,
            Target = path,
            Evidence = LeftoverEvidence.RecordedPath,
            Why = "Named on the command line.",
        };

        var refusal = LeftoverRemover.RefuseNow(leftover, gate);
        if (refusal is not null)
        {
            Console.WriteLine($"Refused: {refusal}");
            return 1;
        }

        var folder = LeftoverRemover.BackupFolderFor("harness", DateTime.Now);
        var outcomes = LeftoverRemover.Remove([leftover], gate, folder);

        foreach (var outcome in outcomes)
        {
            Console.WriteLine(outcome.Removed
                ? $"removed: {outcome.Item.Target} \u2192 {outcome.BackupPath}"
                : $"left alone: {outcome.Item.Target} \u2014 {outcome.Problem}");
        }

        return outcomes.All(o => o.Removed) ? 0 : 1;
    }

    // ---- the jobs that need real folders ----

    /// <summary>
    /// The whole disk survey, printed. Deletes nothing and ticks nothing; this is
    /// the page's scan with a console instead of a window, so the numbers it puts
    /// in front of somebody can be checked against another tool.
    /// </summary>
    private static int Survey()
    {
        var drive = SpaceSurvey.Drive();
        Console.WriteLine(drive.Known
            ? $"{drive.Name}  {FolderSize.Describe(drive.Used)} used, " +
              $"{FolderSize.Describe(drive.Free)} free of {FolderSize.Describe(drive.Total)}"
            : "drive: unknown");

        var started = DateTime.UtcNow;
        var rows = new SpaceSurvey().Scan(
            onRow: null,
            onProgress: where => Console.Error.WriteLine($"  …{where}"));

        Console.WriteLine();
        Console.WriteLine($"{"size",12}  {"action",-12} {"caution",-9} label");

        foreach (var row in rows.Where(r =>
                     r.Bytes > 0 || r.Unreadable > 0 || (r.Present && r.ManualCommand is not null)))
        {
            Console.WriteLine(
                $"{FolderSize.Describe(row.Bytes),12}  {row.Action,-12} {row.Caution,-9} " +
                $"{row.Label}{(row.CanTick ? "  [tickable]" : string.Empty)}" +
                $"{(row.IsObviouslySafe ? "  [safe]" : string.Empty)}");

            if (row.Evidence is not null)
            {
                foreach (var line in row.Evidence.Split('\n')) Console.WriteLine($"                  {line}");
            }

            if (row.Reason is not null) Console.WriteLine($"                  {row.Reason}");
            if (row.Detail is not null)
            {
                foreach (var line in row.Detail.Split('\n').Take(8)) Console.WriteLine($"                  {line}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"accounted for:  {FolderSize.Describe(rows.Sum(r => r.Bytes))}");
        Console.WriteLine($"Islet can clear: {FolderSize.Describe(rows.Where(r => r.CanTick).Sum(r => r.Bytes))}");
        Console.WriteLine($"would be ticked by the safe button: " +
                          $"{FolderSize.Describe(rows.Where(r => r.IsObviouslySafe).Sum(r => r.Bytes))}");
        Console.WriteLine($"took {(DateTime.UtcNow - started).TotalSeconds:0.0}s");
        return 0;
    }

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
