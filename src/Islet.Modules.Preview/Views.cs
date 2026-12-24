// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.A11y;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Preview;

/// <summary>Draws each kind of content. One of these at a time, in the middle of the window.</summary>
internal static class Views
{
    // Not translated: names of fonts and of colours.
    internal static FontFamily Mono { get; } = new("Cascadia Mono, Consolas, Courier New");

    internal static FrameworkElement Of(Facts facts, Content content) => content switch
    {
        PictureContent picture => Picture(facts, picture),
        TextContent text => Rows<CodeRow>(text.Lines, facts, wraps: true),
        MarkdownContent page => Rows<BlockRow>(page.Blocks, facts, wraps: true, side: 28, widest: 860),
        TableContent table => new TableView(facts, table),
        PdfContent pdf => new PdfView(facts, pdf.Pages),
        MediaContent media => new MediaView(facts, media),
        CardContent card => Card(facts, card),
        _ => new Grid(),
    };

    private static Image Picture(Facts facts, PictureContent picture)
    {
        // Never larger than it is: a small icon blown up says nothing true about it.
        var image = new Image { Source = picture.Picture, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(Space.Md) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(image, Tr($"Picture: {facts.Name}"));
        return image;
    }

    private static ScrollViewer Card(Facts facts, CardContent card)
    {
        var details = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        details.ColumnDefinitions.Add(new ColumnDefinition());

        var name = Look.Text(facts.Name, "Ink", TypeScale.Subtitle);
        name.Margin = new Thickness(0, 0, 0, Space.Md);
        Put(name, 0, 0);
        Grid.SetColumnSpan(name, 2);

        foreach (var (label, value) in card.Details)
        {
            var row = details.RowDefinitions.Count;
            var left = Look.Text(label, "Muted");
            left.Margin = new Thickness(0, 0, Space.Lg, Space.Xs);
            left.TextWrapping = TextWrapping.NoWrap;
            Put(left, row, 0);
            Put(Look.Text(value, "InkSoft"), row, 1);
        }

        var both = new DockPanel { Margin = new Thickness(Space.Xl), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = Icon(card, 96);
        icon.Margin = new Thickness(0, 0, Space.Xl, 0);
        both.Children.Add(icon);
        both.Children.Add(details);
        return new ScrollViewer { Content = both, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        void Put(TextBlock text, int row, int column)
        {
            while (details.RowDefinitions.Count <= row) details.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(text, row);
            Grid.SetColumn(text, column);
            details.Children.Add(text);
        }
    }

    internal static Image Icon(Content content, double size)
    {
        var icon = new Image { Source = content.Icon, Width = size, Height = size };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        return icon;
    }

    /// <summary>
    /// A long list of which only what is on screen exists. Twenty thousand lines cost what forty do.
    /// </summary>
    internal static ItemsControl Rows<TRow>(System.Collections.IEnumerable items, Facts facts, bool wraps, double side = Space.Md, double widest = double.PositiveInfinity)
        where TRow : FrameworkElement
    {
        var row = new FrameworkElementFactory(typeof(TRow));
        row.SetValue(FrameworkElement.MaxWidthProperty, widest);

        var viewer = new FrameworkElementFactory(typeof(ScrollViewer));
        viewer.SetValue(ScrollViewer.CanContentScrollProperty, true);
        viewer.SetValue(UIElement.FocusableProperty, false);
        viewer.SetValue(Control.PaddingProperty, new Thickness(side, Space.Md, side, Space.Md));
        viewer.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, wraps ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        viewer.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        viewer.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));

        var list = new ItemsControl
        {
            ItemsSource = items,
            ItemTemplate = new DataTemplate { VisualTree = row },
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel))),
            Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = viewer },
            Focusable = false,
        };
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
        AutomationProperties.SetName(list, Tr($"Contents of {facts.Name}"));
        return list;
    }

    internal static ScrollViewer? ScrollerIn(DependencyObject? at)
    {
        if (at is null or ScrollViewer) return at as ScrollViewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            if (ScrollerIn(VisualTreeHelper.GetChild(at, i)) is { } found) return found;
        return null;
    }
}

/// <summary>One line, with its number.</summary>
internal sealed class CodeRow : DockPanel
{
    private readonly TextBlock _number = new() { MinWidth = 44, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, Space.Md, 0), FontFamily = Views.Mono, FontSize = TypeScale.Caption };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, FontFamily = Views.Mono, FontSize = 13 };

    public CodeRow()
    {
        _number.SetResourceReference(TextBlock.ForegroundProperty, "Dimmer");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Ink");

        // A screen reader saying "one hundred and four" before every line is no help.
        AutomationProperties.SetName(_number, " ");
        Children.Add(_number);
        Children.Add(_text);
        DataContextChanged += (_, _) => Show(DataContext as CodeLine);
    }

    private void Show(CodeLine? line)
    {
        _number.Text = line?.Number.ToString(CultureInfo.InvariantCulture) ?? "";
        _text.Inlines.Clear();
        if (line is null) return;

        var at = 0;
        foreach (var span in line.Spans)
        {
            if (span.Start > at) _text.Inlines.Add(new Run(line.Text[at..span.Start]));
            var run = new Run(line.Text.Substring(span.Start, span.Length));
            run.SetResourceReference(TextElement.ForegroundProperty, span.Ink switch
            {
                Ink.Word => "Accent",
                Ink.Text => "Good",
                Ink.Remark => "Faint",
                Ink.Number => "AccentAlt",
                _ => "Ink",
            });
            _text.Inlines.Add(run);
            at = span.Start + span.Length;
        }

        if (at < line.Text.Length) _text.Inlines.Add(new Run(line.Text[at..]));
    }
}

/// <summary>One paragraph, heading, item or table of a Markdown document.</summary>
internal sealed class BlockRow : ContentControl
{
    public BlockRow()
    {
        Focusable = false;
        DataContextChanged += (_, _) => Content = DataContext is Block block ? Draw(block) : null;
    }

    private static UIElement Draw(Block block)
    {
        switch (block.Kind)
        {
            case BlockKind.Line:
                var line = new Border { Height = 1, Margin = new Thickness(0, Space.Md, 0, Space.Md) };
                line.SetResourceReference(Border.BackgroundProperty, "LineHi");
                return line;

            case BlockKind.Code:
                var code = Text(block.Pieces, 13);
                code.FontFamily = Views.Mono;
                return Boxed(code, new Thickness(Space.Md));

            case BlockKind.Table:
                return Table(block.Cells);

            case BlockKind.Quote:
                var quote = new Border { Child = Text(block.Pieces, TypeScale.Body, "Muted"), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(Space.Md, 2, 0, 2), Margin = new Thickness(0, 2, 0, 2) };
                quote.SetResourceReference(Border.BorderBrushProperty, "Accent");
                return quote;

            case BlockKind.Item:
                var item = new DockPanel { Margin = new Thickness((block.Level * 20) + 4, 2, 0, 2) };
                var mark = Look.Text(block.Mark, "Muted");
                mark.MinWidth = 22;
                item.Children.Add(mark);
                item.Children.Add(Text(block.Pieces, TypeScale.Body));
                return item;

            case BlockKind.Heading:
                var heading = Text(block.Pieces, block.Level switch { 1 => 26, 2 => 21, 3 => 18, _ => 15 });
                heading.FontWeight = FontWeights.SemiBold;
                heading.Margin = new Thickness(0, Space.Lg, 0, Space.Sm);
                AutomationProperties.SetHeadingLevel(heading, (AutomationHeadingLevel)block.Level);
                return heading;

            default:
                var paragraph = Text(block.Pieces, TypeScale.Body);
                paragraph.Margin = new Thickness(0, Space.Xs, 0, Space.Sm);
                paragraph.LineHeight = 22;
                return paragraph;
        }
    }

    private static Border Boxed(UIElement inside, Thickness padding)
    {
        var box = new Border { Child = inside, Padding = padding, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, Space.Sm, 0, Space.Sm) };
        box.SetResourceReference(Border.BackgroundProperty, "Sunken");
        return box;
    }

    private static Border Table(IReadOnlyList<string[]> cells)
    {
        var grid = new Grid();
        var columns = cells.Max(static r => r.Length);
        for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var r = 0; r < cells.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var c = 0; c < cells[r].Length; c++)
            {
                // Not translated: names of fonts and of colours.
                var text = Look.Text(cells[r][c], r == 0 ? "Ink" : "InkSoft");
                if (r == 0) text.FontWeight = FontWeights.SemiBold;
                text.Margin = new Thickness(Space.Sm, Space.Xs, Space.Sm, Space.Xs);
                Grid.SetRow(text, r);
                Grid.SetColumn(text, c);
                grid.Children.Add(text);
            }
        }

        return Boxed(grid, new Thickness(Space.Xs));
    }

    private static TextBlock Text(IReadOnlyList<Piece> pieces, double size, string ink = "InkSoft")
    {
        var block = Look.Text("", ink, size);
        block.Inlines.Clear();
        foreach (var piece in pieces)
        {
            var run = new Run(piece.Text);
            if (piece.Looks.HasFlag(Looks.Bold)) run.FontWeight = FontWeights.SemiBold;
            if (piece.Looks.HasFlag(Looks.Italic)) run.FontStyle = FontStyles.Italic;
            if (piece.Looks.HasFlag(Looks.Struck)) run.TextDecorations = TextDecorations.Strikethrough;
            if (piece.Looks.HasFlag(Looks.Code)) run.FontFamily = Views.Mono;
            if (piece.Looks.HasFlag(Looks.Link))
            {
                run.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                run.TextDecorations = TextDecorations.Underline;
            }

            if (piece.Address.Length > 0) run.ToolTip = piece.Address;
            block.Inlines.Add(run);
        }

        return block;
    }
}

/// <summary>Rows and columns, with names that stay at the top.</summary>
internal sealed class TableView : DockPanel
{
    internal TableView(Facts facts, TableContent table)
    {
        var top = new ScrollViewer
        {
            Content = new TableRow { DataContext = new Line(table, [.. table.Header], IsHeader: true) },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(Space.Md, Space.Sm, Space.Md, Space.Sm),
            Focusable = false,
        };
        top.SetResourceReference(BackgroundProperty, "Sunken");
        SetDock(top, Dock.Top);
        Children.Add(top);

        var rows = Views.Rows<TableRow>(table.Rows.Select(r => new Line(table, r)).ToList(), facts, wraps: false);
        rows.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.HorizontalChange != 0) top.ScrollToHorizontalOffset(e.HorizontalOffset);
        }));
        Children.Add(rows);
    }

    internal sealed record Line(TableContent Table, string[] Cells, bool IsHeader = false);
}

internal sealed class TableRow : StackPanel
{
    public TableRow()
    {
        Orientation = Orientation.Horizontal;
        DataContextChanged += (_, _) => Show(DataContext as TableView.Line);
    }

    private void Show(TableView.Line? line)
    {
        if (line is null) return;
        while (Children.Count > line.Cells.Length) Children.RemoveAt(Children.Count - 1);
        while (Children.Count < line.Cells.Length)
        {
            var column = Children.Count;
            // Not translated: names of fonts and of colours.
            var cell = Look.Text("", line.IsHeader ? "Ink" : "InkSoft", 13);
            cell.TextWrapping = TextWrapping.NoWrap;
            cell.TextTrimming = TextTrimming.CharacterEllipsis;
            cell.Width = (line.Table.Widths[column] * 7.4) + 12;
            cell.Margin = new Thickness(0, 3, Space.Lg, 3);
            if (line.Table.Numbers[column]) cell.TextAlignment = TextAlignment.Right;
            if (line.IsHeader) cell.FontWeight = FontWeights.SemiBold;
            Children.Add(cell);
        }

        for (var i = 0; i < line.Cells.Length; i++) ((TextBlock)Children[i]).Text = line.Cells[i];
    }
}

/// <summary>Pages under each other. One is drawn when it comes into sight, and forgotten when it goes.</summary>
internal sealed class PdfView : ContentControl, IDisposable
{
    private readonly PdfPages _pages;
    private readonly CancellationTokenSource _gone = new();

    internal PdfView(Facts facts, PdfPages pages)
    {
        _pages = pages;
        Focusable = false;
        var list = Views.Rows<PageRow>(Enumerable.Range(0, pages.Count).Select(i => new Page(this, i)).ToList(), facts, wraps: true);

        // A page is forgotten when its row is thrown away, and a recycled row never is.
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Standard);
        VirtualizingPanel.SetCacheLengthUnit(list, VirtualizationCacheLengthUnit.Page);
        VirtualizingPanel.SetCacheLength(list, new VirtualizationCacheLength(1));
        Content = list;
    }

    /// <summary>How many pages are drawn at this moment, for the checks.</summary>
    internal int Drawn { get; private set; }

    public void Dispose()
    {
        _gone.Cancel();
        _pages.Dispose();
    }

    internal sealed record Page(PdfView View, int Index);

    internal sealed class PageRow : Border
    {
        private readonly Image _image = new() { Stretch = Stretch.Uniform };
        private Page? _page;

        public PageRow()
        {
            Background = Brushes.White;
            Margin = new Thickness(0, 0, 0, Space.Md);
            HorizontalAlignment = HorizontalAlignment.Stretch;
            MaxWidth = 1000;
            Child = _image;
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            DataContextChanged += (_, _) => _page = DataContext as Page;
            Loaded += async (_, _) => await Draw().ConfigureAwait(true);
            Unloaded += (_, _) =>
            {
                if (_image.Source is not null && _page is not null) _page.View.Drawn--;
                _image.Source = null;
            };
        }

        /// <summary>The size of a page before it is drawn, so that nothing jumps when it arrives.</summary>
        protected override Size MeasureOverride(Size constraint)
        {
            if (_image.Source is not null || _page is null || double.IsInfinity(constraint.Width)) return base.MeasureOverride(constraint);
            base.MeasureOverride(constraint);
            return new Size(constraint.Width, constraint.Width * _page.View._pages.Shape);
        }

        private async Task Draw()
        {
            if (_page is not { } page || _image.Source is not null) return;
            AutomationProperties.SetName(_image, Tr($"Page {page.Index + 1} of {page.View._pages.Count}"));

            try
            {
                var width = (int)Math.Clamp(ActualWidth * VisualTreeHelper.GetDpi(this).DpiScaleX, 200, 2400);
                var drawn = await Task.Run(() => page.View._pages.DrawAsync(page.Index, width, page.View._gone.Token)).ConfigureAwait(true);
                if (!IsLoaded || page != _page) return;
                _image.Source = drawn;
                if (drawn is not null) page.View.Drawn++;
            }
            catch (OperationCanceledException)
            {
                // The preview moved on.
            }
        }
    }
}

/// <summary>A film or a sound, with a button to play it. It never begins by itself.</summary>
internal sealed partial class MediaView : DockPanel, IDisposable
{
    private readonly Button _play;
    private readonly TextBlock _at = Look.Text("0:00", "Muted");
    private readonly TextBlock _length = Look.Text("", "Muted");
    private readonly TextBlock _problem = Look.Text("", "Warn");
    private readonly SpokenValueSlider _where = new() { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Space.Md, 0, Space.Md, 0), IsEnabled = false, IsMoveToPointEnabled = true };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Screen? _screen;
    private readonly string _path;
    private Player? _player;
    private bool _moving, _disposed;

    /// <summary>Kept while Islet runs, so that turning one film down turns down the next.</summary>
    private static double _volume = 0.7;

    internal static double Volume { set => _volume = value; }

    internal MediaView(Facts facts, MediaContent media)
    {
        _path = facts.Path;
        LastChildFill = true;

        _play = Look.Button(Tr("Play"), Tr($"Play {facts.Name}"), Toggle, primary: true);
        _play.MinWidth = 84;
        _play.IsEnabled = false;
        AutomationProperties.SetName(_where, Tr("Place in the recording, seconds"));

        var volume = new SpokenValueSlider { Minimum = 0, Maximum = 100, Value = _volume * 100, Width = 90, SmallChange = 5, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
        AutomationProperties.SetName(volume, Tr("Volume, percent"));
        volume.ValueChanged += (_, e) => _player?.SetVolume(_volume = e.NewValue / 100);
        var loud = new TextBlock { Text = "\uE767", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Space.Lg, 0, Space.Sm, 0) };
        loud.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetName(loud, " ");

        var bar = new DockPanel { Margin = new Thickness(Space.Lg, Space.Md, Space.Lg, Space.Md) };
        foreach (var (part, side) in new (UIElement, Dock)[] { (_play, Dock.Left), (_at, Dock.Left), (volume, Dock.Right), (loud, Dock.Right), (_length, Dock.Right), (_where, Dock.Left) })
        {
            SetDock(part, side);
            bar.Children.Add(part);
        }

        _at.VerticalAlignment = _length.VerticalAlignment = VerticalAlignment.Center;
        SetDock(bar, Dock.Bottom);
        Children.Add(bar);

        _problem.Margin = new Thickness(Space.Lg, Space.Sm, Space.Lg, 0);
        _problem.Visibility = Visibility.Collapsed;
        SetDock(_problem, Dock.Bottom);
        Children.Add(_problem);

        if (media.HasPicture)
        {
            _screen = new Screen(this);
            Children.Add(_screen);
        }
        else
        {
            Children.Add(Views.Icon(media, 128));
            Begin(IntPtr.Zero);
        }

        // Dragging the slider asks once, when it is let go. Asking all along the way would be a hundred
        // seeks. Keys and a click on the track have no drag.
        _where.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _moving = true));
        _where.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            _moving = false;
            _player?.GoTo(TimeSpan.FromSeconds(_where.Value));
        }));
        _where.ValueChanged += (_, _) =>
        {
            if (!_moving && !_showing) _player?.GoTo(TimeSpan.FromSeconds(_where.Value));
        };
        _timer.Tick += (_, _) => _player?.Look();
    }

    private bool _showing;

    internal Playing Now => _player?.Now ?? Playing.NotYet;

    internal void Toggle()
    {
        if (_player is null) return;
        if (_player.Now.IsPlaying) _player.Pause();
        else _player.Play();
    }

    private void Begin(IntPtr screen)
    {
        if (_disposed || _player is not null) return;
        try
        {
            _player = new Player(_path, screen, () => Dispatcher.BeginInvoke(DispatcherPriority.Normal, Refresh));
            _player.SetVolume(_volume);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Look.Say(_problem, Say.Why(ex));
        }
    }

    private void Refresh()
    {
        if (_disposed || _player is null) return;
        var now = _player.Now;

        _play.IsEnabled = now.Ready && now.Problem.Length == 0;
        _play.Content = now.IsPlaying ? Tr("Pause") : Tr("Play");
        AutomationProperties.SetName(_play, now.IsPlaying ? Tr("Pause") : Tr("Play"));
        Look.Say(_problem, now.Problem);
        _timer.IsEnabled = now.IsPlaying;

        _length.Text = now.Length > TimeSpan.Zero ? Say.Time(now.Length) : "";
        _where.IsEnabled = now.Length > TimeSpan.Zero;
        if (_moving) return;

        _at.Text = Say.Time(now.At);
        _showing = true;
        _where.Maximum = Math.Max(1, now.Length.TotalSeconds);
        _where.SmallChange = 5;
        _where.LargeChange = 30;
        _where.Value = now.At.TotalSeconds;
        _showing = false;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _player?.Dispose();
        _screen?.Dispose();
    }

    /// <summary>A window inside the window, because Windows draws films into one of those. A click plays or pauses.</summary>
    private sealed partial class Screen(MediaView view) : HwndHost
    {
        private const int Child = 0x40000000, Visible = 0x10000000, ClipSiblings = 0x04000000, Notify = 0x100, Black = 4;

        protected override HandleRef BuildWindowCore(HandleRef parent)
        {
            var window = CreateWindowEx(0, "STATIC", "", Child | Visible | ClipSiblings | Notify | Black, 0, 0, 16, 16, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            view.Begin(window);
            return new HandleRef(this, window);
        }

        protected override void DestroyWindowCore(HandleRef window) => DestroyWindow(window.Handle);

        protected override void OnWindowPositionChanged(System.Windows.Rect bounds)
        {
            base.OnWindowPositionChanged(bounds);
            if (GetClientRect(Handle, out var size)) view._player?.Fit(size.Right, size.Bottom);
        }

        protected override IntPtr WndProc(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            const int LeftUp = 0x0202;
            if (message == LeftUp) view.Toggle();
            return base.WndProc(window, message, w, l, ref handled);
        }

        [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial IntPtr CreateWindowEx(int exStyle, string kind, string name, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DestroyWindow(IntPtr window);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetClientRect(IntPtr window, out Player.Rect size);
    }
}
