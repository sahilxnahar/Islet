// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>What just happened, in the bottom corner for a few seconds. One at a time.</summary>
internal sealed class Notice : QuietWindow
{
    private static Notice? _current;

    private readonly DispatcherTimer _life;

    private Notice(ScreenInfo? screen, string text, string? detail, (string Label, Action Run)? action)
        : base(screen)
    {
        Title = "Islet: " + text;

        var words = new StackPanel { MaxWidth = 360, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Look.Spoken(text, "Ink"));
        if (detail is not null)
        {
            var more = Look.Spoken(detail, "Muted", TypeScale.Caption);
            more.Margin = new Thickness(0, Space.Xs, 0, 0);
            words.Children.Add(more);
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(words);

        if (action is { } offered)
        {
            var button = Look.Button(offered.Label, () =>
            {
                Close();
                offered.Run();
            });
            button.Margin = new Thickness(Space.Lg, 0, 0, 0);
            row.Children.Add(button);
        }

        Content = Look.Panel(row);

        // Longer when there is more to read or something to press.
        _life = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(detail is null && action is null ? 3 : 7) };
        _life.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _life.Stop();
        MouseLeave += (_, _) => _life.Start();

        Loaded += (_, _) => _life.Start();
        Closed += (_, _) =>
        {
            _life.Stop();
            if (_current == this) _current = null;
        };
    }

    internal static void Show(string text, string? detail = null, (string Label, Action Run)? action = null)
    {
        CloseAny();
        _current = new Notice(Screens.FromCursor(), text, detail, action);
        _current.Show();
    }

    internal static void CloseAny() => _current?.Close();

    protected override (int X, int Y) Spot(ScreenRect work, int width, int height, int margin) =>
        (work.Right - width - margin, work.Bottom - height - margin);
}
