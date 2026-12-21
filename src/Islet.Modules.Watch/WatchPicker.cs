// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Islet.Core;

namespace Islet.Modules.Watch;

/// <summary>
/// Picking a window and then a rectangle of it.
///
/// Two steps, in that order, and never over the live desktop. Choose a window from a
/// list; Islet takes one picture of it and shows it still; draw a box on the picture.
/// The box comes out in the window's own pixels, which is exactly what gets saved, so
/// it keeps meaning the same thing when the window is moved to another screen or the
/// watch is reattached tomorrow.
///
/// Dragging over the live desktop — which is what every screenshot tool does — would
/// have been easier to write and wrong three times over. The window you want to watch
/// is usually behind what you are doing, so you would have to bring it forward and
/// lose your place; a live window moves while you are trying to draw a box on a
/// progress bar; and a rectangle chosen against the screen is in screen coordinates,
/// which stop meaning anything the moment the window moves.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class WatchPicker : Window
{
    private const double PreviewWidth = 600;
    private const double PreviewHeight = 400;

    private readonly CaptureDevice _device;
    private readonly ListBox _windows;
    private readonly Canvas _stage;
    private readonly Image _image;
    private readonly Rectangle _selection;
    private readonly TextBlock _hint;
    private readonly TextBox _name;
    private readonly TextBox _pattern;
    private readonly ComboBox _fps;
    private readonly Button _accept;

    private Still? _still;
    private WindowEntry? _chosen;
    private PixelRect _region;
    private Point _anchor;
    private bool _dragging;

    /// <summary>The watch as it was left, once the dialog has returned true.</summary>
    public WatchEntry Result { get; private set; } = new();

    public WatchPicker(CaptureDevice device, WatchEntry? editing)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));

        Title = editing is null ? "Watch a window" : "Edit this watch";
        Width = 980;
        Height = 660;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "InkSoft");

        _windows = new ListBox { Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetName(_windows, "Windows you can watch");
        _windows.SetResourceReference(BackgroundProperty, "Sunken");
        _windows.SetResourceReference(BorderBrushProperty, "Line");
        _windows.SelectionChanged += OnWindowChosen;

        _image = new Image { Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

        _selection = new Rectangle
        {
            StrokeThickness = 1.5,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _selection.SetResourceReference(Shape.StrokeProperty, "Accent");
        _selection.SetResourceReference(Shape.FillProperty, "AccentSoft");
        _selection.Opacity = 0.9;

        _stage = new Canvas
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Cursor = Cursors.Cross,
        };
        _stage.Children.Add(_image);
        _stage.Children.Add(_selection);
        _stage.MouseLeftButtonDown += OnDragStart;
        _stage.MouseMove += OnDragMove;
        _stage.MouseLeftButtonUp += OnDragEnd;

        _hint = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 380,
            FontSize = TypeScale.Body,
            Text = "Choose a window on the left.",
        };
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        _name = new TextBox { Width = 200, Padding = new Thickness(8, 4, 8, 4) };
        _pattern = new TextBox { Width = 260, Padding = new Thickness(8, 4, 8, 4) };

        _fps = new ComboBox { Width = 96, Padding = new Thickness(8, 4, 8, 4) };
        foreach (var rate in Rates) _fps.Items.Add(Describe(rate));
        _fps.SelectedIndex = Array.IndexOf(Rates, FrameClock.DefaultFps);

        _accept = new Button
        {
            Content = editing is null ? "Start watching" : "Save",
            Padding = new Thickness(16, 8, 16, 8),
            IsDefault = true,
            IsEnabled = false,
        };
        _accept.Click += OnAccept;

        Content = BuildLayout(editing);

        if (editing is not null)
        {
            Result = editing;
            _name.Text = editing.Name;
            _pattern.Text = editing.Pattern;
            _region = editing.Region;

            var at = Array.IndexOf(Rates, editing.Fps);
            if (at >= 0) _fps.SelectedIndex = at;
        }

        Loaded += OnPickerLoaded;
    }

    private static readonly int[] Rates = [1, 2, 4, 8, 15, 30];

    private static string Describe(int fps) => fps == 1
        ? "1 per second"
        : string.Create(CultureInfo.InvariantCulture, $"{fps} per second");

    private Grid BuildLayout(WatchEntry? editing)
    {
        var root = new Grid { Margin = new Thickness(16) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ---- the window list ----

        var left = new DockPanel();
        var listHeading = Heading("Which window");
        DockPanel.SetDock(listHeading, Dock.Top);
        left.Children.Add(listHeading);

        var refresh = new Button
        {
            Content = "Look again",
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(12, 4, 12, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        refresh.Click += (_, _) => FillWindowList();
        DockPanel.SetDock(refresh, Dock.Bottom);
        left.Children.Add(refresh);

        left.Children.Add(_windows);
        root.Children.Add(left);

        // ---- the still, and the rectangle drawn on it ----

        var stageHost = new Grid();
        stageHost.Children.Add(_hint);
        stageHost.Children.Add(_stage);

        var preview = new Border
        {
            Width = PreviewWidth + 24,
            Height = PreviewHeight + 24,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(2),
            ClipToBounds = true,
            Child = stageHost,
        };
        preview.SetResourceReference(Border.BackgroundProperty, "Sunken");
        preview.SetResourceReference(Border.BorderBrushProperty, "Line");

        var right = new StackPanel();
        right.Children.Add(Heading("Which part of it"));
        right.Children.Add(preview);
        preview.Margin = new Thickness(0, 8, 0, 0);

        Grid.SetColumn(right, 2);
        root.Children.Add(right);

        // ---- the rest of the watch ----

        var fields = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        fields.Children.Add(Field("Call it", _name, "Name for this watch"));
        fields.Children.Add(Field("Attach to windows titled", _pattern,
            "Attach to windows whose title matches this"));
        fields.Children.Add(Field("Refresh", _fps, "How often to refresh, times per second"));

        var cancel = new Button
        {
            Content = "Cancel",
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(0, 0, 12, 0),
            IsCancel = true,
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 16, 0, 0),
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(_accept);

        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(fields);
        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);

        Grid.SetRow(footer, 1);
        Grid.SetColumnSpan(footer, 3);
        root.Children.Add(footer);

        _ = editing;
        return root;
    }

    private static TextBlock Heading(string text)
    {
        var block = new TextBlock { Text = text, FontSize = TypeScale.Body, FontWeight = FontWeights.SemiBold };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        return block;
    }

    /// <summary>
    /// A caption over an editor.
    /// </summary>
    /// <param name="label">The short word printed above the control.</param>
    /// <param name="editor">The control itself.</param>
    /// <param name="spoken">
    /// What a screen reader says instead, where the printed word is not enough on
    /// its own. The caption is a separate TextBlock, so nothing links it to the
    /// editor: without a name here the editor is announced as a bare "edit" or
    /// "combo box". Pointing LabeledBy at the caption would fix three of these and
    /// not the fourth — "Refresh" says nothing about the unit, and a combo box
    /// whose value is read as "4" is no use to anybody.
    /// </param>
    private static StackPanel Field(string label, UIElement editor, string? spoken = null)
    {
        var caption = new TextBlock { Text = label, FontSize = TypeScale.Caption, Margin = new Thickness(0, 0, 0, 4) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        AutomationProperties.SetName(editor, spoken ?? label);

        var stack = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        stack.Children.Add(caption);
        stack.Children.Add(editor);
        return stack;
    }

    private void OnPickerLoaded(object sender, RoutedEventArgs e)
    {
        DarkTitleBar.Apply(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        FillWindowList();
    }

    private void FillWindowList()
    {
        _windows.Items.Clear();

        foreach (var window in WindowList.Visible())
        {
            _windows.Items.Add(new ListBoxItem
            {
                Content = $"{window.Title}   ·   {window.Process}",
                Tag = window,
                Padding = new Thickness(8, 4, 8, 4),
            });
        }

        if (_windows.Items.Count != 0) return;

        _hint.Text = "No windows to watch. Open something with a title bar and look again.";
        _hint.Visibility = Visibility.Visible;
    }

    private async void OnWindowChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_windows.SelectedItem is not ListBoxItem { Tag: WindowEntry window }) return;

        _chosen = window;
        _hint.Text = "Taking a picture of the window…";
        _hint.Visibility = Visibility.Visible;
        _stage.Visibility = Visibility.Collapsed;
        _accept.IsEnabled = false;

        if (string.IsNullOrWhiteSpace(_name.Text)) _name.Text = window.Title;
        if (string.IsNullOrWhiteSpace(_pattern.Text)) _pattern.Text = WindowPattern.Suggest(window.Title);

        var still = await StillFrame.GrabAsync(_device, window.Handle).ConfigureAwait(true);

        // The user may well have picked a different window while that was happening.
        if (!ReferenceEquals(_chosen, window)) return;

        if (still is null)
        {
            _hint.Text =
                "That window did not draw anything within two seconds, so there is nothing to show. " +
                "Some windows only draw when something changes — try it again, or nudge the window first.";
            return;
        }

        ShowStill(still);
    }

    private void ShowStill(Still still)
    {
        _still = still;

        var source = BitmapSource.Create(
            still.Width, still.Height, 96, 96, PixelFormats.Bgra32, null,
            still.Pixels, Scaling.Stride(still.Width));
        source.Freeze();

        var (width, height) = Scaling.FitInto(still.Width, still.Height, PreviewWidth, PreviewHeight);

        _image.Source = source;
        _image.Width = width;
        _image.Height = height;
        _stage.Width = width;
        _stage.Height = height;
        _stage.Visibility = Visibility.Visible;

        _hint.Visibility = Visibility.Collapsed;

        // A watch being edited already has a region; show it where it was rather than
        // making somebody draw it again to change the name.
        if (!_region.IsEmpty)
        {
            var fitted = PixelRect.Clamp(_region, still.Width, still.Height);
            if (!fitted.IsEmpty)
            {
                _region = fitted;
                DrawSelection();
                _accept.IsEnabled = true;
                return;
            }
        }

        // Nothing chosen yet: offer the whole window, which is a sensible watch in
        // its own right and saves a drag for anyone who wants one.
        _region = new PixelRect(0, 0, still.Width, still.Height);
        DrawSelection();
        _accept.IsEnabled = true;
    }

    private void OnDragStart(object sender, MouseButtonEventArgs e)
    {
        if (_still is null) return;

        _anchor = e.GetPosition(_stage);
        _dragging = true;
        _stage.CaptureMouse();
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || _still is null) return;

        UpdateRegion(e.GetPosition(_stage));
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;

        _dragging = false;
        _stage.ReleaseMouseCapture();

        if (_still is null) return;

        UpdateRegion(e.GetPosition(_stage));

        // A click rather than a drag. Leave whatever was selected alone: clearing the
        // selection because somebody clicked the picture would be a nasty surprise.
        if (_region.Width >= 2 && _region.Height >= 2) return;

        _region = new PixelRect(0, 0, _still.Width, _still.Height);
        DrawSelection();
    }

    private void UpdateRegion(Point corner)
    {
        var still = _still!;

        var (x1, y1) = Scaling.ToFramePixels(_anchor.X, _anchor.Y, _stage.Width, _stage.Height, still.Width, still.Height);
        var (x2, y2) = Scaling.ToFramePixels(corner.X, corner.Y, _stage.Width, _stage.Height, still.Width, still.Height);

        _region = PixelRect.Clamp(PixelRect.FromCorners(x1, y1, x2, y2), still.Width, still.Height);
        DrawSelection();
        _accept.IsEnabled = !_region.IsEmpty;
    }

    private void DrawSelection()
    {
        if (_still is null || _region.IsEmpty)
        {
            _selection.Visibility = Visibility.Collapsed;
            return;
        }

        var (x, y, width, height) = Scaling.ToDisplay(
            _region, _stage.Width, _stage.Height, _still.Width, _still.Height);

        Canvas.SetLeft(_selection, x);
        Canvas.SetTop(_selection, y);
        _selection.Width = Math.Max(1, width);
        _selection.Height = Math.Max(1, height);
        _selection.Visibility = Visibility.Visible;

        _hint.Visibility = Visibility.Collapsed;
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (_still is null || _chosen is null || _region.IsEmpty) return;

        Result.Name = string.IsNullOrWhiteSpace(_name.Text) ? _chosen.Title : _name.Text.Trim();
        Result.Pattern = string.IsNullOrWhiteSpace(_pattern.Text)
            ? WindowPattern.Suggest(_chosen.Title)
            : _pattern.Text.Trim();
        Result.Process = string.IsNullOrEmpty(_chosen.Process) ? null : _chosen.Process;
        Result.Region = _region;
        Result.FrameWidth = _still.Width;
        Result.FrameHeight = _still.Height;

        var at = _fps.SelectedIndex;
        Result.Fps = at >= 0 && at < Rates.Length ? Rates[at] : FrameClock.DefaultFps;

        DialogResult = true;
    }
}
