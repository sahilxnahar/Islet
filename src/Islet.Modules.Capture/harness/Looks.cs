// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using Islet.Modules.Capture.Recording;

namespace Islet.Modules.Capture.Harness;

/// <summary>Each window of the module as a picture, to be looked at. Everything in them is made up.</summary>
internal static class Looks
{
    private static readonly ScreenRect Away = new(-9000, -6000, -9000 + 1000, -6000 + 640);

    internal static int Run(string folder, string themes, string? film = null)
    {
        Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        foreach (var theme in (string[])["Light", "Dark"])
        {
            app.Resources.MergedDictionaries.Clear();
            foreach (var file in (string[])[$"Theme.{theme}.xaml", "Theme.xaml"])
            {
                using var stream = File.OpenRead(Path.Combine(themes, file));
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
            }

            void Keep(string name, Window window)
            {
                Drawn.Wait(500);
                Save((FrameworkElement)window.Content, window.Background, Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{name}-{theme}.png")));
            }

            var options = new CaptureOptions { Folder = @"D:\Pictures\Screenshots" };
            foreach (var colour in (uint[])[0x2B5C8A, 0xF4F1EA, 0xE51C23, 0x1E88E5])
                options.Remember(new Rgb((byte)(colour >> 16), (byte)(colour >> 8), (byte)colour));

            var page = Drawn.Page(Away.Width, Away.Height);
            var capturer = new Capturer(options) { PickFolder = _ => null };

            var session = Begin(capturer, page, CaptureTool.Screenshot);
            Keep("start", capturer.Windows[0]);
            session.PointerDown(Away.Left + 80, Away.Top + 120, 8);
            session.PointerMoved(Away.Left + 800, Away.Top + 460);
            Keep("dragging", capturer.Windows[0]);
            session.PointerUp(Away.Left + 800, Away.Top + 460);
            Mark(session, MarkKind.Arrow, 300, 300, 420, 200);
            Mark(session, MarkKind.Box, 440, 150, 600, 220);
            Mark(session, MarkKind.Line, 120, 420, 400, 420);
            Mark(session, MarkKind.Step, 640, 300, 640, 300);
            Mark(session, MarkKind.Step, 700, 300, 700, 300);
            Mark(session, MarkKind.Hide, 100, 170, 260, 200);
            session.Drawing.AddText(Away.Left + 470, Away.Top + 380, "Look here", 1.25);
            session.Redraw();
            Keep("drawing", capturer.Windows[0]);
            capturer.Leave();

            session = Begin(capturer, page, CaptureTool.Colour);
            session.PointerMoved(Away.Left + 300, Away.Top + 43);
            Keep("colour", capturer.Windows[0]);
            capturer.Leave();

            var settings = Off(new Window { Width = 760, Height = 2000, Content = new CaptureSettingsView(options) });
            settings.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Bg");
            settings.Show();
            Keep("settings", settings);
            settings.Close();

            foreach (var (name, window) in new (string, Window)[]
                     {
                         ("text", new TextWindow(Pixels.From(page), options)),
                         ("qr", new QrWindow(Code(Tests.QrSamples.All[1].Picture))),
                     })
            {
                Off(window).Show();
                Drawn.Wait(2500);
                Keep(name, window);
                window.Close();
            }

            var bar = new RecordingBar(null, default, () => { }, () => { });
            Off(bar).Show();
            Keep("recording-ready", bar);
            bar.SaySound("With the computer's sound and the microphone");
            bar.Show(RecorderState.Recording, false, TimeSpan.FromSeconds(83));
            Keep("recording", bar);
            bar.Show(RecorderState.Recording, true, TimeSpan.FromSeconds(83));
            Keep("recording-paused", bar);
            bar.Close();

            if (film is not null)
            {
                var edit = new EditWindow(film);
                Off(edit).Show();
                Drawn.Wait(2500);
                Keep("edit", edit);
                edit.Close();
            }

            Notice.Show("Recording stopped when the screen was locked", "It is saved up to there. Recording 2026-12-24 09.05.07.mp4, 1:23.", true, ("Trim or GIF", () => { }), ("Show in folder", () => { }));
            foreach (var notice in app.Windows.OfType<Notice>().ToList()) Keep("notice-recording", notice);

            Notice.Show("Screenshot saved", "Screenshot 2026-12-24 09.05.07.png", ("Show in folder", () => { }));
            foreach (var notice in app.Windows.OfType<Notice>().ToList()) Keep("notice", notice);
            Notice.CloseAny();
        }

        Console.WriteLine($"Pictures are in {folder}");
        return 0;
    }

    private static Pixels Code(string drawing)
    {
        var rows = drawing.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var picture = Pixels.Blank((rows.Length + 8) * 5, (rows.Length + 8) * 5);
        picture.Fill(new ScreenRect(0, 0, picture.Width, picture.Height), new Rgb(255, 255, 255));
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows.Length; c++)
            {
                if (rows[r][c] == '#') picture.Fill(new ScreenRect((c + 4) * 5, (r + 4) * 5, (c + 5) * 5, (r + 5) * 5), Rgb.Black);
            }
        }

        return picture;
    }

    private static Window Off(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -9000;
        window.Top = -6000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        return window;
    }

    private static CaptureSession Begin(Capturer capturer, BitmapSource page, CaptureTool tool)
    {
        var session = new CaptureSession(Drawn.Invented(Away, 1.25, page), [], tool, CaptureAim.Area, Away.Left + 5, Away.Top + 5);
        capturer.Open(session, takeKeyboard: false);
        return session;
    }

    private static void Mark(CaptureSession session, MarkKind kind, int x, int y, int toX, int toY)
    {
        session.Drawing.Kind = kind;
        session.PointerDown(Away.Left + x, Away.Top + y, 8);
        session.PointerMoved(Away.Left + toX, Away.Top + toY);
        session.PointerUp(Away.Left + toX, Away.Top + toY);
    }

    private static void Save(FrameworkElement content, Brush background, string path)
    {
        const double Scale = 1.25;
        var size = new Size(content.ActualWidth, content.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(background, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None }, null, new Rect(size));
        }

        var target = new RenderTargetBitmap((int)(size.Width * Scale), (int)(size.Height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        target.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
