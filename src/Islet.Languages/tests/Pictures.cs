// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Languages.Tests;

/// <summary>
/// <c>pictures &lt;folder&gt;</c>: the language setting, in the app's own theme, in every
/// language there is. Drawn off the screen.
/// </summary>
internal static class Pictures
{
    internal static int Draw(string into)
    {
        Directory.CreateDirectory(into);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        // Up out of bin\<configuration>\<framework>\ to src, then across.
        var theme = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\..\Islet.App"));

        foreach (var file in (string[])["Theme.Dark.xaml", "Theme.xaml"])
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(Path.Combine(theme, file)) });

        foreach (var language in (string[])["en", "hi", PretendLanguage.Code])
        {
            LanguageChoice.Use("en");
            LanguageChoice.Chosen = language == "en" ? "hi" : language;
            LanguageChoice.Use(language);

            var card = new Border
            {
                Style = (Style)app.FindResource("Card"),
                Width = 520,
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = Tr("Language"), Style = (Style)app.FindResource("Heading") },
                        new LanguagePicker(static () => { }),
                    },
                },
            };

            card.Measure(new Size(520, double.PositiveInfinity));
            card.Arrange(new Rect(card.DesiredSize));
            card.UpdateLayout();

            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(card.ActualWidth * 1.5), (int)Math.Ceiling(card.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(card);

            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
            using var stream = File.Create(Path.Combine(into, $"setting-{language}.png"));
            png.Save(stream);
            Console.WriteLine($"setting-{language}.png");
        }

        return 0;
    }
}
