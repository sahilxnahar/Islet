// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using Islet.Core.Languages;
using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Pomodoro.Harness;

/// <summary>
/// The settings page and the end-of-block notices, drawn in English, in Hindi and in the
/// pretend language, with what the drawing says about itself: which fonts the letters came
/// from, how tall the lines are, and anything that did not fit.
///
/// Wrong glyphs and cut-off words are what goes wrong here, and neither throws.
/// </summary>
internal static partial class Harness
{
    /// <summary>The settings window at its narrowest, less the list down its side, and at its usual size.</summary>
    private static readonly int[] PageWidths = [420, 640];

    private static int Languages(string[] args)
    {
        if (args.Length < 2) return Help();

        var into = args[1];
        Directory.CreateDirectory(into);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);
        LoadTheme(app);

        foreach (var language in (string[])["en", "hi", PretendLanguage.Code])
        {
            LanguageChoice.Use(language);
            Console.WriteLine();
            Say(language);

            foreach (var width in PageWidths) DrawPage(into, language, width);
            DrawNotices(into, language);
        }

        app.Shutdown();
        return 0;
    }

    private static void DrawPage(string into, string language, int width)
    {
        // Not shown. Everything it needs from a window — the theme, the fonts, a size — it
        // is given here, and a page nobody can see cannot take the keyboard from anybody.
        var page = new Border
        {
            Background = (Brush)Application.Current.FindResource("Bg"),
            Padding = new Thickness(18),
            Width = width,
            Child = new PomodoroSettingsView(new PomodoroOptions(), () => { }),
        };
        System.Windows.Documents.TextElement.SetFontFamily(page, new FontFamily("Segoe UI Variable Text, Segoe UI"));

        page.Measure(new Size(width, double.PositiveInfinity));
        page.Arrange(new Rect(page.DesiredSize));
        page.UpdateLayout();

        // The boxes are named by their labels through a binding, which arrives a moment later.
        Pump(TimeSpan.FromMilliseconds(100));

        SaveAt(page, Path.Combine(into, $"pomodoro-page-{language}-{width}.png"));

        var texts = Below(page).OfType<TextBlock>().Where(static t => t.IsVisible || t.ActualHeight > 0).Where(static t => t.Text.Length > 0).ToList();

        Say($"page {width} wide: {page.ActualHeight:n0} tall, {texts.Count} texts");
        Say($"  fonts: {string.Join(", ", FontsIn(page).GroupBy(static f => f).OrderByDescending(static g => g.Count()).Select(static g => $"{g.Key} x{g.Count()}"))}");
        Say($"  one line of: {LineHeights(texts)}");

        foreach (var text in texts.Where(static t => DoesNotFit(t))) Say($"  CUT OFF: {text.Text}");
        foreach (var control in Below(page).OfType<Control>().Where(static c => c is ComboBox or CheckBox))
            Say($"  read out as: {(AutomationProperties.GetLabeledBy(control) as TextBlock)?.Text ?? UIElementAutomationPeer.CreatePeerForElement(control).GetName()}");
    }

    /// <summary>The two end-of-block notices in the real island, in a window well off the screen.</summary>
    private static void DrawNotices(string into, string language)
    {
        var clock = new PomodoroClock(new PomodoroOptions());
        var start = DateTimeOffset.Now;
        clock.StartOrResume(start);
        clock.Tick(start + clock.Total);

        // The island says nothing about a timer it does not know is there.
        var seat = new IslandTimerSeat(static _ => { });
        seat.SetAvailable(true);
        seat.Publish(clock.Read(start + TimeSpan.FromMinutes(25)));

        foreach (var expanded in new[] { false, true })
        {
            var window = new IslandWindow(new Settings()) { StartExpanded = expanded, ShowActivated = false };
            window.Show();
            window.Left = -4000;
            Pump(TimeSpan.FromMilliseconds(500));

            IslandTimer.Announce(PomodoroModule.Notice(PomodoroEvent.FocusEnded, clock));
            Pump(TimeSpan.FromMilliseconds(700));

            Save(window, Path.Combine(into, $"pomodoro-notice-{language}-{(expanded ? "open" : "closed")}.png"));
            foreach (var text in Below(window).OfType<TextBlock>().Where(static t => t.IsVisible && t.Text.Length > 0 && DoesNotFit(t))) Say($"  CUT OFF in the island: {text.Text}");

            window.Close();
            Pump(TimeSpan.FromMilliseconds(100));
        }

        seat.Clear();
        seat.SetAvailable(false);
    }

    /// <summary>
    /// Clipped by what it is in, or shortened to "…" because its line is wider than its place.
    /// </summary>
    private static bool DoesNotFit(TextBlock text)
    {
        for (DependencyObject? at = text; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is not FrameworkElement around || LayoutInformation.GetLayoutClip(around) is not { } clip) continue;

            var place = text.TransformToAncestor(around).TransformBounds(new Rect(text.RenderSize));
            if (place.Right > clip.Bounds.Right + 1 || place.Bottom > clip.Bounds.Bottom + 1) return true;
        }

        if (text.TextWrapping != TextWrapping.NoWrap) return false;

        var line = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return line.DesiredSize.Width > text.ActualWidth + 1.5;
    }

    /// <summary>What one line comes to at each size of type there is on it.</summary>
    private static string LineHeights(List<TextBlock> texts) => string.Join(", ", texts
        .Where(static t => t.ActualHeight > 0 && double.IsNaN(t.LineHeight))
        .GroupBy(static t => t.FontSize)
        .OrderBy(static g => g.Key)
        .Select(static g => string.Create(CultureInfo.InvariantCulture, $"{g.Key} is {g.Min(static t => t.ActualHeight):0.#}")));

    /// <summary>The font every run of letters on it was really drawn with, which is not always the one that was asked for.</summary>
    private static IEnumerable<string> FontsIn(Visual root)
    {
        foreach (var visual in Below(root).OfType<Visual>().Prepend(root))
        {
            if (VisualTreeHelper.GetDrawing(visual) is not { } drawing) continue;
            foreach (var run in RunsIn(drawing)) yield return run;
        }

        static IEnumerable<string> RunsIn(Drawing drawing) => drawing switch
        {
            DrawingGroup group => group.Children.SelectMany(RunsIn),
            GlyphRunDrawing run => [Path.GetFileName(run.GlyphRun.GlyphTypeface.FontUri.LocalPath) + (run.GlyphRun.GlyphIndices.Contains((ushort)0) ? " WITH EMPTY BOXES" : "")],
            _ => [],
        };
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }

    private static void SaveAt(FrameworkElement page, string path)
    {
        const double Scale = 1.5;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth * Scale), (int)Math.Ceiling(page.ActualHeight * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(page);

        using var stream = File.Create(path);
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } }.Save(stream);
    }
}
