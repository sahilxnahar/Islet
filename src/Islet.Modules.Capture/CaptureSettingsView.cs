// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>The module's page. Saved the moment anything changes, like every other one.</summary>
internal sealed class CaptureSettingsView : UserControl
{
    private readonly CaptureOptions _options;
    private readonly TextBlock _folder = Look.Spoken(string.Empty);
    private readonly WrapPanel _recent = new() { Margin = new Thickness(0, Space.Sm, 0, 0) };
    private readonly TextBlock _said = Look.Spoken(string.Empty, "Muted", TypeScale.Caption);
    private readonly StackPanel _shortcuts = new();

    internal CaptureSettingsView(CaptureOptions options)
    {
        _options = options;

        var root = new StackPanel();
        root.Children.Add(ScreenshotCard());
        root.Children.Add(TextCard());
        root.Children.Add(ColourCard());
        root.Children.Add(QrCard());
        root.Children.Add(ShortcutCard());
        Content = root;

        // Both may have changed since the page was last looked at.
        Loaded += (_, _) =>
        {
            ShowRecent();
            ShowShortcuts();
        };
    }

    private Border ScreenshotCard()
    {
        var panel = Card("SCREENSHOTS");

        var choose = Look.Button("Choose a folder", () =>
        {
            if (Capturer.AskForFolder(Window.GetWindow(this)) is not { } folder) return;
            _options.Folder = folder;
            _options.Save();
            ShowFolder();
        }, "Choose the folder screenshots are saved in");
        choose.Margin = new Thickness(Space.Md, 0, 0, 0);
        DockPanel.SetDock(choose, Dock.Right);

        _folder.VerticalAlignment = VerticalAlignment.Center;
        var where = new DockPanel();
        where.Children.Add(choose);
        where.Children.Add(_folder);
        panel.Children.Add(where);
        ShowFolder();

        panel.Children.Add(Row("Save as", Choice(
            "Save screenshots as", [PictureFormat.Png, PictureFormat.Jpeg], _options.Format,
            f => f == PictureFormat.Png ? "PNG, exact" : "JPEG, smaller", f => _options.Format = f)));

        panel.Children.Add(Row("Wait before the picture is taken", Choice(
            "Wait before the picture is taken", CaptureOptions.Delays, _options.Delay,
            s => s == 0 ? "No wait" : string.Create(CultureInfo.CurrentCulture, $"{s} seconds"), s => _options.Delay = s)));

        panel.Children.Add(Hint(
            "Hide paints over a part of the picture before it is copied or saved, so what was there is " +
            "not in the file. It is a solid block because blurred text can sometimes be worked out again."));
        panel.Children.Add(Hint(
            "Some windows come out black: films, banking and password programs can ask " +
            "Windows not to let their contents be copied. Islet does not work around that."));

        return Bordered(panel);
    }

    private Border TextCard()
    {
        var panel = Card("TEXT FROM THE SCREEN");

        panel.Children.Add(Row("Language", LanguageBox()));

        var breaks = new CheckBox { Content = "Keep the line breaks", IsChecked = _options.KeepLineBreaks, Margin = new Thickness(0, Space.Md, 0, 0) };
        breaks.Checked += (_, _) => Set(() => _options.KeepLineBreaks = true);
        breaks.Unchecked += (_, _) => Set(() => _options.KeepLineBreaks = false);
        panel.Children.Add(breaks);

        panel.Children.Add(Hint(
            "Without this, a line that only ended because the column did is joined to the next one. The " +
            "text is copied and shown, so that what was misread can be corrected."));
        panel.Children.Add(Hint("The reading is done by Windows on this computer. Nothing is sent anywhere or kept."));
        panel.Children.Add(Hint(LanguageChoice.Missing));

        var settings = LanguageChoice.SettingsButton();
        settings.Margin = new Thickness(0, Space.Md, 0, 0);
        panel.Children.Add(settings);

        return Bordered(panel);
    }

    private ComboBox LanguageBox()
    {
        var box = LanguageChoice.Make(_options.Language, "Language of the text to read");
        box.SelectionChanged += (_, _) =>
        {
            if (LanguageChoice.Tag(box) is { } tag) Set(() => _options.Language = tag);
        };
        return box;
    }

    private Border ColourCard()
    {
        var panel = Card("COLOUR PICKER");

        panel.Children.Add(Row("Copy as", Choice(
            "Copy colours as", [ColourFormat.Hex, ColourFormat.Rgb, ColourFormat.Hsl], _options.ColourFormat,
            f => $"{f.ToString().ToUpperInvariant()}, {ColourText.Write(new Rgb(0x1E, 0x88, 0xE5), f)}",
            f =>
            {
                _options.ColourFormat = f;
                ShowRecent();
            })));

        panel.Children.Add(_recent);
        panel.Children.Add(_said);
        ShowRecent();
        return Bordered(panel);
    }

    private static Border QrCard()
    {
        var panel = Card("QR CODES");
        panel.Children.Add(Hint(
            "The whole text or address is shown and copied. Islet never opens it. Codes drawn on the " +
            "screen are read whichever way up they are. A very small one, or a photograph taken from the side, may not be."));
        return Bordered(panel);
    }

    private Border ShortcutCard()
    {
        var panel = Card("SHORTCUTS");
        panel.Children.Add(_shortcuts);
        panel.Children.Add(Hint(
            "None is set to begin with, because Windows, ShareX and PowerToys already use the usual ones. " +
            "Choose your own on the Shortcuts page, or start any of these from the command palette."));
        return Bordered(panel);
    }

    private void ShowFolder() => Look.Say(_folder, _options.Folder.Length == 0
        ? "Islet asks where to save the first time."
        : Directory.Exists(_options.Folder)
            ? $"Saved in {_options.Folder}"
            : $"{_options.Folder} is not there now. Islet will ask again.");

    private void ShowRecent()
    {
        _recent.Children.Clear();
        if (_options.RecentColours.Count == 0)
        {
            _recent.Children.Add(Hint("The last few colours you pick are kept here."));
            return;
        }

        foreach (var hex in _options.RecentColours)
        {
            if (!ColourText.TryReadHex(hex, out var colour)) continue;

            var text = ColourText.Write(colour, _options.ColourFormat);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Rectangle
            {
                Width = 16,
                Height = 16,
                Fill = new SolidColorBrush(colour.ToColor()),
                Stroke = Brushes.Gray,
                Margin = new Thickness(0, 0, Space.Sm, 0),
            });
            row.Children.Add(new TextBlock { Text = text });

            var button = new Button { Content = row, Padding = new Thickness(Space.Sm, 6, Space.Sm, 6), Margin = new Thickness(0, 0, Space.Sm, Space.Sm) };
            AutomationProperties.SetName(button, $"Copy {text}");
            button.Click += (_, _) =>
            {
                _said.Text = string.Empty;
                Look.Say(_said, ClipboardCopy.Put(text) ? $"Copied {text}" : "The clipboard is busy. Try again.");
            };
            _recent.Children.Add(button);
        }
    }

    /// <summary>The keys as they stand: somebody may have changed one, or another program may hold it.</summary>
    private void ShowShortcuts()
    {
        _shortcuts.Children.Clear();
        var bindings = ShortcutRegistry.Shared.Bindings;

        foreach (var action in CaptureModule.Actions)
        {
            var binding = bindings.FirstOrDefault(b => b.Action.Id == action.Id);
            var key = binding is null || binding.Current.IsEmpty ? "no shortcut"
                : binding.IsLive ? binding.Current.ToString()
                : $"{binding.Current}, which did not take: {binding.Message}";
            var line = Look.Text($"{action.Name}: {key}");
            line.Margin = new Thickness(0, 0, 0, Space.Xs);
            _shortcuts.Children.Add(line);
        }
    }

    // ---- pieces ----

    private void Set(Action change)
    {
        change();
        _options.Save();
    }

    private ComboBox Choice<T>(string spoken, IReadOnlyList<T> choices, T selected, Func<T, string> describe, Action<T> apply)
    {
        var box = new ComboBox();
        AutomationProperties.SetName(box, spoken);

        foreach (var choice in choices)
        {
            var item = new ComboBoxItem { Content = describe(choice), Tag = choice };
            box.Items.Add(item);
            if (EqualityComparer<T>.Default.Equals(choice, selected)) box.SelectedItem = item;
        }

        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: T value }) Set(() => apply(value));
        };
        return box;
    }

    private static DockPanel Row(string label, ComboBox box)
    {
        box.Width = 220;
        DockPanel.SetDock(box, Dock.Right);
        var row = new DockPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static StackPanel Card(string heading)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, Style = Look.Find("Heading") });
        return panel;
    }

    private static Border Bordered(StackPanel panel) => new() { Style = Look.Find("Card"), Child = panel };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Look.Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, Space.Sm, 0, 0),
    };
}
