// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Storage;

/// <summary>
/// The list beside the map, with the same things in it.
///
/// The figures change while somebody is looking, so rows are kept and changed and not made
/// again: a new row would drop the keyboard and make a screen reader start over.
/// </summary>
internal sealed class ItemList : ListBox
{
    private const int Most = 200;
    private static readonly ResourceDictionary Styles = new() { Source = new Uri("/Islet.Modules.Storage;component/StorageStyles.xaml", UriKind.Relative) };

    private readonly Dictionary<string, Row> _rows = [];
    private bool _filling;

    internal ItemList(string spoken)
    {
        Style = (Style)Styles["List"];
        AutomationProperties.SetName(this, spoken);
        SelectionChanged += (_, _) =>
        {
            if (!_filling) Chosen?.Invoke((SelectedItem as Row)?.Item);
        };
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => FindPointer()));
        MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && (e.OriginalSource as DependencyObject) is { } on && ContainerFromElement(on) is Row row) Open(row);
        };
    }

    /// <summary>Null for nothing.</summary>
    internal event Action<Item?>? Chosen;

    /// <summary>Enter, or pressed twice, on something there is an inside to.</summary>
    internal event Action<Item>? Opened;

    /// <summary>Backspace.</summary>
    internal event Action? Up;

    internal IEnumerable<Item> Shown => Items.OfType<Row>().Select(static r => r.Item);

    internal Item? Current => (SelectedItem as Row)?.Item;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SelectedItem is Row row)
        {
            Open(row);
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            Up?.Invoke();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    /// <summary>
    /// Has Windows' pointer looked for again once the rows are in their places. A turn of the wheel is
    /// given to the row the pointer was last seen on, and with a hand that keeps still that can be one
    /// that has been scrolled or moved away since. It is in no list any more, and the turn was lost.
    /// </summary>
    private void FindPointer()
    {
        if (IsVisible) Dispatcher.BeginInvoke(DispatcherPriority.Input, Mouse.Synchronize);
    }

    private void Open(Row row)
    {
        if (row.Item.Opens) Opened?.Invoke(row.Item);
    }

    internal void Select(string? key)
    {
        _filling = true;
        SelectedItem = key is not null && _rows.TryGetValue(key, out var row) ? row : null;
        _filling = false;
        if (SelectedItem is not null) ScrollIntoView(SelectedItem);
    }

    /// <param name="mayMove">False while somebody is in the list: the row they are about to press must not slip away.</param>
    internal void Show(IReadOnlyList<Item> items, bool mayMove = true)
    {
        _filling = true;
        try
        {
            items = Item.Fold(items, Most, 0);

            // Under a pointer or a keyboard the row at the top stays there. Otherwise the place in the list does.
            var scroll = Scroller;
            var top = !mayMove && scroll is { VerticalOffset: > 0 } && (int)scroll.VerticalOffset < Items.Count ? Items[(int)scroll.VerticalOffset] as Row : null;
            var had = SelectedItem as Row;
            var hadKeyboard = IsKeyboardFocusWithin;
            var wanted = items.Select(static i => i.Key).ToHashSet();
            foreach (var gone in _rows.Keys.Where(k => !wanted.Contains(k)).ToList())
            {
                Items.Remove(_rows[gone]);
                _rows.Remove(gone);
            }

            var most = items.Count == 0 ? 0 : items.Max(static i => i.Weight);
            for (var i = 0; i < items.Count; i++)
            {
                if (!_rows.TryGetValue(items[i].Key, out var row))
                {
                    _rows[items[i].Key] = row = new Row();
                    Items.Insert(Math.Min(i, Items.Count), row);
                }
                else if (mayMove && !ReferenceEquals(Items[i], row))
                {
                    Items.Remove(row);
                    Items.Insert(i, row);
                }

                row.Show(items[i], most);
            }

            // Moving a row lets go of it.
            if (had is not null && _rows.ContainsValue(had)) SelectedItem = had;
            if (top is not null && Items.IndexOf(top) is >= 0 and var at && at != (int)scroll!.VerticalOffset) scroll.ScrollToVerticalOffset(at);
            if (hadKeyboard && !IsKeyboardFocusWithin) ((SelectedItem as Row) ?? (IInputElement)this).Focus();
        }
        finally
        {
            _filling = false;
        }

        FindPointer();
        if (SelectedItem is null) Chosen?.Invoke(null);
    }

    /// <summary>Null until the list has been drawn.</summary>
    private ScrollViewer? Scroller
    {
        get
        {
            return Find(this);

            static ScrollViewer? Find(DependencyObject under)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
                {
                    var child = VisualTreeHelper.GetChild(under, i);
                    if ((child as ScrollViewer ?? Find(child)) is { } found) return found;
                }

                return null;
            }
        }
    }

    internal sealed class Row : ListBoxItem
    {
        private readonly TextBlock _name = Line("Ink", TypeScale.Body);
        private readonly TextBlock _size = Line("InkSoft", TypeScale.Body);
        private readonly TextBlock _detail = Line("Muted", TypeScale.Caption);
        private readonly ColumnDefinition _filled = new();
        private readonly ColumnDefinition _empty = new();
        private readonly Border _bar = new() { Height = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Stretch };

        internal Row()
        {
            _size.Margin = new Thickness(Space.Sm, 0, 0, 0);
            Grid.SetColumn(_size, 1);
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(_name);
            line.Children.Add(_size);

            _bar.SetResourceReference(Border.BackgroundProperty, "Accent");
            var track = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            track.ColumnDefinitions.Add(_filled);
            track.ColumnDefinitions.Add(_empty);
            track.Children.Add(_bar);

            var all = new StackPanel();
            all.Children.Add(line);
            all.Children.Add(track);
            all.Children.Add(_detail);
            Content = all;
        }

        internal Item Item { get; private set; } = new("", "", 0, "");

        private static TextBlock Line(string ink, double size)
        {
            var text = Look.Text("", ink, size);
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            return text;
        }

        internal void Show(Item item, long most)
        {
            var first = Item.Key.Length == 0;
            var wasMain = Item.Main;
            Item = item;
            _name.Text = item.Name;
            _size.Text = item.Size;
            _detail.Text = item.Detail;
            _detail.Visibility = item.Detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

            // In steps nobody can see, or every row would be laid out again whenever the first one changes.
            var share = most <= 0 ? 0 : Math.Round(Math.Clamp((double)item.Weight / most, 0, 1), 2);
            _filled.Width = new GridLength(Math.Max(share, 0.0001), GridUnitType.Star);
            _empty.Width = new GridLength(1 - share, GridUnitType.Star);
            if (first || wasMain != item.Main) _bar.SetResourceReference(Border.BackgroundProperty, item.Main ? "Accent" : "LineHover");
            AutomationProperties.SetName(this, item.Spoken);
            if (item.Opens) AutomationProperties.SetHelpText(this, Tr("Press Enter to look inside."));
            else ClearValue(AutomationProperties.HelpTextProperty);
            ToolTip = item.Name;
        }
    }
}
