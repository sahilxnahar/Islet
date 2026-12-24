// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>
/// The seconds before a delayed screenshot, at the top of the screen, so that a menu can be
/// opened in the meantime. A click on it calls the screenshot off.
/// </summary>
internal sealed class Countdown : QuietWindow
{
    private readonly DispatcherTimer _tick;
    private readonly TextBlock _text;
    private int _left;

    /// <param name="done">Called once, with the window already gone. Not called if it is closed early.</param>
    internal Countdown(ScreenInfo? screen, int seconds, Action done)
        : base(screen)
    {
        Title = "Islet: screenshot countdown";
        _left = seconds;
        _text = Look.Spoken(Words(), "Ink", TypeScale.Subtitle);

        var stack = new StackPanel();
        stack.Children.Add(_text);
        stack.Children.Add(Look.Text("Click here, or press the shortcut again, to cancel", "Muted", TypeScale.Caption));
        Content = Look.Panel(stack);
        Cursor = Cursors.Hand;

        MouseLeftButtonUp += (_, _) => Close();
        Loaded += (_, _) => _tick!.Start();
        Closed += (_, _) => _tick!.Stop();

        _tick = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) =>
        {
            if (--_left > 0)
            {
                Look.Say(_text, Words());
                return;
            }

            Close();
            done();
        };
    }

    private string Words() => string.Create(CultureInfo.CurrentCulture, $"Screenshot in {_left}");

    protected override (int X, int Y) Spot(ScreenRect work, int width, int height, int margin) =>
        (work.Left + ((work.Width - width) / 2), work.Top + margin);
}
