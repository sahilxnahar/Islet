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
    private readonly CornerPlace _place;

    private Notice(ScreenInfo? screen, string text, string? detail, bool stay, (string Label, Action Run)[] actions)
        : base(screen)
    {
        Title = "Islet: " + text;
        _place = new CornerPlace(() => MoveTo(_place!.Spot));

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

        if (stay) actions = [.. actions, ("Close", static () => { })];
        foreach (var (label, run) in actions)
        {
            var button = Look.Button(label, () =>
            {
                Close();
                run();
            });
            button.Margin = new Thickness(row.Children.Count == 1 ? Space.Lg : Space.Sm, 0, 0, 0);
            row.Children.Add(button);
        }

        Content = Look.Panel(row);

        // Longer when there is more to read or something to press.
        _life = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(detail is null && actions.Length == 0 ? 3 : 7) };
        _life.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _life.Stop();
        MouseLeave += (_, _) => Count();

        Loaded += (_, _) => Count();
        Closed += (_, _) =>
        {
            _life.Stop();
            _place.Leave();
            if (_current == this) _current = null;
        };

        void Count()
        {
            if (!stay) _life.Start();
        }
    }

    internal static void Show(string text, string? detail = null, params (string Label, Action Run)[] actions) =>
        Show(text, detail, stay: false, actions);

    /// <param name="stay">Until it is closed, for something that happened while nobody may have been there.</param>
    internal static void Show(string text, string? detail, bool stay, params (string Label, Action Run)[] actions)
    {
        CloseAny();
        _current = new Notice(Screens.FromCursor(), text, detail, stay, actions);
        _current.Show();
    }

    internal static void CloseAny() => _current?.Close();

    /// <summary>Above a reminder or a limit notice that is already in the corner, never over it.</summary>
    protected override (int X, int Y) Spot(ScreenRect work, int width, int height, int margin) =>
        _place.Take(work, width, height, margin);
}
