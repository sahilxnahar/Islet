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
/// The seconds before a delayed screenshot or a recording, at the top of the screen, so that
/// a menu can be opened in the meantime. A click on it calls the whole thing off.
/// </summary>
internal sealed class Countdown : QuietWindow
{
    private readonly DispatcherTimer _tick;
    private readonly TextBlock _text;
    private readonly string _what;
    private int _left;

    /// <param name="done">Called once, with the window already gone. Not called if it is closed early.</param>
    internal Countdown(ScreenInfo? screen, int seconds, Action done, string what = "Screenshot")
        : base(screen)
    {
        Title = $"Islet: {what.ToLowerInvariant()} countdown";
        _what = what;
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

            IsOver = true;
            Close();
            done();
        };
    }

    /// <summary>It ran to its end, and was not closed before.</summary>
    internal bool IsOver { get; private set; }

    private string Words() => string.Create(CultureInfo.CurrentCulture, $"{_what} in {_left}");

    protected override (int X, int Y) Spot(ScreenRect work, int width, int height, int margin) =>
        (work.Left + ((work.Width - width) / 2), work.Top + margin);
}
