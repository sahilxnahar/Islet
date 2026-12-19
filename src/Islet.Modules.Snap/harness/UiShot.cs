// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Snap.Harness;

/// <summary>
/// Loads the module's settings page for real and renders it to PNG.
///
/// XAML is parsed at run time, so a mistyped StaticResource or a style that does
/// not apply compiles perfectly and then throws the first time a user opens the
/// settings window. Constructing the view here turns that into something a run
/// can catch, and the image makes the result reviewable rather than merely
/// non-throwing.
/// </summary>
internal static class UiShot
{
    internal static void Capture(
        SnapModule module, string directory, Action<string> note, Action<string, string> fail)
    {
        try
        {
            Directory.CreateDirectory(directory);
            MergeTheme();

            if (module.CreateSettingsView() is not UserControl view)
            {
                fail("settings page", "the view was not a UserControl");
                return;
            }

            var host = new Window
            {
                Width = 540,
                Height = 1180,
                Background = new SolidColorBrush(Color.FromRgb(0x15, 0x14, 0x1A)),
                Content = new Border { Padding = new Thickness(20), Child = view },
                WindowStyle = WindowStyle.None,
                ShowActivated = false,
                ShowInTaskbar = false,

                // Off the side of every monitor: the page has to be laid out for
                // real to be rendered, but it must not take the foreground away
                // from the windows this run is still moving about.
                Left = -4000,
                Top = -4000,
            };

            host.Show();
            host.UpdateLayout();

            var path = Path.Combine(directory, "snap-settings.png");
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
    /// Merges Islet's real theme into this process before the page is built.
    ///
    /// Without it the render comes out unstyled: colours are DynamicResource now,
    /// and a DynamicResource whose key is absent simply falls back instead of
    /// throwing, so the screenshot silently stopped resembling what a user sees.
    /// The shapes live in Theme.xaml and the colours in a palette beside it; both
    /// are needed, and the dark one is what the picture is reviewed against.
    /// </summary>
    private static void MergeTheme()
    {
        if (Application.Current is not { } app) return;

        foreach (var source in new[] { "Theme.xaml", "Theme.Dark.xaml" })
        {
            var uri = new Uri($"pack://application:,,,/Islet;component/{source}", UriKind.Absolute);
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = uri });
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
