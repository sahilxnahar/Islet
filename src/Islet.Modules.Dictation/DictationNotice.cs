// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Dictation;

/// <summary>
/// The small window in the corner that is there whenever the microphone is open, and never
/// takes the keyboard. It is also where text goes that could not be typed.
/// </summary>
internal sealed class DictationNotice : CornerNotice
{
    private const double Wide = 340;
    private const double BarWidth = Wide - (2 * Space.Lg) - 2;

    private readonly StackPanel _panel;
    private readonly Dictation _dictation;
    private TextBlock? _time;
    private TextBlock? _listening;
    private FrameworkElement? _level;

    internal DictationNotice(Dictation dictation)
        : this(dictation, new StackPanel())
    {
    }

    private DictationNotice(Dictation dictation, StackPanel panel)
        : base("Islet: dictation", panel, Wide)
    {
        (_dictation, _panel) = (dictation, panel);
        Refresh();
    }

    /// <summary>Draws the stage it is in.</summary>
    internal void Refresh()
    {
        _panel.Children.Clear();
        (_time, _level, _listening) = (null, null, null);

        switch (_dictation.Stage)
        {
            case Stage.Listening: Listening(); break;
            case Stage.Working:
                Heading("Turning it into text", "Escape cancels.");
                Row(Look.Button("Cancel", "Cancel dictation", _dictation.Cancel));
                break;
            case Stage.Kept: Kept(); break;
            case Stage.Trouble:
                Heading("Nothing was typed", _dictation.Message, "Warn");
                Row(Look.Button("Close", "Close this notice", _dictation.Dismiss));
                break;
        }
    }

    /// <summary>The things that change while somebody speaks.</summary>
    internal void Tick()
    {
        if (_time is not null) _time.Text = Clock(_dictation.Elapsed);
        if (_listening is not null && _dictation.Hears)
        {
            Look.Say(_listening, "Listening");
            AutomationProperties.SetName(_listening, "Listening. The microphone is on.");
            _listening = null;
        }

        if (_level is not null) _level.Width = BarWidth * _dictation.Level;
    }

    internal static string Clock(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private void Listening()
    {
        var line = new DockPanel { LastChildFill = true };
        _time = Look.Text(Clock(TimeSpan.Zero), "Muted", TypeScale.Subtitle);
        DockPanel.SetDock(_time, Dock.Right);
        line.Children.Add(_time);

        // "Listening" is not said until it is true.
        _listening = Look.Text("Opening the microphone", size: TypeScale.Subtitle);
        line.Children.Add(_listening);
        _panel.Children.Add(line);

        var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, Space.Md, 0, 0) };
        track.SetResourceReference(Border.BackgroundProperty, "Sunken");
        var fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        fill.SetResourceReference(Border.BackgroundProperty, "Accent");
        track.Child = _level = fill;
        _panel.Children.Add(track);

        Hint("Let go of the shortcut to finish, or press it again if you did not hold it. Escape cancels.");
        Row(Look.Button("Done", "Finish, and type what I said", _dictation.Finish, primary: true), Look.Button("Cancel", "Cancel dictation", _dictation.Cancel));
    }

    private void Kept()
    {
        Heading("Your text was not typed", _dictation.Message);
        var text = new TextBox
        {
            Text = _dictation.Text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(Space.Sm),
            Margin = new Thickness(0, Space.Md, 0, 0),
            BorderThickness = new Thickness(0),
            FontSize = TypeScale.Body,
        };
        text.SetResourceReference(BackgroundProperty, "Sunken");
        text.SetResourceReference(ForegroundProperty, "Ink");
        AutomationProperties.SetName(text, "What you said");
        _panel.Children.Add(text);

        var said = Look.Hint("It is only here, and is forgotten after ten minutes.");
        _panel.Children.Add(said);
        Row(
            Look.Button("Copy", "Copy what I said", () => Look.Say(said, _dictation.CopyLast()
                ? "Copied. Clipboard history is asked not to keep it."
                : "Another program is using the clipboard. Try again."), primary: true),
            Look.Button("Close", "Close this notice", _dictation.Dismiss));
    }

    private void Heading(string title, string under, string ink = "Muted")
    {
        var heading = Look.Text(title, size: TypeScale.Subtitle);
        AutomationProperties.SetName(heading, $"{title}. {under}");
        _panel.Children.Add(heading);
        var more = Look.Text(under, ink);
        more.Margin = new Thickness(0, Space.Xs, 0, 0);
        _panel.Children.Add(more);
        Dispatcher.BeginInvoke(() => Look.Announce(heading, AutomationLiveSetting.Assertive));
    }

    private void Hint(string text) => _panel.Children.Add(Look.Hint(text));

    private void Row(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };
        foreach (var button in buttons) row.Children.Add(button);
        _panel.Children.Add(row);
    }
}
