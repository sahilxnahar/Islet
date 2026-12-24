// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;

namespace Islet.App;

/// <summary>
/// Equal columns, as many as fit, and each row as tall as its tallest card.
///
/// A WrapPanel leaves a ragged strip on the right, and a UniformGrid has to be told how
/// many columns there are, and makes every row as tall as the tallest card of all.
/// </summary>
internal sealed class CardGrid : Panel
{
    private int _across;

    internal double Narrowest { get; set; } = 240;

    internal double Gap { get; set; } = 12;

    /// <summary>This many columns whatever the width, or zero for as many as fit.</summary>
    internal int Across
    {
        get => _across;
        set
        {
            if (_across == value) return;
            _across = value;
            InvalidateMeasure();
        }
    }

    internal int Columns { get; private set; } = 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        var wide = double.IsInfinity(availableSize.Width) ? Narrowest : availableSize.Width;
        Columns = Across > 0 ? Across : Math.Max(1, (int)((wide + Gap) / (Narrowest + Gap)));
        var each = Each(wide);
        foreach (UIElement card in InternalChildren) card.Measure(new Size(each, double.PositiveInfinity));
        return new Size(wide, Rows().Sum(r => r.Height + Gap) is var tall and > 0 ? tall - Gap : 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var each = Each(finalSize.Width);
        var top = 0.0;
        foreach (var (cards, height) in Rows())
        {
            for (var i = 0; i < cards.Count; i++) cards[i].Arrange(new Rect(i * (each + Gap), top, each, height));
            top += height + Gap;
        }

        return finalSize;
    }

    private double Each(double wide) => Math.Max(0, (wide - (Gap * (Columns - 1))) / Columns);

    private IEnumerable<(List<UIElement> Cards, double Height)> Rows() =>
        InternalChildren.Cast<UIElement>()
            .Where(c => c.Visibility != Visibility.Collapsed)
            .Chunk(Columns)
            .Select(row => (row.ToList(), row.Max(c => c.DesiredSize.Height)));
}
