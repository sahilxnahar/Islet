// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using Islet.Modules.Shelf;

namespace Islet.Modules.Shelf.Harness;

/// <summary>
/// Drives the shelf and the scratchpad by hand, without registering the module in
/// Islet.App.
///
/// Four other sessions are editing that project in this same working folder, so the
/// registration lines live in the module's README instead and this stands in for
/// the host. Everything below the host is real: the real module, the real windows,
/// the real %APPDATA%\Islet\shelf.json and scratchpad.txt, and the real shortcuts
/// through <see cref="ShortcutRegistry"/>.
///
/// The one thing it has to fake is the palette. Islet.App merges Theme.Dark.xaml
/// and Theme.xaml into Application.Resources, and without them every
/// <c>DynamicResource</c> in the two windows resolves to nothing and they come up
/// transparent on black. The dictionaries are loaded off disk here rather than
/// through a pack URI, because a pack URI would mean referencing Islet.App.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var appDirectory = FindAppDirectory();
        if (appDirectory is null)
        {
            MessageBox.Show("Could not find src\\Islet.App beside this harness.", "Islet shelf harness");
            return 1;
        }

        // "light" anywhere in the arguments loads the other palette, which is how
        // the module's windows are checked in both themes without a colour literal
        // anywhere in them to go wrong.
        var palette = args.Contains("light", StringComparer.OrdinalIgnoreCase)
            ? "Theme.Light.xaml"
            : "Theme.Dark.xaml";

        foreach (var name in new[] { palette, "Theme.xaml" })
        {
            var path = Path.Combine(appDirectory, name);
            using var stream = File.OpenRead(path);
            if (XamlReader.Load(stream) is ResourceDictionary dictionary)
            {
                app.Resources.MergedDictionaries.Add(dictionary);
            }
        }

        var module = new ShelfModule();
        module.Start();

        // Both windows up straight away: this exists to be dragged onto, and a
        // harness that needed a hotkey pressed before anything appeared would be a
        // worse harness.
        module.ShowShelf();
        module.ShowScratchpad();

        // --type-then-die "<text>": types the text into the real scratchpad window
        // a character at a time, lets the real debounce run, and then kills this
        // process outright — no Stop(), no window closing, no save-on-close path.
        // Whatever is in %APPDATA%\Islet\scratchpad.txt afterwards got there
        // because the debounce put it there.
        //
        // It is here rather than in the checks because it needs the window, its
        // dispatcher and its timer, which the headless checks deliberately do not
        // build.
        if (args is ["--type-then-die", var text]) TypeThenDie(text);

        // --shot "<folder>": writes a PNG of each window and exits. The windows
        // are the real ones, laid out and rendered by WPF against the app's own
        // palette; this only avoids having to ask another program to photograph
        // the screen.
        if (args is ["--shot", var folder, ..]) ShootAndExit(folder);

        var bindings = string.Join(
            "\n",
            ShortcutRegistry.Shared.Bindings.Select(b => $"{b.Action.Id}: {b.Current} — {b.Message}"));

        Log.Write("shelf harness: " + bindings.Replace("\n", "; ", StringComparison.Ordinal));

        var result = app.Run();
        module.Stop();
        return result;
    }

    /// <summary>
    /// Renders each open window to a PNG and shuts down.
    ///
    /// <see cref="RenderTargetBitmap"/> over the window's own visual tree, at the
    /// window's DPI. Both windows are <c>WindowStyle="None"</c>, so there is no OS
    /// chrome to miss: what this draws is the whole of what is on screen.
    /// </summary>
    private static void ShootAndExit(string folder)
    {
        Directory.CreateDirectory(folder);

        // One idle pass first, so that layout, the icons and the first timer tick
        // have all happened before anything is drawn.
        var settle = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2),
        };

        settle.Tick += (_, _) =>
        {
            settle.Stop();

            foreach (var window in Application.Current.Windows.OfType<Window>())
            {
                var dpi = VisualTreeHelper.GetDpi(window);
                var width = (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX);
                var height = (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY);
                if (width <= 0 || height <= 0) continue;

                var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                bitmap.Render(window);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));

                var name = window.GetType().Name + ".png";
                using var file = File.Create(Path.Combine(folder, name));
                encoder.Save(file);

                Console.WriteLine(Path.Combine(folder, name));
            }

            Application.Current.Shutdown();
        };

        settle.Start();
    }

    /// <summary>
    /// Types into the real scratchpad window on a timer, then kills the process.
    ///
    /// The typing goes through the window's TextBox, so it takes the same path a
    /// keystroke does: TextChanged, the buffer, the debounce, the dispatcher
    /// timer, the atomic write. The kill is <see cref="Process.Kill"/> on this
    /// process, so nothing orderly happens afterwards — no <c>Stop</c>, no
    /// <c>Closing</c>, no flush on the way out.
    /// </summary>
    private static void TypeThenDie(string text)
    {
        var editor = Application.Current.Windows
            .OfType<Window>()
            .Select(w => w.FindName("Editor"))
            .OfType<System.Windows.Controls.TextBox>()
            .FirstOrDefault();

        if (editor is null) return;

        var typed = 0;
        var typing = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(60),
        };

        typing.Tick += (_, _) =>
        {
            if (typed < text.Length)
            {
                editor.AppendText(text[typed].ToString());
                typed++;
                return;
            }

            typing.Stop();

            // Long enough for the 1.5 s debounce and the 250 ms tick to fire, and
            // not a moment longer: the point is that the save happened on its own
            // while the window was open and untouched.
            var wait = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(4),
            };

            wait.Tick += (_, _) =>
            {
                wait.Stop();
                using var self = Process.GetCurrentProcess();
                self.Kill();
            };

            wait.Start();
        };

        typing.Start();
    }

    /// <summary>
    /// Walks up from the harness binary looking for src\Islet.App. Nothing is
    /// hard-coded to one machine's checkout.
    /// </summary>
    private static string? FindAppDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Islet.App");
            if (Directory.Exists(candidate)) return candidate;

            directory = directory.Parent;
        }

        return null;
    }
}
