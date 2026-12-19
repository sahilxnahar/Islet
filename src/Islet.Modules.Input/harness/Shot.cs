// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Input.Harness;

/// <summary>
/// Renders the module's real windows to PNG.
///
/// Worth more than it looks. XAML and resource lookups happen at run time, so a
/// page that compiles cleanly can still throw or come out unstyled the first time
/// anybody opens it. Building the views for real here turns that into something a
/// run catches, and the picture makes the result reviewable rather than merely
/// non-throwing.
///
/// Nothing of the desktop is captured — only Islet's own windows, drawn from their
/// own visual trees. A screen grab would have the user's work in it.
/// </summary>
internal static class Shot
{
    internal static string Directory => Path.Combine(
        Path.GetTempPath(), "islet-input-harness");

    internal static void SaveSettings(InputModule module, Action<string> note, Action<string, string> fail)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);

            if (module.CreateSettingsView() is not UserControl view)
            {
                fail("settings page", "the view was not a UserControl");
                return;
            }

            var host = new Window
            {
                Width = 560,
                Height = 980,
                Background = new SolidColorBrush(Color.FromRgb(0x15, 0x14, 0x1A)),
                Content = new Border { Padding = new Thickness(20), Child = view },
                WindowStyle = WindowStyle.None,
                ShowActivated = false,
                ShowInTaskbar = false,

                // Off the side of every monitor. The page has to be laid out for
                // real to be rendered, but it must not take the foreground from
                // whatever somebody is working in.
                Left = -4000,
                Top = -4000,
            };

            host.Show();
            host.UpdateLayout();

            var path = Path.Combine(Directory, "input-settings.png");
            Save(host, path);
            host.Close();

            note($"settings page rendered to {path}");
        }
        catch (Exception ex)
        {
            fail("settings page", $"threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Captures the cleaning panel from the window the module actually put on the
    /// screen, not a rebuilt copy of it. Only the first screen's panel: the rest
    /// are the same thing.
    /// </summary>
    internal static void SaveOverlay(CleaningOverlay overlay, Action<string> note)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);

            var window = overlay.Windows.Count > 0 ? overlay.Windows[0] : null;
            if (window is null)
            {
                note("no cleaning panel to render");
                return;
            }

            window.UpdateLayout();

            var path = Path.Combine(Directory, "cleaning-panel.png");
            Save(window, path);
            note($"cleaning panel rendered to {path}");
        }
        catch (Exception ex)
        {
            note($"cleaning panel not rendered: {ex.GetType().Name} {ex.Message}");
        }
    }

    private static void Save(FrameworkElement element, string path)
    {
        var width = (int)Math.Ceiling(element.ActualWidth);
        var height = (int)Math.Ceiling(element.ActualHeight);
        if (width <= 0 || height <= 0) return;

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
