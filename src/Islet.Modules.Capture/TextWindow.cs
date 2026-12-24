// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>
/// The text that was recognised. It is on the clipboard already; this is for putting right
/// what was misread, and for trying another language on the same picture.
/// </summary>
internal sealed class TextWindow : Window
{
    private readonly Pixels _picture;
    private readonly CaptureOptions _options;
    private readonly string? _warning;
    private readonly TextBox _text;
    private readonly TextBlock _status;
    private readonly Button _copy;
    private Reading? _reading;
    private int _attempt;

    internal TextWindow(Pixels picture, CaptureOptions options, string? warning = null)
    {
        _picture = picture;
        _options = options;
        _warning = warning;

        Title = "Text from the screen";
        Width = 560;
        Height = 420;
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Look.Dress(this);
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);

        _status = Look.Spoken("Reading…", "Muted");

        _text = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(Space.Sm),
            Margin = new Thickness(0, Space.Md, 0, Space.Md),
            FontSize = TypeScale.Body,
        };
        _text.SetResourceReference(BackgroundProperty, "Sunken");
        _text.SetResourceReference(ForegroundProperty, "Ink");
        _text.SetResourceReference(BorderBrushProperty, "Line");
        _text.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Ink");
        AutomationProperties.SetName(_text, "The text that was read. Correct it here.");

        var languages = LanguageChoice.Make(options.Language, "Language of the text");
        languages.SelectionChanged += async (_, _) =>
        {
            if (LanguageChoice.Tag(languages) is not { } tag || tag == _options.Language) return;
            _options.Language = tag;
            _options.Save();
            await ReadAsync().ConfigureAwait(true);
        };

        var breaks = new CheckBox { Content = "Keep the line breaks", IsChecked = options.KeepLineBreaks, VerticalAlignment = VerticalAlignment.Center };
        breaks.Checked += (_, _) => KeepBreaks(true);
        breaks.Unchecked += (_, _) => KeepBreaks(false);

        _copy = Look.Button("Copy", CopyAgain, "Copy the text as it is now", primary: true);
        _copy.IsEnabled = false;

        var bottom = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(_copy, Dock.Right);
        bottom.Children.Add(_copy);
        languages.MinWidth = 180;
        languages.Margin = new Thickness(0, 0, Space.Md, 0);
        bottom.Children.Add(languages);
        bottom.Children.Add(breaks);

        var help = Look.Text(LanguageChoice.Missing, "Muted", TypeScale.Caption);
        help.Margin = new Thickness(0, Space.Md, 0, 0);
        var settings = LanguageChoice.SettingsButton();
        settings.Margin = new Thickness(0, Space.Sm, 0, 0);

        var root = new DockPanel { Margin = new Thickness(Space.Lg) };
        foreach (var (part, side) in ((UIElement, Dock)[])[(_status, Dock.Top), (settings, Dock.Bottom), (help, Dock.Bottom), (bottom, Dock.Bottom)])
        {
            DockPanel.SetDock(part, side);
            root.Children.Add(part);
        }

        root.Children.Add(_text);
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || languages.IsDropDownOpen) return;
            e.Handled = true;
            Close();
        };

        Loaded += async (_, _) =>
        {
            _text.Focus();
            await ReadAsync().ConfigureAwait(true);
        };
        Closed += (_, _) => Tidy.Soon();
    }

    internal string Text => _text.Text;

    internal string Status => _status.Text;

    private async Task ReadAsync()
    {
        var attempt = ++_attempt;
        Look.Say(_status, "Reading…");

        Reading? reading;
        try
        {
            reading = await TextReader.ReadAsync(_picture, _options.Language).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException or IOException)
        {
            Log.Write($"capture: the text could not be read ({ex.GetType().Name})");
            Look.Say(_status, "Windows could not read this picture. Try a smaller area.");
            return;
        }

        Tidy.Soon();

        // Another language may have been chosen in the meantime, or the window closed.
        if (attempt != _attempt || !IsLoaded) return;

        _reading = reading;

        if (reading is null)
        {
            Look.Say(_status, "Windows has no text recognition for this language on this computer.");
            return;
        }

        Fill(reading.Lines.Count == 0 ? _warning ?? "No text was found. If there is some, try its language below." : "Copied. Correct anything that was misread, then copy again.");
    }

    private void KeepBreaks(bool keep)
    {
        _options.KeepLineBreaks = keep;
        _options.Save();
        if (_reading is { Lines.Count: > 0 }) Fill("Copied.");
    }

    private void Fill(string status)
    {
        var text = _reading!.ToText(_options.KeepLineBreaks);

        // As if typed over, so that Ctrl+Z brings corrections back.
        _text.SelectAll();
        _text.SelectedText = text;
        _text.Select(0, 0);
        _copy.IsEnabled = text.Length > 0;

        if (text.Length > 0 && !ClipboardCopy.Put(text)) status = "The clipboard is busy. Use Copy to try again.";
        Look.Say(_status, status);
    }

    private void CopyAgain()
    {
        if (_text.Text.Length == 0) return;

        // Said even when the words are the same as last time.
        _status.Text = string.Empty;
        Look.Say(_status, ClipboardCopy.Put(_text.Text) ? "Copied as it is now." : "The clipboard is busy. Try again.");
    }
}

/// <summary>The list of languages, as it is on the settings page and beside the text.</summary>
internal static class LanguageChoice
{
    internal const string Missing =
        "A language that is not in the list has to be added to Windows: Settings, Time and language, " +
        "Language and region, Add a language. Leave its optional features ticked, wait for the download, " +
        "and open this again. Windows does not have recognition for every language. It has none for Hindi, " +
        "Marathi or Nepali.";

    internal static ComboBox Make(string current, string spoken)
    {
        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, spoken);
        Add(new ReadingLanguage(string.Empty, "Same as Windows"));

        var installed = TextReader.Installed();
        foreach (var language in installed) Add(language);

        // Kept in the list, so that looking at the page does not change the setting.
        if (box.SelectedItem is null)
            Add(new ReadingLanguage(current, (TextReader.Describe(current)?.Name ?? current) + " (not installed)"));

        return box;

        void Add(ReadingLanguage language)
        {
            var item = new ComboBoxItem { Content = language.Name, Tag = language.Tag };
            box.Items.Add(item);
            if (string.Equals(language.Tag, current, StringComparison.OrdinalIgnoreCase)) box.SelectedItem = item;
        }
    }

    internal static string? Tag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    internal static Button SettingsButton()
    {
        var button = Look.Button("Open Windows language settings", () =>
        {
            try
            {
                using var _ = Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
            {
                Log.Write($"capture: Windows settings would not open ({ex.GetType().Name})");
            }
        });
        button.HorizontalAlignment = HorizontalAlignment.Left;
        return button;
    }
}
