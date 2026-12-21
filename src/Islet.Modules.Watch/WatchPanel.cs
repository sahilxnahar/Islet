// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Watch;

/// <summary>
/// What the island shows: a caption, and a live picture of someone else's window.
///
/// Built in code rather than XAML, the same as the Display module's settings page
/// and for the same reason — it is one small tree with real logic in it, and the
/// logic is easier to follow next to the thing it drives than split across two files
/// and a pack URI.
///
/// Sized in advance rather than by its content. The island animates its own height
/// when it opens and has to know the final number before the animation starts, so
/// the viewport is a fixed box and the picture is letterboxed inside it. A panel
/// that resized itself to each new region would make the island jump every time a
/// watch was switched.
/// </summary>
internal sealed class WatchPanel : UserControl
{
    /// <summary>
    /// The island is 440 wide with a 26-pixel margin each side, which leaves this.
    /// Hard-coded because the island's own layout is, and a panel that measured it
    /// would be measuring a value mid-animation.
    /// </summary>
    internal const double ViewportWidth = 388;

    internal const double ViewportHeight = 112;

    /// <summary>The caption line, the gap, and the viewport.</summary>
    internal const double TotalHeight = ViewportHeight + 22;

    private readonly TextBlock _caption;
    private readonly TextBlock _status;
    private readonly Image _image;
    private readonly TextBlock _message;
    private readonly Border _frame;

    private WriteableBitmap? _bitmap;
    private int _bitmapWidth;
    private int _bitmapHeight;

    public WatchPanel()
    {
        _caption = new TextBlock
        {
            FontSize = TypeScale.Caption,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _caption.SetResourceReference(TextBlock.ForegroundProperty, "GlassMuted");

        _status = new TextBlock
        {
            FontSize = TypeScale.Caption,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "GlassFaint");

        _image = new Image
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.Fill,
            SnapsToDevicePixels = true,
        };

        // Linear, not the high-quality filter. The region is redrawn several times a
        // second for as long as the watch is up, and Fant costs several times more
        // for a difference that is hard to see on a picture this small.
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.Linear);

        _message = new TextBlock
        {
            FontSize = TypeScale.Caption,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 0, 16, 0),
        };
        _message.SetResourceReference(TextBlock.ForegroundProperty, "GlassMuted");

        var viewport = new Grid { Height = ViewportHeight };
        viewport.Children.Add(_image);
        viewport.Children.Add(_message);

        _frame = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2),
            ClipToBounds = true,
            Child = viewport,
        };
        _frame.SetResourceReference(Border.BackgroundProperty, "GlassTrack");
        _frame.SetResourceReference(Border.BorderBrushProperty, "GlassLine");

        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(_caption);
        Grid.SetColumn(_status, 1);
        header.Children.Add(_status);

        var root = new StackPanel();
        root.Children.Add(header);
        root.Children.Add(_frame);

        Content = root;
        Height = TotalHeight;
        IsHitTestVisible = false;
    }

    /// <summary>The name of the watch, on the left of the caption line.</summary>
    public void SetCaption(string name) => _caption.Text = name;

    /// <summary>
    /// What is going on, in the few words that fit on the right of the caption line.
    /// The colour carries the rest: muted for waiting, accent for live, red for gone.
    /// </summary>
    public void SetStatus(string text, string brushKey)
    {
        _status.Text = text;
        _status.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
    }

    /// <summary>
    /// Replaces the picture with a sentence. Used when there is nothing to draw —
    /// the window has not turned up yet, or it has closed.
    ///
    /// Showing a message rather than keeping the last frame is the point. A frozen
    /// picture of a build log is indistinguishable from a build that has stopped
    /// moving, and the whole value of the thing is that you can trust what it shows.
    /// </summary>
    public void ShowMessage(string text)
    {
        _message.Text = text;
        _message.Visibility = Visibility.Visible;
        _image.Visibility = Visibility.Collapsed;

        // Let go of the bitmap too. A region of 800 by 400 is well over a megabyte,
        // and a watch whose window closed in the morning should not still be holding
        // it in the afternoon.
        _image.Source = null;
        _bitmap = null;
        _bitmapWidth = 0;
        _bitmapHeight = 0;
    }

    /// <summary>
    /// Draws a frame. Call on the UI thread, with the pixel buffer held under the
    /// grabber's lock — the array is not kept.
    /// </summary>
    public void DrawFrame(byte[] pixels, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(pixels);

        if (width <= 0 || height <= 0) return;

        if (_bitmap is null || _bitmapWidth != width || _bitmapHeight != height)
        {
            // One bitmap for as long as the region's size does not change. The
            // alternative — a BitmapSource per frame — would allocate a megabyte
            // several times a second and leave the collector to catch up.
            _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            _bitmapWidth = width;
            _bitmapHeight = height;
            _image.Source = _bitmap;

            var (fitWidth, fitHeight) = Scaling.FitInto(width, height, ViewportWidth, ViewportHeight);
            _image.Width = fitWidth;
            _image.Height = fitHeight;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, Scaling.Stride(width), 0);

        if (_image.Visibility == Visibility.Visible) return;

        _image.Visibility = Visibility.Visible;
        _message.Visibility = Visibility.Collapsed;
    }
}
