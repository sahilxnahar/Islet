// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Audio;
using Islet.Modules.Bluetooth;
using Islet.Modules.Camera;
using Islet.Modules.Clipboard;
using Islet.Modules.Convert;
using Islet.Modules.Display;
using Islet.Modules.Input;
using Islet.Modules.Mixer;
using Islet.Modules.Palette;
using Islet.Modules.Pomodoro;
using Islet.Modules.Quick;
using Islet.Modules.Radial;
using Islet.Modules.Shelf;
using Islet.Modules.Snap;
using Islet.Modules.TextReplace;
using Islet.Modules.TrayTidy;
using Islet.Modules.Upkeep;
using Islet.Modules.Wallpaper;
using Islet.Modules.Watch;

namespace Islet.Modules.Palette.Harness;

/// <summary>
/// The real palette, opened by its real shortcut, running real commands in real
/// modules. Run with <c>--run</c>.
///
/// Only modules that do nothing to the machine are really started. The rest are
/// listed by a stand-in: starting text replacement would put a second keyboard hook
/// on a machine that may already have one, and muting somebody's microphone to prove
/// a point is not a check, it is a prank.
/// </summary>
internal static partial class Live
{
    private static readonly List<string> Opened = [];
    private static readonly List<(string Id, bool On)> Remembered = [];

    /// <summary>Everything the app would register, connected the way the app connects it.</summary>
    public static (PaletteModule Palette, ModuleHost Host) Assemble()
    {
        // Before anything reads it: a focus block would otherwise switch on Do Not
        // Disturb for the person at the machine.
        Directory.CreateDirectory(Log.Directory);
        File.WriteAllText(Path.Combine(Log.Directory, "pomodoro.json"), """{ "silenceNotifications": false }""");

        // No shortcuts of its own: these are the machine's, and the installed Islet
        // may be holding them.
        File.WriteAllText(Path.Combine(Log.Directory, "snap-settings.json"),
            "{ \"shortcuts\": {" + string.Join(",", Enum.GetNames<SnapPosition>().Select(p => $"\"{p}\": \"\"")) + "} }");

        var palette = new PaletteModule();
        palette.Settings.Shortcut = "Ctrl+Alt+Shift+F24";

        IModule[] started =
        [
            new PomodoroModule(), new MixerModule(), new ConvertModule(), new QuickModule(),
            new UpkeepModule(), new SnapModule(), new Broken(), palette,
        ];
        IModule[] listed =
        [
            new AudioModule(), new ClipboardModule(), new ShelfModule(), new RadialModule(), new WatchModule(),
            new DisplayModule(), new CameraModule(), new BluetoothModule(), new TextReplaceModule(),
            new InputModule(), new TrayTidyModule(), new WallpaperModule(),
        ];

        var host = new ModuleHost();
        foreach (var module in started.Concat(listed.Select(m => new StandIn(m))))
        {
            host.Register(module);
            host.Start(module);
        }

        palette.Connect(new PaletteHost(host, Opened.Add, (m, on) => Remembered.Add((m.Id, on)))
        {
            Pages = ["Home", "Shortcuts", "Settings"],
        });

        return (palette, host);
    }

    public static async Task Run(Action<string, bool> check, string? pictures)
    {
        await Desk.WaitForQuiet();

        var (palette, host) = Assemble();
        var pomodoro = host.Modules.OfType<PomodoroModule>().First();

        Console.WriteLine();
        Console.WriteLine("--- a focus block, from the shortcut ---");

        var window = await Type("focus");
        check("a module that throws did not stop it opening", window.IsVisible);
        check("the top line offers to start a block", Top(window) == "Start a focus block");
        Picture(window, pictures, "focus");
        Enter(window);
        check("Enter really started one", pomodoro.IsBlockRunning);
        await Settled();
        check("and the palette got out of the way", !palette.IsOpen);

        window = await Type("focus");
        check("opened again, it offers to pause it", Top(window) == "Pause the focus block");
        Picture(window, pictures, "focus-running");

        window.Query.Text = "stop the focus";
        Enter(window);
        check("stopping it asks", window.Footer.Text.StartsWith("Stop the timer?", StringComparison.Ordinal));
        check("...and has not stopped it", pomodoro.IsBlockRunning);
        Picture(window, pictures, "asking");
        Escape(window);
        check("Escape takes the question away and leaves the palette", window.IsVisible && pomodoro.IsBlockRunning);
        Enter(window);
        Enter(window);
        check("Enter twice stops it", pomodoro.MenuText == "Start a focus block");
        check("...and says so", window.Footer.Text == "The focus timer is stopped.");
        await Task.Delay(1900);
        check("...and then goes away by itself", !palette.IsOpen);

        Console.WriteLine();
        Console.WriteLine("--- commands that open a window ---");

        await Opens("mixer", "Show the volume mixer", "MixerWindow");
        await Opens("quick panel", "Show the quick panel", "QuickWindow");
        await Opens("convert a", "Convert a file", "ConvertWindow");

        window = await Type("disk");
        Enter(window);
        await Settled();
        check("\"disk\" opens Upkeep's page", Opened.SequenceEqual(["Upkeep"]) && !palette.IsOpen);

        window = await Type("open shortcuts");
        Enter(window);
        await Settled();
        check("and the app's own pages open", Opened[^1] == "Shortcuts");

        Console.WriteLine();
        Console.WriteLine("--- switching a module off and on ---");

        window = await Type("turn convert");
        check("it offers to turn Convert off", Top(window) == "Turn Convert off");
        Enter(window);
        check("Convert is really stopped, and that is saved",
            !host.IsRunning("convert") && Remembered[^1] == ("convert", false));

        window = await Type("convert a file");
        check("and its command is gone", Titles(window).All(t => t != "Convert a file"));
        window.HidePalette();

        window = await Type("turn convert");
        Enter(window);
        check("and it comes back on", host.IsRunning("convert") && Remembered[^1] == ("convert", true));
        window.HidePalette();

        await SnapOurOwnWindow(check);
        await ClipboardReturns(check);

        Console.WriteLine();
        Console.WriteLine("--- the palette switching itself off ---");

        window = await Type("turn command palette");
        Enter(window);
        check("it asks first", window.Footer.Text.StartsWith("Turn the palette off?", StringComparison.Ordinal));
        Enter(window);
        await Settled();
        check("then it is off, with its window gone and nothing thrown",
            !host.IsRunning("palette") && Desk.Window is null);

        foreach (var module in host.Modules) host.Stop(module);

        var log = await File.ReadAllTextAsync(Log.FilePath);
        check("the log names the module that throws",
            log.Contains("broken could not list its commands", StringComparison.Ordinal));
        foreach (var line in log.Split('\n').Where(l => l.Contains("ms to list", StringComparison.Ordinal)))
            Console.WriteLine("    " + line.Trim());

        async Task Opens(string typed, string title, string type)
        {
            var open = await Type(typed);
            check($"\"{typed}\" finds \"{title}\"", Top(open) == title);
            Enter(open);
            await Settled();
            var there = Application.Current.Windows.OfType<Window>()
                .FirstOrDefault(w => w.GetType().Name == type && w.IsVisible);
            check($"...and {type} is on screen with the palette gone", there is not null && !palette.IsOpen);
            there?.Hide();
            await Settled();
        }
    }

    /// <summary>
    /// Only ever this program's own window. Windows may refuse to give it the
    /// foreground, and then the window in front is somebody's work and this is skipped.
    /// </summary>
    private static async Task SnapOurOwnWindow(Action<string, bool> check)
    {
        Console.WriteLine();
        Console.WriteLine("--- the window they were in ---");

        var work = new Window { Title = "Islet palette harness", Width = 500, Height = 300, Left = 300, Top = 200 };
        work.Show();
        work.Activate();
        await Settled();

        var handle = new WindowInteropHelper(work).Handle;
        if (GetForegroundWindow() != handle)
        {
            Console.WriteLine("  SKIPPED  Windows would not put this program's own window in front");
            work.Close();
            return;
        }

        var window = await Type("left half", mustBeInFront: handle);
        check("\"left half\" finds the snap", Top(window) == "Move the window to the left half");
        Enter(window);
        await Settled();

        GetWindowRect(handle, out var rect);
        var area = SystemParameters.WorkArea;
        var scale = VisualTreeHelper.GetDpi(work).DpiScaleX;
        var width = (rect.Right - rect.Left) / scale;
        check($"the window behind the palette moved, not the palette ({width:n0} of {area.Width:n0} wide)",
            Math.Abs(width - (area.Width / 2)) < 24 && rect.Left / scale < area.Left + 12);

        work.Close();
    }

    /// <summary>What the history would paste back into, without pasting anything.</summary>
    private static async Task ClipboardReturns(Action<string, bool> check)
    {
        var clipboard = new ClipboardModule();
        clipboard.Start();
        try
        {
            clipboard.Commands().First().Run(new ModuleCommandContext(4321));
            await Settled();

            var history = Application.Current.Windows.OfType<ClipboardHistoryWindow>().FirstOrDefault();
            var target = typeof(ClipboardHistoryWindow)
                .GetField("_returnTo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(history);
            check("the clipboard history opens, aimed at the window they were in",
                history is { IsVisible: true } && (nint)target! == 4321);
        }
        finally
        {
            clipboard.Stop();
        }
    }

    // ---- driving it ----

    private static async Task<PaletteWindow> Type(string text, nint mustBeInFront = 0)
    {
        if (Desk.Window is { IsVisible: true } still) still.HidePalette();
        await Settled();

        if (mustBeInFront != 0 && GetForegroundWindow() != mustBeInFront)
            throw new InvalidOperationException("Something else took the foreground; stopping rather than moving it.");

        Desk.PressShortcut();
        var window = await Desk.UntilOpen();
        window.Query.Text = text;
        await Settled();
        return window;
    }

    /// <summary>The key itself, through the window's own handler, and seen by nothing else.</summary>
    private static void Enter(PaletteWindow window) => Press(window, Key.Enter);

    private static void Escape(PaletteWindow window) => Press(window, Key.Escape);

    private static void Press(PaletteWindow window, Key key) =>
        window.Query.RaiseEvent(new KeyEventArgs(
            Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });

    private static async Task Settled()
    {
        await Task.Delay(120);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static string Top(PaletteWindow window) => Titles(window).FirstOrDefault() ?? "(nothing)";

    private static List<string> Titles(PaletteWindow window) =>
        window.Results.Items.Cast<PaletteCommand>().Select(c => c.Title).ToList();

    private static void Picture(PaletteWindow window, string? folder, string name)
    {
        if (folder is null) return;

        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap(
            (int)(window.ActualWidth * 1.5), (int)(window.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }

    /// <summary>Lists what a module offers without starting it.</summary>
    private sealed class StandIn(IModule real) : IOffersCommands
    {
        public string Id => real.Id;
        public string Name => real.Name;
        public string Description => real.Description;
        public bool EnabledByDefault => false;
        public IEnumerable<ModuleCommand> Commands() => ((IOffersCommands)real).Commands();
        public void Start() { }
        public void Stop() { }
    }

    private sealed class Broken : IOffersCommands
    {
        public string Id => "broken";
        public string Name => "Broken on purpose";
        public string Description => "Throws when asked for its commands.";
        public bool EnabledByDefault => false;
        public IEnumerable<ModuleCommand> Commands() => throw new InvalidOperationException("on purpose");
        public void Start() { }
        public void Stop() { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out NativeRect rect);
}
