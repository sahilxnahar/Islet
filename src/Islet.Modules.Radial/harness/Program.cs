// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Agents;
using Islet.Modules.Radial;

namespace Islet.Modules.Radial.Harness;

/// <summary>
/// Drives the radial menu and the agents page by hand, outside the app.
///
/// Neither module can be judged from a checks run. A ring is about how it feels
/// under the hand — whether it is there before you have finished pressing the
/// shortcut, whether a short flick lands where a long one would — and an agents
/// page is about whether it finds the real processes on a real machine and leaves
/// the near misses alone. So this hosts both in a window and, on a switch, scripts
/// the ring: opens it, points the mouse in a direction, and photographs the screen.
///
/// It takes the two theme dictionaries from Islet.App by reading the files where
/// they live, so the screenshots show the house style rather than an approximation
/// of it, in whichever of light and dark is asked for. Nothing in Islet.App is
/// touched.
///
/// It moves the mouse pointer, so: it never sends a keystroke of any kind, it puts
/// the pointer back where it found it, and the whole scripted run is under five
/// seconds. Several sessions are working on this machine and the pointer is shared.
/// </summary>
internal static partial class Program
{
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDesktopWindow();

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindowDC(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr window, IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateCompatibleDC(IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr SelectObject(IntPtr dc, IntPtr obj);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(
        IntPtr destination, int x, int y, int width, int height,
        IntPtr source, int sourceX, int sourceY, uint rop);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr obj);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(IntPtr dc);

    private static string _shots = Path.Combine(Path.GetTempPath(), "islet-radial-shots");
    private static RadialModule? _radial;

    [STAThread]
    private static void Main(string[] args)
    {
        var dark = Array.IndexOf(args, "light") < 0;
        var scripted = Array.IndexOf(args, "demo") >= 0;
        var settingsTab = Array.IndexOf(args, "settings") >= 0;

        foreach (var arg in args)
        {
            if (arg.StartsWith("out=", StringComparison.Ordinal)) _shots = arg[4..];
        }

        Directory.CreateDirectory(_shots);

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Resources = Theme(dark);

        _radial = new RadialModule();
        _radial.Start();

        var agents = new AgentsModule();
        agents.Start();

        var window = Shell(agents, dark, settingsTab);
        app.MainWindow = window;

        // Subscribed before Show, not after: Loaded has already fired by the time
        // Show returns, so a handler attached afterwards is never called. That cost
        // one silent run of this harness doing nothing at all.
        if (scripted)
        {
            window.Loaded += (_, _) => app.Dispatcher.BeginInvoke(
                DispatcherPriority.ApplicationIdle, async () => await Demo(window, dark, settingsTab));
        }

        window.Show();

        app.Run();

        _radial.Stop();
        agents.Stop();
    }

    /// <summary>
    /// The app's own dictionaries, read from Islet.App's source rather than copied
    /// into this project. The palette first, then the styles, which is the order
    /// App.xaml uses and the order the styles need.
    /// </summary>
    private static ResourceDictionary Theme(bool dark)
    {
        var folder = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Islet.App"));

        var merged = new ResourceDictionary();
        merged.MergedDictionaries.Add(Load(Path.Combine(folder, dark ? "Theme.Dark.xaml" : "Theme.Light.xaml")));
        merged.MergedDictionaries.Add(Load(Path.Combine(folder, "Theme.xaml")));
        return merged;

        static ResourceDictionary Load(string path)
        {
            using var stream = File.OpenRead(path);
            return (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
        }
    }

    private static Window Shell(AgentsModule agents, bool dark, bool settingsTab)
    {
        var tabs = new TabControl { Margin = new Thickness(0) };

        // The app gives a workspace view a themed page to sit on; a bare TabControl
        // gives it the system white, which would make a screenshot of the page look
        // like something the module did.
        tabs.SetResourceReference(Control.BackgroundProperty, "Bg");
        tabs.SetResourceReference(Control.ForegroundProperty, "Ink");
        tabs.BorderThickness = new Thickness(0);

        tabs.Items.Add(new TabItem
        {
            Header = "Agents",
            Content = new Border
            {
                Padding = new Thickness(20),
                Child = (UIElement)agents.CreateWorkspaceView(),
            },
        });

        tabs.Items.Add(new TabItem
        {
            Header = "Radial settings",
            Content = new Border
            {
                Padding = new Thickness(20),
                Child = (UIElement)_radial!.CreateSettingsView(),
            },
        });

        var open = new Button
        {
            Content = "Open the ring at the pointer",
            Margin = new Thickness(20, 12, 20, 12),
            Padding = new Thickness(14, 7, 14, 7),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        open.Click += (_, _) => _radial!.Open();

        tabs.SelectedIndex = settingsTab ? 1 : 0;

        var root = new DockPanel();
        DockPanel.SetDock(open, Dock.Bottom);
        root.Children.Add(open);
        root.Children.Add(tabs);

        var window = new Window
        {
            Title = "Islet — radial and agents harness (" + (dark ? "dark" : "light") + ")",
            Width = 880,
            Height = 740,
            Content = root,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };

        window.SetResourceReference(Control.BackgroundProperty, "Bg");
        window.SetResourceReference(Control.ForegroundProperty, "Ink");
        return window;
    }

    // ---- the scripted run ----

    /// <summary>
    /// Opens the ring and points at it, photographing the screen as it goes.
    ///
    /// The pointer is put back where it was found at the end, and no key is ever
    /// synthesised: the ring is dismissed by calling its own cancel through the
    /// Escape key handler, not by sending Escape to whatever happens to be in
    /// front. The desktop is shared with several other sessions and with the
    /// person using it.
    /// </summary>
    private static async Task Demo(Window window, bool dark, bool settingsShot)
    {
        var suffix = dark ? "dark" : "light";

        GetCursorPos(out var wasAt);

        try
        {
            await Shoot(window, (settingsShot ? "settings-" : "harness-") + suffix);

            // With the settings page up there is nothing to script: it is a page,
            // not an interaction. Photograph it and stop.
            if (settingsShot) { Application.Current.Shutdown(); return; }

            // Somewhere with room around it, on the primary screen.
            var centreX = (int)(SystemParameters.PrimaryScreenWidth / 2);
            var centreY = (int)(SystemParameters.PrimaryScreenHeight / 2);

            SetCursorPos(centreX, centreY);
            await Task.Delay(150);

            _radial!.Open();
            await Task.Delay(260);

            await Screen("ring-opened-" + suffix, centreX, centreY);

            // A short flick — 70 px, well inside the ring and nowhere near its rim.
            // That it selects at all is the whole point of the module.
            Point(centreX, centreY, 70, 45);
            await Task.Delay(260);
            await Screen("ring-flick-short-" + suffix, centreX, centreY);

            // The same direction, far outside the window. It has to choose the
            // same slot.
            Point(centreX, centreY, 520, 45);
            await Task.Delay(260);
            await Screen("ring-flick-far-" + suffix, centreX, centreY);

            // Straight up — the wrap at twelve o'clock, the one people flick at
            // most and the one most likely to be wrong.
            Point(centreX, centreY, 120, 0);
            await Task.Delay(260);
            await Screen("ring-up-" + suffix, centreX, centreY);

            // Back into the dead zone: nothing selected, and the middle says so.
            Point(centreX, centreY, 12, 90);
            await Task.Delay(260);
            await Screen("ring-deadzone-" + suffix, centreX, centreY);

            // The sub-ring, at the slot that has one.
            Point(centreX, centreY, 120, 180);
            await Task.Delay(200);
            Commit();
            await Task.Delay(300);
            Point(centreX, centreY, 120, 60);
            await Task.Delay(260);
            await Screen("ring-submenu-" + suffix, centreX, centreY);

            Cancel();
            await Task.Delay(200);
            await Screen("after-cancel-" + suffix, centreX, centreY);
        }
        finally
        {
            Cancel();
            SetCursorPos(wasAt.X, wasAt.Y);
        }

        Log.Write("harness: screenshots in " + _shots);
        Console.WriteLine(_shots);
    }

    /// <summary>Puts the pointer at an angle and distance from a centre, in screen pixels.</summary>
    private static void Point(int centreX, int centreY, double distance, double angleDegrees)
    {
        var radians = angleDegrees * (Math.PI / 180.0);
        var x = centreX + (int)Math.Round(distance * Math.Sin(radians));
        var y = centreY - (int)Math.Round(distance * Math.Cos(radians));
        SetCursorPos(x, y);
    }

    private static void Commit() => Send(System.Windows.Input.Key.Enter);

    private static void Cancel() => Send(System.Windows.Input.Key.Escape);

    /// <summary>
    /// Raises a key event on the ring's own window, through WPF, rather than
    /// synthesising a keystroke into whatever has the foreground. The difference
    /// matters: a synthesised key goes wherever the foreground happens to be, and
    /// on a machine where other sessions keep stealing it that is how a test ends
    /// up typing into somebody else's window.
    /// </summary>
    private static void Send(System.Windows.Input.Key key)
    {
        foreach (Window window in Application.Current.Windows)
        {
            if (window.GetType().Name != "RadialWindow" || !window.IsVisible) continue;

            var source = PresentationSource.FromVisual(window);
            if (source is null) continue;

            window.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key)
            {
                RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent,
            });

            return;
        }
    }

    // ---- photographs ----

    /// <summary>The window's own contents, rendered rather than photographed.</summary>
    private static async Task Shoot(Window window, string name)
    {
        await Task.Delay(400);

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(
            (int)(window.ActualWidth * dpi.DpiScaleX),
            (int)(window.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);

        bitmap.Render(window);
        Write(bitmap, name);
    }

    /// <summary>
    /// A square of the actual screen around a point, which is the only way to see
    /// a layered window composited over what is behind it. CAPTUREBLT is what
    /// includes layered windows at all.
    /// </summary>
    private static async Task Screen(string name, int centreX, int centreY, int half = 300)
    {
        await Task.Delay(60);

        const uint SrcCopy = 0x00CC0020;
        const uint CaptureBlt = 0x40000000;

        var desktop = GetDesktopWindow();
        var screenDc = GetWindowDC(desktop);
        var memoryDc = CreateCompatibleDC(screenDc);

        var side = half * 2;
        var bitmap = CreateCompatibleBitmap(screenDc, side, side);
        var previous = SelectObject(memoryDc, bitmap);

        try
        {
            if (!BitBlt(memoryDc, 0, 0, side, side, screenDc,
                        centreX - half, centreY - half, SrcCopy | CaptureBlt))
            {
                return;
            }

            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                bitmap, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());

            Write(source, name);
        }
        finally
        {
            SelectObject(memoryDc, previous);
            DeleteObject(bitmap);
            DeleteDC(memoryDc);
            _ = ReleaseDC(desktop, screenDc);

        }
    }

    private static void Write(BitmapSource bitmap, string name)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var path = Path.Combine(_shots, name + ".png");
        using var file = File.Create(path);
        encoder.Save(file);

        Console.WriteLine(path + "  " +
            bitmap.PixelWidth.ToString(CultureInfo.InvariantCulture) + "x" +
            bitmap.PixelHeight.ToString(CultureInfo.InvariantCulture));
    }
}
