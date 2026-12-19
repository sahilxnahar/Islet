// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.TextReplace.Harness;

/// <summary>
/// Loads both of the module's views for real and renders them to PNG.
///
/// XAML is parsed at run time, so a mistyped StaticResource or a style that does
/// not apply compiles perfectly and then throws the first time a user opens the
/// window. Constructing each view here turns that into something a run can catch,
/// and the image makes the result reviewable rather than merely non-throwing.
/// </summary>
internal static class UiShot
{
    internal static string Capture(TextReplaceModule module, string directory)
    {
        Directory.CreateDirectory(directory);

        var notes = new List<string>();

        // The list window, with its own editor pane.
        module.ShowList();

        var window = Application.Current.Windows.OfType<ReplacementsWindow>().FirstOrDefault();
        if (window is null) return "FAIL  the list window did not open.";

        window.UpdateLayout();
        notes.Add(Save(window, Path.Combine(directory, "list-window.png"), window.ActualWidth, window.ActualHeight));

        // Again with a ruled entry selected. The empty editor only ever shows the
        // rule controls at their defaults, which would look identical whether or
        // not LoadEditor actually reads an entry's rules back out.
        var ruled = module.Entries.LastOrDefault(e => !e.IsPlain);
        if (ruled is null)
        {
            notes.Add("note  no ruled entry in the list, so the populated editor was not rendered.");
        }
        else
        {
            window.View.EntryList.SelectedItem = ruled;
            window.View.EntryList.ScrollIntoView(ruled);
            window.UpdateLayout();

            notes.Add(Save(window, Path.Combine(directory, "list-window-rules.png"),
                           window.ActualWidth, window.ActualHeight));
        }

        // The settings page the host puts in its own window.
        var view = module.CreateSettingsView() as UserControl;
        if (view is null) return "FAIL  the settings view was not a UserControl.";

        var host = new Window
        {
            Width = 540,
            Height = 900,
            Background = new SolidColorBrush(Color.FromRgb(0x15, 0x14, 0x1A)),
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
            Title = "Islet settings page",
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(22),
                Content = view,
            },
        };

        host.Show();
        host.UpdateLayout();
        notes.Add(Save(host, Path.Combine(directory, "settings-view.png"), host.ActualWidth, host.ActualHeight));

        host.Close();
        window.Close();

        return string.Join(Environment.NewLine, notes);
    }

    private static string Save(FrameworkElement element, string path, double width, double height)
    {
        if (width <= 0 || height <= 0) return $"FAIL  {Path.GetFileName(path)}: the view laid out to nothing.";

        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var file = File.Create(path);
        encoder.Save(file);

        return $"  pass  rendered {Path.GetFileName(path)} at {(int)width}x{(int)height}";
    }
}
