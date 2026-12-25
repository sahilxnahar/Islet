// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Storage;

/// <summary>
/// The map. It is drawn in one go and holds no controls, so a hundred things on it cost what
/// one does.
///
/// It is for the eye and the mouse. The keyboard and a screen reader have the list beside it,
/// which has the same things in it and can do the same.
/// </summary>
internal sealed class MapView : FrameworkElement
{
    private const double Gap = 2;
    private const double Header = 22;

    // Not translated: names of colours in the theme.
    private static readonly DependencyProperty Main = Brush("MainFill");
    private static readonly DependencyProperty Quiet = Brush("QuietFill");
    private static readonly DependencyProperty Edge = Brush("EdgeLine");
    private static readonly DependencyProperty Ink = Brush("Ink");
    private static readonly DependencyProperty Soft = Brush("SoftInk");
    private static readonly DependencyProperty Accent = Brush("Accent");
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private readonly string _spoken;
    private IReadOnlyList<Item> _items = [];
    private Rect[] _places = [];
    private int _over = -1;

    internal MapView(string spoken)
    {
        _spoken = spoken;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        SetResourceReference(Main, "AccentSoft");
        SetResourceReference(Quiet, "SurfaceHi");
        SetResourceReference(Edge, "LineHi");
        SetResourceReference(Ink, "Ink");
        SetResourceReference(Soft, "InkSoft");
        SetResourceReference(Accent, "Accent");
        ToolTipService.SetInitialShowDelay(this, 300);
        ToolTipService.SetBetweenShowDelay(this, 0);
    }

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(MapView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Pressed once: chosen.</summary>
    internal event Action<Item>? Chosen;

    /// <summary>Pressed on something there is an inside to.</summary>
    internal event Action<Item>? Opened;

    internal string? Selected
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    internal void Show(IReadOnlyList<Item> items)
    {
        // The small ones together can be bigger than some before them.
        _items = [.. Item.Fold(items, 60, 0.0015).OrderByDescending(static i => i.Weight)];
        Place(RenderSize);
        InvalidateVisual();
        if (IsMouseOver) Over(Mouse.GetPosition(this));
    }

    private void Place(Size size) => _places = Treemap.Divide([.. _items.Select(static i => i.Weight)], new Rect(size));

    /// <summary>Here and not in OnRenderSizeChanged, which comes after it has been drawn.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize);
        return finalSize;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(MapView map) : FrameworkElementAutomationPeer(map)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetNameCore() => map._spoken;
    }

    // ---- drawing ----

    protected override void OnRender(DrawingContext drawing)
    {
        // So that the gaps are the map too, and pressing one does not fall through it.
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var edge = new Pen((Brush)GetValue(Edge), 1);
        var accent = new Pen((Brush)GetValue(Accent), 2);
        for (var i = 0; i < _places.Length; i++)
        {
            var item = _items[i];
            var place = Inner(_places[i]);
            if (place.Width < 1 || place.Height < 1) continue;

            drawing.DrawRoundedRectangle((Brush)GetValue(item.Main ? Main : Quiet), edge, Deflated(place, 0.5), 3, 3);
            Below(drawing, item, place, edge);
            Label(drawing, item, place);
            if (item.Key == Selected || i == _over) drawing.DrawRoundedRectangle(null, accent, Deflated(place, 1), 3, 3);
        }
    }

    private static Rect Inner(Rect place) => Deflated(place, Gap / 2);

    private static Rect Deflated(Rect place, double by) =>
        place.Width <= by * 2 || place.Height <= by * 2 ? new Rect(place.X, place.Y, 0, 0)
        : new Rect(place.X + by, place.Y + by, place.Width - (by * 2), place.Height - (by * 2));

    /// <summary>What is inside, in outline: how it is divided shows before anybody goes in.</summary>
    private static void Below(DrawingContext drawing, Item item, Rect place, Pen edge)
    {
        if (item.Inside.Count < 2 || place.Width < 60 || place.Height < Header + 30) return;
        var room = new Rect(place.X + 3, place.Y + Header, place.Width - 6, place.Height - Header - 3);
        foreach (var part in Treemap.Divide(item.Inside, room))
        {
            var cell = Deflated(part, 1);
            if (cell.Width >= 3 && cell.Height >= 3) drawing.DrawRectangle(null, edge, cell);
        }
    }

    private void Label(DrawingContext drawing, Item item, Rect place)
    {
        const double Side = 6;
        var width = place.Width - (Side * 2);
        if (width < 24 || place.Height < 18) return;

        var ink = (Brush)GetValue(Ink);
        var divided = item.Inside.Count > 1 && place.Height >= Header + 30 && place.Width >= 60;
        var name = Text(item.Name, item.Main ? Bold : Face, ink, width);
        drawing.DrawText(name, new Point(place.X + Side, place.Y + 3));

        // A size is there in full or not at all: the first half of a number is another number.
        var size = Text(item.Size, Face, (Brush)GetValue(Soft), 1000);
        if (!divided && place.Height >= 38)
        {
            if (size.WidthIncludingTrailingWhitespace <= width) drawing.DrawText(size, new Point(place.X + Side, place.Y + 19));
            return;
        }

        // Beside the name, where the line has room for both.
        if (name.WidthIncludingTrailingWhitespace + size.WidthIncludingTrailingWhitespace + 10 <= width)
            drawing.DrawText(size, new Point(place.Right - Side - size.WidthIncludingTrailingWhitespace, place.Y + 3));
    }

    private FormattedText Text(string text, Typeface face, Brush ink, double width) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, TypeScale.Caption, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, width),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };

    // ---- the mouse ----

    private int At(Point point)
    {
        for (var i = 0; i < _places.Length; i++)
            if (Inner(_places[i]).Contains(point)) return i;
        return -1;
    }

    private void Over(Point point)
    {
        var over = At(point);
        var item = over < 0 ? null : _items[over];
        var tip = item is null ? null : item.Detail.Length == 0 ? $"{item.Name}\n{item.Size}" : $"{item.Name}\n{item.Size}\n{item.Detail}";
        if (!Equals(ToolTip, tip)) ToolTip = tip;
        Cursor = item is { Opens: true } ? Cursors.Hand : null;
        if (over == _over) return;
        _over = over;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Over(e.GetPosition(this));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Over(new Point(-1, -1));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (At(e.GetPosition(this)) is var at && at < 0) return;
        Press(_items[at]);
    }

    internal void Press(Item item)
    {
        if (item.Opens) Opened?.Invoke(item);
        else Chosen?.Invoke(item);
    }

    /// <summary>What is where, for the checks.</summary>
    internal IReadOnlyList<(Item Item, Rect Place)> Places => [.. _items.Zip(_places)];
}
