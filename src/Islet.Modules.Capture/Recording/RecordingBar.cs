// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Islet.Core;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// There for as long as something is being recorded: how long it has been, what sound is in
/// it, and how to stop. It is left out of the recording, and can be dragged out of the way.
///
/// It never takes the keyboard, because the program being recorded has it. Somebody without
/// a mouse has the shortcut and the command palette, which do the same.
/// </summary>
internal sealed class RecordingBar : QuietWindow
{
    private readonly ScreenRect _area;
    private readonly TextBlock _state;
    private readonly TextBlock _time;
    private readonly TextBlock _sound;
    private readonly Ellipse _dot = new() { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _pause;
    private readonly Button _stop;
    private bool _moved;

    internal RecordingBar(ScreenInfo? screen, ScreenRect area, Action pause, Action stop)
        : base(screen)
    {
        _area = area;
        Title = "Islet: screen recording";
        LeftOut.Of(this);

        _dot.SetResourceReference(Shape.StrokeProperty, "Ink");
        _state = Look.Spoken("Getting ready", "Ink");

        // Not spoken as it changes: that would be a voice counting seconds over the recording.
        _time = Look.Text("0:00", "Ink");
        _time.MinWidth = 44;
        _time.TextAlignment = TextAlignment.Right;
        System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
        _sound = Look.Spoken(string.Empty, "Muted", TypeScale.Caption);
        _sound.MaxWidth = 280;
        _sound.Visibility = Visibility.Collapsed;

        _pause = Look.Button("Pause", pause, "Pause the recording");
        _stop = Look.Button("Stop", stop, "Stop recording and save", primary: true);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in (FrameworkElement[])[_dot, _state, _time, _pause, _stop])
        {
            part.VerticalAlignment = VerticalAlignment.Center;
            if (part != _dot) part.Margin = new Thickness(Space.Sm, 0, 0, 0);
            row.Children.Add(part);
        }

        var stack = new StackPanel();
        stack.Children.Add(row);
        stack.Children.Add(_sound);

        var panel = Look.Panel(stack);
        panel.Padding = new Thickness(Space.Md, Space.Sm, Space.Sm, Space.Sm);
        panel.Cursor = Cursors.SizeAll;
        _pause.Cursor = _stop.Cursor = Cursors.Arrow;
        panel.MouseLeftButtonDown += (_, _) =>
        {
            _moved = true;
            DragMove();
        };
        Content = panel;
        Show(RecorderState.Opening, paused: false, TimeSpan.Zero);
    }

    internal string State => _state.Text;

    internal string Time => _time.Text;

    internal void Show(RecorderState state, bool paused, TimeSpan length)
    {
        Look.Say(_state, state switch
        {
            RecorderState.Opening or RecorderState.Ready => "Getting ready",
            RecorderState.Recording => paused ? "Paused" : "Recording",
            _ => "Saving",
        });

        _time.Text = Clock(length);
        AutomationProperties.SetName(_time, "Recorded so far: " + Clock(length));

        _dot.Fill = state == RecorderState.Recording && !paused ? new SolidColorBrush(Color.FromRgb(0xE5, 0x1C, 0x23)) : Brushes.Transparent;
        _pause.IsEnabled = state == RecorderState.Recording;
        _pause.Content = paused ? "Resume" : "Pause";
        AutomationProperties.SetName(_pause, paused ? "Go on recording" : "Pause the recording");
        _stop.IsEnabled = state < RecorderState.Saving;
    }

    /// <summary>What can be heard in it. The microphone above all: that has to be plain.</summary>
    internal void SaySound(string text)
    {
        Look.Say(_sound, text);
        _sound.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static string Clock(TimeSpan length) => length.ToString(length.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    protected override (int X, int Y) Spot(ScreenRect work, int width, int height, int margin)
    {
        // Where it was put. It only changes size when the words in it do.
        if (_moved && NativeMethods.GetWindowRect(new WindowInteropHelper(this).Handle, out var now)) return (now.Left, now.Top);
        return SelectionMath.Beside(_area.Within(work), work, width, height, Math.Max(4, margin / 2));
    }
}
