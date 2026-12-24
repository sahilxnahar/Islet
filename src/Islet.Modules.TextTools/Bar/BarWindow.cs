// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.TextTools;

/// <summary>
/// Draws the bar. It never takes the keyboard, not when it appears and not when it is
/// clicked, so the text beside it stays selected.
/// </summary>
internal sealed partial class BarWindow : Window
{
    private const double Side = 36;

    private readonly BarControl _bar;
    private readonly StackPanel _panel = new();
    private readonly List<Border> _frames = [];
    private readonly Border _all;
    private TextBlock? _caption;
    private (int X, int Y) _mouse;
    private IReadOnlyList<ScreenRect> _where = [];
    private ScreenInfo? _screen;
    private long _spot, _size;

    internal BarWindow(BarControl bar)
    {
        _bar = bar;
        Title = Tr("Islet: actions for the selected text");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = TypeScale.Body;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        _all = new Border { Child = _panel, Padding = new Thickness(6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        _all.SetResourceReference(Border.BackgroundProperty, "Bg");
        _all.SetResourceReference(Border.BorderBrushProperty, "LineHi");
        _all.SetResourceReference(TextElement.ForegroundProperty, "InkSoft");
        Content = _all;

        MouseEnter += (_, _) => _bar.Stay();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            _ = SetWindowLong(handle, ExStyle, GetWindowLong(handle, ExStyle) | NoActivate | ToolWindow);

            HwndSource.FromHwnd(handle)!.AddHook(Hear);

            // To its screen first, because the screen decides the scale.
            if (_screen is not null) Screens.MoveWindowTo(handle, _screen);
            Place();
        };
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Draw();
    }

    /// <summary>
    /// The style alone was not enough: a click on a button still brought the bar to the front,
    /// and the text beside it was no longer the text in front.
    /// </summary>
    private static IntPtr Hear(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != MouseActivate) return IntPtr.Zero;
        handled = true;
        return DoNotActivate;
    }

    /// <summary>In the pixels of the screen. Read by the thread that hears the mouse.</summary>
    internal ScreenRect Covers
    {
        get
        {
            var (spot, size) = (Volatile.Read(ref _spot), Volatile.Read(ref _size));
            var (x, y) = ((int)(spot >> 32), (int)spot);
            return new ScreenRect(x, y, x + (int)(size >> 32), y + (int)size);
        }
    }

    internal IReadOnlyList<Border> Frames => _frames;

    internal void PlaceBy(IReadOnlyList<ScreenRect> where, (int X, int Y) mouse)
    {
        (_where, _mouse) = (where, mouse);
        _screen = Placement.ScreenFor(where, Screens.All(), mouse);
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (_screen is null || ActualHeight <= 0 || handle == IntPtr.Zero) return;

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var (width, height) = ((int)Math.Ceiling(ActualWidth * scale), (int)Math.Ceiling(ActualHeight * scale));
        var (x, y) = Placement.Spot(_where, _screen.WorkArea, _mouse, width, height, (int)Math.Round(Space.Sm * scale));
        Volatile.Write(ref _size, ((long)width << 32) | (uint)height);
        Volatile.Write(ref _spot, ((long)x << 32) | (uint)y);
        SetWindowPos(handle, TopMost, x, y, 0, 0, NoSize | NoActivateOnMove);
    }

    internal void Draw()
    {
        _panel.Children.Clear();
        _frames.Clear();
        _caption = null;
        if (_bar.Stage == BarStage.Choosing) Choosing();
        else if (_bar.Stage == BarStage.Telling) Telling();
        Mark();
    }

    private void Choosing()
    {
        for (var first = 0; first < _bar.Items.Count; first += BarControl.PerRow)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (var at = first; at < Math.Min(first + BarControl.PerRow, _bar.Items.Count); at++)
            {
                var item = _bar.Items[at];
                var sign = new TextBlock
                {
                    Text = item.Sign,
                    FontSize = item.IsGlyph ? 16 : TypeScale.Body,
                    FontWeight = item.IsGlyph ? FontWeights.Normal : FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                if (item.IsGlyph) sign.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
                sign.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                row.Children.Add(Button(at, sign, new Thickness(0), Side));
            }

            _panel.Children.Add(row);
        }

        _caption = Look.Text("", "InkSoft", TypeScale.Caption);
        _caption.Margin = new Thickness(Space.Sm, Space.Xs, Space.Sm, 2);
        _panel.Children.Add(_caption);
    }

    private void Telling()
    {
        _panel.Children.Add(new Border { Width = 320 });
        // Not translated: these are the names of colours in the theme.
        var title = Look.Text(_bar.Title, _bar.IsTrouble ? "Warn" : "Ink");
        title.Margin = new Thickness(Space.Sm, Space.Xs, Space.Sm, 0);
        AutomationProperties.SetName(title, _bar.Detail.Length is > 0 and < 200 ? $"{_bar.Title}. {_bar.Detail}" : _bar.Title);
        _panel.Children.Add(title);

        if (_bar.Detail.Length > 0)
        {
            var detail = Look.Text(_bar.Detail, "InkSoft");
            detail.MaxWidth = 304;
            detail.HorizontalAlignment = HorizontalAlignment.Left;
            _panel.Children.Add(new ScrollViewer
            {
                Content = detail,
                MaxHeight = 180,
                Margin = new Thickness(Space.Sm, Space.Xs, Space.Sm, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
            });
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Space.Xs, Space.Sm, 0, 2) };
        for (var at = 0; at < _bar.Items.Count; at++)
        {
            var words = Look.Text(_bar.Items[at].Name);
            row.Children.Add(Button(at, words, new Thickness(Space.Md, 0, Space.Md, 0), double.NaN));
        }

        _panel.Children.Add(row);

        // Whoever listens instead of looking has to be told that it is there.
        Dispatcher.BeginInvoke(() => Look.Announce(title, AutomationLiveSetting.Assertive));
    }

    /// <summary>In a frame that shows which one the keys are at.</summary>
    private Border Button(int at, UIElement inside, Thickness padding, double width)
    {
        var button = new Button
        {
            Content = inside,
            Style = Look.Find("GhostButton"),
            Focusable = false,
            Padding = padding,
            Width = width,
            Height = 32,
            MinWidth = 0,
            MinHeight = 0,
        };
        AutomationProperties.SetName(button, _bar.Items[at].Name);
        button.Click += (_, _) => _bar.Do(at);
        button.MouseEnter += (_, _) => _bar.Go(at);

        var frame = new Border { Child = button, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Margin = new Thickness(1), BorderBrush = Brushes.Transparent };
        _frames.Add(frame);
        return frame;
    }

    /// <summary>When only the place of the keys has changed.</summary>
    internal void Mark()
    {
        for (var at = 0; at < _frames.Count; at++)
        {
            if (at == _bar.At && (_bar.HasKeys || _bar.Stage == BarStage.Choosing)) _frames[at].SetResourceReference(Border.BorderBrushProperty, _bar.HasKeys ? "Accent" : "Line");
            else _frames[at].BorderBrush = Brushes.Transparent;
        }

        _all.SetResourceReference(Border.BorderBrushProperty, _bar.HasKeys ? "Accent" : "LineHi");
        if (_caption is not null && _bar.At < _bar.Items.Count) Look.Say(_caption, _bar.Items[_bar.At].Name);
    }

    private static readonly IntPtr TopMost = new(-1);
    private const int MouseActivate = 0x0021;
    private const int DoNotActivate = 3;
    private const int ExStyle = -20;
    private const int ToolWindow = 0x00000080;
    private const int NoActivate = 0x08000000;
    private const uint NoSize = 0x0001;
    private const uint NoActivateOnMove = 0x0010;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLong(IntPtr window, int index, int value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
