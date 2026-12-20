// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Islet.Modules.Snap.Probe;

/// <summary>
/// One ordinary window, for the live checks to experiment on.
///
/// Usage:  Islet.Modules.Snap.Probe.exe "A title" [x y width height] [--linger]
///
/// <c>--linger</c> makes it behave like the applications quit on close exists
/// for: closing the visible window does not end the process, which carries on
/// holding a hidden top-level window the way a program with a tray icon does. The
/// hidden window answers <c>WM_CLOSE</c> by shutting down, which is exactly what
/// quit on close is relying on and exactly what a program that ignores the
/// message would not do.
///
/// It also gives up after five minutes whatever happens. A probe left behind by a
/// harness that crashed should not still be on somebody's desktop tomorrow.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var title = args.Length > 0 ? args[0] : "Islet window probe";
        var linger = Array.Exists(args, a => string.Equals(a, "--linger", StringComparison.Ordinal));

        var x = Number(args, 1, 120);
        var y = Number(args, 2, 120);
        var width = Number(args, 3, 720);
        var height = Number(args, 4, 480);

        var application = new Application
        {
            ShutdownMode = linger ? ShutdownMode.OnExplicitShutdown : ShutdownMode.OnLastWindowClose,
        };

        Window? hidden = null;

        application.Startup += (_, _) =>
        {
            if (linger) hidden = OpenTheHiddenWindow(application);

            var window = new Window
            {
                Title = title,
                Width = width,
                Height = height,
                Left = x,
                Top = y,

                // A plain resizable window with a caption: everything this module
                // looks at when it decides whether a window is one of yours.
                WindowStyle = WindowStyle.SingleBorderWindow,
                ResizeMode = ResizeMode.CanResize,
                ShowInTaskbar = true,
                Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1A, 0x22)),
                Content = new TextBlock
                {
                    Text = title,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB4, 0xC8)),
                    FontSize = 20,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };

            window.Show();
        };

        var deadline = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        deadline.Tick += (_, _) =>
        {
            deadline.Stop();
            hidden?.Close();
            application.Shutdown();
        };

        deadline.Start();

        return application.Run();
    }

    /// <summary>
    /// The window a tray application keeps when its last real window has gone:
    /// top-level, so <c>EnumWindows</c> finds it, never shown, and ending the
    /// process when it is asked to close.
    /// </summary>
    private static Window OpenTheHiddenWindow(Application application)
    {
        var hidden = new Window
        {
            Title = string.Empty,
            Width = 1,
            Height = 1,

            // Far off the side of every monitor and never in the task bar: this
            // must not be something a person can see or click.
            Left = -32000,
            Top = -32000,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
        };

        hidden.Closing += (_, _) => application.Shutdown();

        hidden.Show();
        hidden.Hide();

        return hidden;
    }

    private static int Number(string[] args, int index, int fallback) =>
        index < args.Length && int.TryParse(args[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
}
