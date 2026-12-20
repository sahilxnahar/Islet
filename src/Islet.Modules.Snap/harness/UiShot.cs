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

            // The whole page, not the first screenful.
            //
            // The page's root is a ScrollViewer, and a ScrollViewer fills whatever
            // height it is given and scrolls the rest away. So it is taken out of
            // the chain and its content put in its place, and the result is laid
            // out with no height limit at all.
            //
            // There is no window here on purpose. A window arranges its content to
            // its own size and Windows clamps a window to the desktop, so a page
            // taller than the screen cannot be photographed through one however
            // large it is made — that is what the first two attempts at this did,
            // and both produced the same picture cut off halfway down the page. A
            // card could have been added to this page and never appeared in the
            // one image that is supposed to show what a user sees.
            if (view.Content is ScrollViewer scroller && scroller.Content is UIElement inner)
            {
                scroller.Content = null;
                view.Content = inner;
            }

            var content = new Border
            {
                Padding = new Thickness(20),
                Background = new SolidColorBrush(Color.FromRgb(0x15, 0x14, 0x1A)),
                Child = view,
            };

            content.Measure(new Size(540, double.PositiveInfinity));
            content.Arrange(new Rect(new Point(0, 0), content.DesiredSize));
            content.UpdateLayout();

            var path = Path.Combine(directory, "snap-settings.png");
            Save(content, content.DesiredSize, path);

            note(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"settings page rendered to {path} at {content.DesiredSize.Width:F0}x{content.DesiredSize.Height:F0}"));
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

    private static void Save(FrameworkElement element, Size size, string path)
    {
        var width = (int)Math.Ceiling(size.Width);
        var height = (int)Math.Ceiling(size.Height);
        if (width <= 0 || height <= 0) return;

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
