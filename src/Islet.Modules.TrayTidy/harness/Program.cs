// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.TrayTidy.Harness;

/// <summary>
/// Drives the module against the real notification area and writes down what it
/// saw, so that claims in the README are measurements rather than hopes.
///
/// Run with no arguments to open the reveal panel and leave it up. Run with
/// <c>--report &lt;path&gt;</c> to scan, write a report and exit.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var reportPath = ArgValue(args, "--report");
        var module = new TrayTidyModule();

        app.Startup += (_, _) =>
        {
            Console.WriteLine($"available: {module.IsAvailable} ({WindowsVersion.Describe()})");

            // --nostart reproduces the state a user actually meets first: the
            // module is registered with the host but switched off, because
            // EnabledByDefault is false. The settings page has to tell the truth
            // in that state too, and for a while it did not.
            var start = Array.IndexOf(args, "--nostart") < 0;
            if (start) module.Start();
            Console.WriteLine($"running: {module.IsRunning}  hotkey state: {module.Hotkey}");

            var hotkeyTest = ArgValue(args, "--hotkeytest");
            if (hotkeyTest is not null)
            {
                // Does a module that is switched off take a system-wide key away
                // from everything else? It used to. The probe re-registers the
                // same gesture from a second window: Windows refuses that while
                // anyone holds it, this process included.
                Console.WriteLine($"hotkeytest: running   = {module.IsRunning}");
                Console.WriteLine($"hotkeytest: gesture   = {hotkeyTest}");
                Console.WriteLine($"hotkeytest: free first= {HotKey.IsGestureFree(hotkeyTest)}");

                var outcome = module.ChangeHotkey(hotkeyTest);
                Console.WriteLine($"hotkeytest: outcome   = {outcome}");
                Console.WriteLine($"hotkeytest: free after= {HotKey.IsGestureFree(hotkeyTest)}");
                Console.WriteLine($"hotkeytest: claimed   = {module.HotkeyRegistered}");

                module.Stop();
                app.Shutdown();
                return;
            }

            if (Array.IndexOf(args, "--chevron") >= 0)
            {
                // Needs an English Windows with something hidden: the name is the
                // known answer the glyph is held against.
                var shut = TrayScanner.CompareChevronSearches();
                var open = TrayScanner.CompareChevronSearchesWhileOpen();
                Console.WriteLine($"chevron closed: {shut}");
                Console.WriteLine($"chevron open  : {open}");

                module.Stop();
                app.Shutdown(shut.Same && open.Same ? 0 : 1);
                return;
            }

            var invoke = ArgValue(args, "--invoke");
            if (invoke is not null)
            {
                Console.WriteLine($"invoking {invoke}: {TrayScanner.InvokeHidden(invoke)}");
                module.Stop();
                app.Shutdown();
                return;
            }

            if (Array.IndexOf(args, "--pintest") >= 0)
            {
                RunPinTest(module);
                module.Stop();
                app.Shutdown();
                return;
            }

            if (Array.IndexOf(args, "--settings") >= 0)
            {
                // The settings page is half the module's surface and is never
                // exercised by the reveal panel, so it gets its own host window
                // here rather than only being seen once it is wired into Islet.
                new Window
                {
                    Title = "TrayTidy settings",
                    Width = 560,
                    Height = 880,
                    Background = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(0x15, 0x14, 0x1A)),
                    Content = new System.Windows.Controls.ScrollViewer
                    {
                        Margin = new Thickness(16),
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = module.CreateSettingsView(),
                    },
                }.Show();
                return;
            }

            var renderPath = ArgValue(args, "--render");
            if (renderPath is not null)
            {
                // Rendered off-screen rather than screenshotted: this machine runs
                // several agents at once and whatever is in front wins a screen
                // grab. RenderTargetBitmap draws the control itself, so the result
                // is the control and nothing else.
                var view = (System.Windows.Controls.UserControl)module.CreateSettingsView();
                var host = new Border
                {
                    Width = 520,
                    Padding = new Thickness(16),
                    Background = new SolidColorBrush(Color.FromRgb(0x15, 0x14, 0x1A)),
                    Child = view,
                };

                host.Measure(new Size(520, double.PositiveInfinity));
                host.Arrange(new Rect(host.DesiredSize));
                host.UpdateLayout();

                // The view fills its list on Loaded, and Loaded never fires for a
                // control that was only measured and arranged. Raise it by hand so
                // what gets rendered is the populated page, not an empty shell.
                view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                host.Measure(new Size(520, double.PositiveInfinity));
                host.Arrange(new Rect(host.DesiredSize));
                host.UpdateLayout();

                var bmp = new RenderTargetBitmap(
                    (int)Math.Ceiling(host.ActualWidth),
                    (int)Math.Ceiling(host.ActualHeight),
                    96, 96, PixelFormats.Pbgra32);
                bmp.Render(host);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bmp));
                using (var fs = File.Create(renderPath)) encoder.Save(fs);

                Console.WriteLine($"rendered {host.ActualWidth}x{host.ActualHeight} to {renderPath}");
                module.Stop();
                app.Shutdown();
                return;
            }

            if (reportPath is null)
            {
                module.ShowPanel();
                return;
            }

            // Give the shell a moment to settle before poking at it.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    File.WriteAllText(reportPath, Report(module), Encoding.UTF8);
                    Console.WriteLine($"report written to {reportPath}");
                }
                finally
                {
                    module.Stop();
                    app.Shutdown();
                }
            };
            timer.Start();
        };

        return app.Run();
    }

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Report(TrayTidyModule module)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"windows      : {WindowsVersion.Describe()}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"available    : {module.IsAvailable}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"hotkey       : {module.Options.Hotkey} registered={module.HotkeyRegistered}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"settings file: {TrayTidyOptions.FilePath}");
        sb.AppendLine();

        var registry = NotifyIconRegistry.Read();
        sb.AppendLine(CultureInfo.InvariantCulture, $"registry rows: {registry.Count}");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"  with a PNG snapshot : {registry.Count(r => r.IconSnapshot is { Length: > 0 })}");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"  with IsPromoted set : {registry.Count(r => r.IsPromoted is not null)}");
        sb.AppendLine();

        var taskbar = TrayScanner.ReadTaskbar();
        sb.AppendLine(CultureInfo.InvariantCulture, $"on the taskbar: {taskbar.Count}");
        foreach (var i in taskbar) sb.AppendLine("  " + OneLine(i.Name));
        sb.AppendLine();

        sb.AppendLine(CultureInfo.InvariantCulture, $"chevron present: {TrayScanner.HasHiddenIcons()}");

        var hidden = TrayCatalogue.Hidden();
        sb.AppendLine(CultureInfo.InvariantCulture, $"hidden icons  : {hidden.Count}");
        foreach (var i in hidden)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"  {OneLine(i.Title),-42} icon={(i.Icon is null ? "no " : "yes")} from={i.Source}");
        }

        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"matched to a registry row: {hidden.Count(h => h.Entry is not null)}/{hidden.Count}");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"drew an icon             : {hidden.Count(h => h.Icon is not null)}/{hidden.Count}");

        return sb.ToString();
    }

    /// <summary>
    /// Checks the one promise this module makes about writing: that whatever it
    /// changes, it can put back. Pins the first icon that has a registry row,
    /// prints what the registry says at each step, then stops the module — which
    /// is exactly what the Islet host does when the user switches it off — and
    /// prints the registry again. The before and after values have to match.
    /// </summary>
    private static void RunPinTest(TrayTidyModule module)
    {
        var target = TrayCatalogue.Hidden().FirstOrDefault(i => i.Entry is not null);
        if (target?.Entry is null)
        {
            Console.WriteLine("pintest: nothing with a registry row to test against");
            return;
        }

        var key = target.Entry.Key;
        var before = NotifyIconRegistry.ReadPromoted(key);
        Console.WriteLine($"pintest: target      = {OneLine(target.Title)} ({key})");
        Console.WriteLine($"pintest: before      = {Show(before)}");

        module.SetPinned(key, pinned: true);
        Console.WriteLine($"pintest: after pin   = {Show(NotifyIconRegistry.ReadPromoted(key))}");

        module.Stop();

        var after = NotifyIconRegistry.ReadPromoted(key);
        Console.WriteLine($"pintest: after stop  = {Show(after)}");

        // Absent and 0 are the same state: not promoted. Restoring deletes the
        // value, and Explorer then writes a 0 back of its own accord within a
        // second or two — so comparing the raw values would report a failure for
        // something Windows did itself. What matters is that the icon is no
        // longer promoted and no Islet-written 1 is left behind.
        Console.WriteLine($"pintest: RESTORED    = {(before ?? 0) == (after ?? 0)} (absent and 0 both mean not promoted)");
        Console.WriteLine($"pintest: changes left= {module.Options.Changed.Count}");
    }

    private static string Show(int? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "(absent)";

    private static string OneLine(string s) =>
        s.Split('\n')[0].Trim();
}
