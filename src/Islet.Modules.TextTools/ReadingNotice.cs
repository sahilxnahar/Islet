// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.TextTools;

/// <summary>The small control in the corner while something is read aloud. It never takes the keyboard.</summary>
internal sealed class ReadingNotice : CornerNotice
{
    private readonly StackPanel _panel;
    private readonly Reader _reader;
    private readonly TextToolsModule _module;

    internal ReadingNotice(TextToolsModule module, Reader reader)
        : this(module, reader, new StackPanel())
    {
    }

    private ReadingNotice(TextToolsModule module, Reader reader, StackPanel panel)
        : base(Tr("Islet: reading aloud"), panel, 360)
    {
        (_module, _reader, _panel) = (module, reader, panel);
        Refresh();
    }

    internal void Refresh()
    {
        _panel.Children.Clear();
        if (_reader.State == Reading.Trouble) Trouble();
        else if (_reader.State != Reading.Nothing) Now();
    }

    private void Now()
    {
        var paused = _reader.State == Reading.Paused;
        var line = new DockPanel { LastChildFill = true };
        var (number, all) = (_reader.At + 1, _reader.Count);
        var where = Look.Text(Tr($"{number} of {all}"), "Muted", TypeScale.Caption);
        where.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(where, Tr($"Sentence {number} of {all}"));
        DockPanel.SetDock(where, Dock.Right);
        line.Children.Add(where);
        line.Children.Add(Look.Text(paused ? Tr("Paused") : Tr("Reading aloud"), size: TypeScale.Subtitle));
        _panel.Children.Add(line);

        // Always as tall as three lines, so that the buttons stay where the mouse is.
        var sentence = Look.Text(_reader.Sentence);
        sentence.TextTrimming = TextTrimming.CharacterEllipsis;
        sentence.Height = 60;
        sentence.Margin = new Thickness(0, Space.Sm, 0, 0);
        _panel.Children.Add(sentence);

        // Not translated: these are the names of colours in the theme.
        var voice = Look.Text(_reader.Message.Length > 0 ? _reader.Message : _reader.VoiceName, _reader.Message.Length > 0 ? "Warn" : "Muted", TypeScale.Caption);
        voice.Margin = new Thickness(0, Space.Xs, 0, 0);
        _panel.Children.Add(voice);

        var row = Row();
        row.Children.Add(Look.Button(paused ? Tr("Resume") : Tr("Pause"), paused ? Tr("Go on reading") : Tr("Pause the reading"), _reader.Toggle, primary: true));
        row.Children.Add(Look.Button(Tr("Stop"), Tr("Stop reading"), _reader.Stop));
        row.Children.Add(Sign("\uE892", Tr("Sentence before"), () => _reader.Step(-1), _reader.At > 0));
        row.Children.Add(Sign("\uE893", Tr("Next sentence"), () => _reader.Step(1), _reader.At + 1 < _reader.Count));
        row.Children.Add(Speed());
        _panel.Children.Add(row);
    }

    /// <summary>One button that goes round. A list would open a window that takes the keyboard.</summary>
    private Button Speed()
    {
        var speed = _module.Options.Speed;
        var button = Look.Button(SpeedName(speed), Tr($"Speed: {SpeedName(speed)}. Press for the next one."), () =>
        {
            var speeds = TextToolsOptions.Speeds;
            _module.SetSpeed(speeds[(Array.IndexOf(speeds, speed) + 1) % speeds.Length]);
        });
        button.Margin = new Thickness(0);
        return button;
    }

    internal static string SpeedName(double speed) => speed.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "×";

    private void Trouble()
    {
        var title = Look.Text(_reader.Message, "Warn");
        _panel.Children.Add(title);
        if (_reader.NeedsVoice)
        {
            _panel.Children.Add(Look.Hint(Tr("Voices are added in Windows, under Settings > Time & language > Speech > Manage voices. They are free. Islet does not download them for you.")));
        }

        var row = Row();
        if (_reader.NeedsVoice)
        {
            row.Children.Add(Look.Button(Tr("Open Windows' settings"), Tr("Open the Speech page of Windows' settings"), () =>
            {
                _module.OpenSpeechSettings();
                _reader.Stop();
            }, primary: true));
        }

        row.Children.Add(Look.Button(Tr("Close"), Tr("Close this notice"), _reader.Stop));
        _panel.Children.Add(row);
        Dispatcher.BeginInvoke(() => Look.Announce(title, AutomationLiveSetting.Assertive));
    }

    /// <summary>A glyph as the inside of a button. The app's buttons choose the letters for plain text themselves.</summary>
    internal static TextBlock Picture(string glyph, double size, string ink = "Ink")
    {
        var picture = Look.Text(glyph, ink, size);
        picture.FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        picture.VerticalAlignment = VerticalAlignment.Center;
        return picture;
    }

    private static StackPanel Row() => new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };

    private static Button Sign(string glyph, string spoken, Action click, bool can)
    {
        var button = Look.Button("", spoken, click);
        button.Content = Picture(glyph, TypeScale.Body);
        button.IsEnabled = can;
        return button;
    }
}
