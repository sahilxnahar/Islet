// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.MenuBar;

/// <summary>
/// Draws the row of readouts, and — more to the point — redraws it cheaply.
///
/// The bar re-reads the machine as often as once a second, and the readouts on it
/// change shape rarely: a sensor appears when the helper starts, a readout is
/// ticked on in settings, and otherwise the same six things print a different
/// number. So the visuals are rebuilt only when the list of readouts actually
/// changes, and every other tick is a handful of string and brush assignments on
/// controls that already exist. Tearing down and re-creating a StackPanel of
/// TextBlocks sixty times a minute is most of what makes a status bar expensive,
/// and none of it is necessary.
/// </summary>
internal sealed class ReadoutStrip(StackPanel host, FrameworkElement resources)
{
    private sealed class Row
    {
        public required ReadoutKind Kind { get; init; }
        public required StackPanel Panel { get; init; }
        public required TextBlock Label { get; init; }
        public required TextBlock Value { get; init; }
        public required Border Track { get; init; }
        public required Border Fill { get; init; }
    }

    private readonly StackPanel _host = host;
    private readonly FrameworkElement _resources = resources;
    private readonly List<Row> _rows = [];

    private const double BarHeight = 6;

    internal void Update(IReadOnlyList<ReadoutItem> items, MenuBarOptions options)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(options);

        if (!SameShape(items)) Rebuild(items);

        var normal = Brush("GlassInkSoft", Brushes.Gainsboro);
        var medium = Brush("Warn", Brushes.Orange);
        var high = Brush("Bad", Brushes.IndianRed);
        var faint = Brush("GlassFaint", Brushes.Gray);
        var track = Brush("GlassTrack", Brushes.DimGray);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var row = _rows[i];

            var ink = item.Band switch
            {
                Band.High => high,
                Band.Medium => medium,
                _ => normal,
            };

            // The clock is the one thing on the bar people look at without
            // meaning to, so it keeps the brighter ink and the heavier weight.
            var isClock = item.Kind == ReadoutKind.Clock;

            row.Panel.Margin = new Thickness(0, 0, i == items.Count - 1 ? 0 : options.Spacing, 0);
            row.Panel.ToolTip = item.Tooltip.Length > 0 ? item.Tooltip : null;

            row.Label.Text = item.Label;
            row.Label.Visibility = item.Label.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            row.Label.Foreground = faint;

            row.Value.Text = item.Text;
            row.Value.Visibility = item.ShowValue ? Visibility.Visible : Visibility.Collapsed;
            row.Value.Foreground = isClock ? Brush("GlassInk", Brushes.White) : ink;
            row.Value.FontWeight = isClock ? FontWeights.SemiBold : FontWeights.Normal;
            row.Value.Margin = new Thickness(0, 0, item.ShowBar && item.ShowValue ? 6 : 0, 0);

            row.Track.Visibility = item.ShowBar ? Visibility.Visible : Visibility.Collapsed;

            if (item.ShowBar)
            {
                row.Track.Width = options.BarWidth;
                row.Track.Background = track;
                row.Fill.Background = ink;
                // A genuine zero draws an empty track, not a stray dot: the
                // minimum width is there to keep a very small reading visible,
                // and nothing is not a very small reading.
                var filled = options.BarWidth * (item.Fraction ?? 0);
                row.Fill.Width = filled <= 0 ? 0 : Math.Max(2, filled);
            }
        }
    }

    /// <summary>
    /// Leaves out readouts, from the left, until the rest fit in the room there is.
    ///
    /// The alternative is what used to happen: the strip ran off the right-hand edge
    /// and took the clock with it. The last one always stays, and so does the game
    /// mode badge, which is a state rather than a reading.
    /// </summary>
    /// <returns>How many were left out.</returns>
    internal int Fit(double room)
    {
        foreach (var row in _rows) row.Panel.Visibility = Visibility.Visible;

        _host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var width = _host.DesiredSize.Width;
        var left = 0;

        for (var i = 0; i < _rows.Count - 1 && width > room; i++)
        {
            var row = _rows[i];
            if (row.Kind == ReadoutKind.Game) continue;

            width -= row.Panel.DesiredSize.Width;
            row.Panel.Visibility = Visibility.Collapsed;
            left++;
        }

        return left;
    }

    private bool SameShape(IReadOnlyList<ReadoutItem> items)
    {
        if (_rows.Count != items.Count) return false;

        for (var i = 0; i < items.Count; i++)
        {
            if (_rows[i].Kind != items[i].Kind) return false;
        }

        return true;
    }

    private void Rebuild(IReadOnlyList<ReadoutItem> items)
    {
        _host.Children.Clear();
        _rows.Clear();

        foreach (var item in items)
        {
            var label = new TextBlock
            {
                FontFamily = Font,
                FontSize = TypeScale.Caption,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
            };

            var value = new TextBlock
            {
                FontFamily = Font,
                FontSize = TypeScale.Caption,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var fill = new Border
            {
                CornerRadius = new CornerRadius(BarHeight / 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                Height = BarHeight,
            };

            var track = new Border
            {
                Height = BarHeight,
                CornerRadius = new CornerRadius(BarHeight / 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = fill,
            };

            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(label);
            panel.Children.Add(value);
            panel.Children.Add(track);

            _host.Children.Add(panel);

            _rows.Add(new Row
            {
                Kind = item.Kind,
                Panel = panel,
                Label = label,
                Value = value,
                Track = track,
                Fill = fill,
            });
        }
    }

    private static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");

    /// <summary>
    /// The theme brush, looked up by name each time rather than bound.
    ///
    /// A DynamicResource would do this for us, but these controls are created in
    /// code and re-pointed at a different brush as a value crosses a threshold,
    /// which is exactly the case a binding does not help with. The lookup is a
    /// dictionary walk and the fallback matters: a module must not go blank
    /// because a theme it was not expecting is loaded.
    /// </summary>
    private Brush Brush(string key, Brush fallback) =>
        _resources.TryFindResource(key) as Brush ?? fallback;
}
