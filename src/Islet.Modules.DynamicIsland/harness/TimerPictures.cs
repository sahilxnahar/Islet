// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.DynamicIsland.Harness;

/// <summary>
/// Pictures of the timer in the pill and in the panel, at readings that never change, so that
/// two sets can be compared byte for byte.
/// </summary>
internal static partial class Harness
{
    private static int TimerPictures(string[] args)
    {
        var into = args.Length > 1 ? args[1] : Path.GetTempPath();
        var theme = args.Length > 2 ? args[2].ToLowerInvariant() : "dark";
        Directory.CreateDirectory(into);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app, theme);

        IslandTimerState Block(IslandTimerPhase phase, double left, double of, bool held, int done) =>
            new(phase, TimeSpan.FromMinutes(left), TimeSpan.FromMinutes(of), held, done);

        Focus.SetAvailable(true);
        Picture("focus", () => Focus.Publish(Block(IslandTimerPhase.Focus, 18, 25, false, 2)));
        Picture("focus-held", () => Focus.Publish(Block(IslandTimerPhase.Focus, 18, 25, true, 2)));
        Picture("break", () => Focus.Publish(Block(IslandTimerPhase.ShortBreak, 3.5, 5, false, 1)));
        Picture("idle", Focus.Clear);
        Picture("days", () => Other.Publish(new IslandTimerState(
            IslandTimerPhase.Countdown, new TimeSpan(99, 59, 59), new TimeSpan(100, 0, 0), false, 0) { Name = "Washing" }));

        Picture("hours", () => Other.Publish(new IslandTimerState(
            IslandTimerPhase.Countdown, new TimeSpan(9, 59, 59), new TimeSpan(10, 0, 0), false, 0) { Name = "Washing" }));

        app.Shutdown();
        return 0;

        void Picture(string name, Action publish)
        {
            var window = new IslandWindow(Settings.Load())
            {
                Opacity = 0,
                IsHitTestVisible = false,
                StartExpanded = true,
                MediaOptions = new IslandExtrasOptions(),
            };
            window.Show();
            publish();
            Pump(TimeSpan.FromMilliseconds(600));

            // The bar's length is worked out from a width that is only known once it is drawn.
            window.ApplyLive();
            Pump(TimeSpan.FromMilliseconds(400));

            Draw(window.PomodoroRow, $"{theme}-{name}-row");
            Draw((FrameworkElement)window.Content, $"{theme}-{name}-panel");

            window.DriveExpanded(false);
            Pump(TimeSpan.FromMilliseconds(600));
            if (window.PillTimer.Visibility == Visibility.Visible)
            {
                var middle = (FrameworkElement)window.PillTimer.Parent;
                Draw(middle, $"{theme}-{name}-pill");

                var left = middle.TranslatePoint(default, window.PillClock).X - window.PillClock.ActualWidth;
                var right = window.PillBatteryIcon.TranslatePoint(default, middle).X - middle.ActualWidth;
                Say($"{name}: {left:0.0} clear of the clock ({window.PillClock.Text}) and {right:0.0} clear of the battery ({window.PillBattery.Text})");
            }

            window.Close();
            Pump(TimeSpan.FromMilliseconds(60));
        }

        void Draw(FrameworkElement what, string name)
        {
            const int scale = 2;
            var size = new Rect(0, 0, Math.Ceiling(what.ActualWidth), Math.Ceiling(what.ActualHeight));

            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(theme == "light" ? Color.FromRgb(0xF4, 0xF5, 0xF7) : Color.FromRgb(0x1E, 0x24, 0x2C)), null, size);
                context.DrawRectangle(new VisualBrush(what) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, size);
            }

            var bitmap = new RenderTargetBitmap((int)size.Width * scale, (int)size.Height * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(drawing);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var path = Path.Combine(into, name + ".png");
            using var stream = File.Create(path);
            encoder.Save(stream);
            Say($"wrote {path}");
        }
    }
}
