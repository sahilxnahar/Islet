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
using Islet.Modules.Capture.Recording;

namespace Islet.Modules.Capture;

/// <summary>The module's page. Saved the moment anything changes, like every other one.</summary>
internal sealed class CaptureSettingsView : UserControl
{
    private readonly CaptureOptions _options;
    private readonly WrapPanel _recent = new() { Margin = new Thickness(0, Space.Sm, 0, 0) };
    private readonly TextBlock _said = Look.Spoken(string.Empty, "Muted", TypeScale.Caption);
    private readonly StackPanel _shortcuts = new();

    internal CaptureSettingsView(CaptureOptions options)
    {
        _options = options;

        var root = new StackPanel();
        root.Children.Add(ScreenshotCard());
        root.Children.Add(RecordingCard());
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

        panel.Children.Add(FolderRow("screenshots", () => _options.Folder, f => _options.Folder = f));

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

    private Border RecordingCard()
    {
        var panel = Card("SCREEN RECORDING");

        panel.Children.Add(FolderRow("screen recordings", () => _options.RecordingFolder, f => _options.RecordingFolder = f));

        panel.Children.Add(Switch("Record what the computer is playing", _options.RecordingSound, on => _options.RecordingSound = on));
        panel.Children.Add(Switch("Record the microphone", _options.RecordingMicrophone, on => _options.RecordingMicrophone = on));
        panel.Children.Add(Hint(
            "The microphone is opened when a recording begins and closed when it ends. The bar says so for as long as it is on."));

        panel.Children.Add(Switch("Show the pointer", _options.RecordingPointer, on => _options.RecordingPointer = on));
        panel.Children.Add(Switch("Count down three seconds first", _options.RecordingCountdown, on => _options.RecordingCountdown = on));

        panel.Children.Add(Row("Pictures a second", Choice(
            "Pictures a second in a recording", CaptureOptions.Rates, _options.RecordingRate,
            r => r == 30 ? "30, for most things" : "60, for fast movement", r => _options.RecordingRate = r)));
        panel.Children.Add(Row("Quality", Choice(
            "Quality of a recording", [RecordingQuality.Small, RecordingQuality.Balanced, RecordingQuality.High], _options.RecordingQuality,
            q => q switch
            {
                RecordingQuality.Small => "Small file",
                RecordingQuality.High => "High, twice the size",
                _ => "Balanced",
            },
            q => _options.RecordingQuality = q)));

        panel.Children.Add(Hint(
            "A small bar shows the time while something is recorded, and is not in the recording itself. Windows draws a " +
            "border of its own round what is being recorded. The same shortcut that began a recording ends it."));
        panel.Children.Add(Hint(
            "A recording also ends, and is kept, when the screen is locked, the computer sleeps, the window is closed or " +
            "the disk is nearly full. If Islet itself is cut off, the recording is put right when it next starts."));

        var trim = Look.Button("Trim a recording or make a GIF", () => EditWindow.Choose(_options.RecordingFolder));
        trim.HorizontalAlignment = HorizontalAlignment.Left;
        trim.Margin = new Thickness(0, Space.Md, 0, 0);
        panel.Children.Add(trim);
        return Bordered(panel);
    }

    private Border TextCard()
    {
        var panel = Card("TEXT FROM THE SCREEN");

        panel.Children.Add(Row("Language", LanguageBox()));

        panel.Children.Add(Switch("Keep the line breaks", _options.KeepLineBreaks, on => _options.KeepLineBreaks = on));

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

    private DockPanel FolderRow(string what, Func<string> read, Action<string> write)
    {
        var where = Look.Spoken(string.Empty);
        where.VerticalAlignment = VerticalAlignment.Center;

        var choose = Look.Button("Choose a folder", () =>
        {
            if (Capturer.AskForFolder(Window.GetWindow(this), $"Where {what} are saved") is not { } folder) return;
            Set(() => write(folder));
            Show();
        }, $"Choose the folder {what} are saved in");
        choose.Margin = new Thickness(Space.Md, 0, 0, 0);
        DockPanel.SetDock(choose, Dock.Right);

        var row = new DockPanel();
        row.Children.Add(choose);
        row.Children.Add(where);
        Show();
        return row;

        void Show() => Look.Say(where, read().Length == 0
            ? "Islet asks where to save the first time."
            : Directory.Exists(read())
                ? $"Saved in {read()}"
                : $"{read()} is not there now. Islet will ask again.");
    }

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

        foreach (var (id, name) in CaptureModule.Actions.Select(a => (a.Id, a.Name)).Concat(CaptureModule.RecordingActions.Select(a => (a.Id, a.Name))))
        {
            var binding = bindings.FirstOrDefault(b => b.Action.Id == id);
            var key = binding is null || binding.Current.IsEmpty ? "no shortcut"
                : binding.IsLive ? binding.Current.ToString()
                : $"{binding.Current}, which did not take: {binding.Message}";
            var line = Look.Text($"{name}: {key}");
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

    private CheckBox Switch(string label, bool on, Action<bool> apply)
    {
        var box = new CheckBox { Content = label, IsChecked = on, Margin = new Thickness(0, Space.Md, 0, 0) };
        box.Checked += (_, _) => Set(() => apply(true));
        box.Unchecked += (_, _) => Set(() => apply(false));
        return box;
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
