// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>What is drawn, over every screen there is.</summary>
internal sealed class MarksLayer : IMarks
{
    private readonly List<DrawWindow> _windows;

    internal MarksLayer(IReadOnlyList<ScreenInfo> screens, Stage stage)
    {
        _windows = [.. screens.Select(screen => new DrawWindow(screen, stage))];
        foreach (var window in _windows) window.Show();
    }

    internal IReadOnlyList<DrawWindow> Windows => _windows;

    public void Use(Tool tool)
    {
        foreach (var window in _windows) window.Use(tool);
    }

    public void See(ScreenRect screen, View view) => _windows.Find(w => w.Screen.Bounds == screen)?.See(view);

    public void Refresh()
    {
        foreach (var window in _windows) window.Refresh();
    }

    public void Raise()
    {
        foreach (var window in _windows) Order.Raise(window);
    }

    public void Veil(bool on)
    {
        foreach (var window in _windows) Order.Veil(window, on);
    }

    public void Dispose()
    {
        foreach (var window in _windows) window.Close();
        _windows.Clear();
    }
}

/// <summary>What Windows, and not WPF, does with a WPF window.</summary>
internal static class Order
{
    private const uint InPlace = NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate;

    internal static IntPtr HandleOf(Window window) => new WindowInteropHelper(window).Handle;

    internal static void Raise(Window window) =>
        NativeMethods.SetWindowPos(HandleOf(window), NativeMethods.Topmost, 0, 0, 0, 0, InPlace | NativeMethods.SwpNoOwner);

    internal static void Veil(Window window, bool on) => NativeMethods.SetWindowPos(
        HandleOf(window), IntPtr.Zero, 0, 0, 0, 0, InPlace | NativeMethods.SwpNoZOrder | (on ? NativeMethods.SwpHide : NativeMethods.SwpShow));

    /// <summary>
    /// Never takes the keyboard, not when it appears and not when it is clicked, touched or
    /// written on, so whoever is typing goes on typing in the window underneath.
    /// </summary>
    internal static void Float(Window window, bool clicksGoThrough = false)
    {
        var handle = HandleOf(window);
        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle) | NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow;
        _ = NativeMethods.SetWindowLong(
            handle, NativeMethods.GwlExStyle, clicksGoThrough ? style | NativeMethods.WsExTransparent : style & ~NativeMethods.WsExTransparent);
        NativeMethods.NotAFullScreenProgram(handle);
        HwndSource.FromHwnd(handle)?.AddHook(Refuse);
    }

    private static IntPtr Refuse(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int pointerActivate = 0x024B;
        if (message is not (NativeMethods.WmMouseActivate or pointerActivate)) return IntPtr.Zero;
        handled = true;
        return NativeMethods.DoNotActivate;
    }

    internal static void LetClicksThrough(Window window, bool on)
    {
        var handle = HandleOf(window);
        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        var wanted = on ? style | NativeMethods.WsExTransparent : style & ~NativeMethods.WsExTransparent;
        if (wanted != style) _ = NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, wanted);
    }
}

/// <summary>
/// One screen's worth of what is drawn, and the pen that draws it.
///
/// Everything is kept in desktop pixels and turned into what WPF wants by one transform, which
/// holds the screen's scale and how far it is zoomed in. So the same drawing is right on a
/// screen at 100 % and on one at 150 %, zoomed in or not.
/// </summary>
internal sealed class DrawWindow : Window
{
    /// <summary>All but clear. Quite clear, and Windows would send the click to what is underneath.</summary>
    private static readonly SolidColorBrush Catching = Frozen(Color.FromArgb(1, 0, 0, 0));

    private readonly Stage _stage;
    private readonly Canvas _surface = new() { ClipToBounds = true };
    private readonly Paper _paper = new() { IsHitTestVisible = false };
    private readonly Dictionary<Mark, DrawingVisual> _pictures = new(ReferenceEqualityComparer.Instance);

    private Tool _tool;
    private double _scale;

    // The line being drawn.
    private readonly List<Point> _points = [];
    private readonly List<Point> _piece = [];
    private DrawingVisual? _wet;
    private StylusDevice? _pen;
    private bool _drawing;

    private TextBox? _entry;
    private Point _entryAt;
    private IntPtr _hadKeyboard;

    internal DrawWindow(ScreenInfo screen, Stage stage)
    {
        Screen = screen;
        _stage = stage;
        _scale = screen.Scale;
        View = View.Whole(screen.Bounds);
        _paper.All.Transform = new MatrixTransform(View.ToUnits(_scale));

        Title = Tr("Islet: drawing on the screen");
        AutomationProperties.SetName(this, Title);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (screen.Bounds.Left, screen.Bounds.Top, 100, 100);

        // A long press, a flick and the ripple under a finger are for buttons. In a drawing they
        // hold back the line or show on top of it.
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);

        _surface.Children.Add(_paper);
        Content = _surface;

        SourceInitialized += (_, _) =>
        {
            Order.Float(this, clicksGoThrough: _tool == Tool.Mouse);
            Cover();
        };

        // Windows proposes a size of its own for another scale. The screen is the size it is.
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Render, Cover);
    }

    internal ScreenInfo Screen { get; }

    internal View View { get; private set; }

    /// <summary>The marks that are drawn at this moment, for the checks.</summary>
    internal int Drawn => _paper.Kept.Children.Count;

    internal bool IsWriting => _entry is not null;

    private void Cover()
    {
        var bounds = Screen.Bounds;
        NativeMethods.SetWindowPos(
            Order.HandleOf(this), IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            NativeMethods.SwpNoActivate | NativeMethods.SwpNoZOrder);
        _scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        See(View);
    }

    internal void Use(Tool tool)
    {
        if (tool == _tool && Background is null == (tool == Tool.Mouse)) return;
        Finish(keep: true);
        FinishWriting(keep: true);
        _tool = tool;

        Background = tool == Tool.Mouse ? null : Catching;
        Cursor = tool switch
        {
            Tool.Pen or Tool.Highlighter => Cursors.Pen,
            Tool.Text => Cursors.IBeam,
            Tool.Mouse => Cursors.Arrow,
            _ => Cursors.Cross,
        };
        if (Order.HandleOf(this) != IntPtr.Zero) Order.LetClicksThrough(this, tool == Tool.Mouse);
    }

    internal void See(View view)
    {
        View = view;
        _paper.All.Transform = new MatrixTransform(view.ToUnits(_scale));
    }

    /// <summary>Draws what is new and takes away what is gone, and touches nothing else.</summary>
    internal void Refresh()
    {
        var marks = _stage.Sketch.Marks;
        var wanted = new HashSet<Mark>(marks, ReferenceEqualityComparer.Instance);
        foreach (var gone in _pictures.Keys.Where(m => !wanted.Contains(m)).ToList())
        {
            _paper.Kept.Children.Remove(_pictures[gone]);
            _pictures.Remove(gone);
        }

        foreach (var mark in marks)
        {
            if (_pictures.ContainsKey(mark)) continue;
            var picture = Ink.Picture(mark);
            _pictures[mark] = picture;
            _paper.Kept.Children.Add(picture);
        }
    }

    // ---- the pointer ----

    /// <summary>From WPF's units in this window.</summary>
    private Point OnDesktop(Point at) => View.ToDesktop(
        Screen.Bounds, Screen.Bounds.Left + (at.X * _scale), Screen.Bounds.Top + (at.Y * _scale));

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);

        // Windows sends a mouse along with every pen and finger, and the line would be drawn twice.
        if (e.StylusDevice is not null || Within(e.OriginalSource)) return;
        e.Handled = true;
        if (Begin(e.GetPosition(this)) && _drawing) CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_drawing || _pen is not null || e.StylusDevice is not null) return;

        // All the places it has been since the last time, not only where it is now. A quick
        // circle is round because of them.
        var places = new Point[64];
        var count = Mouse.GetIntermediatePoints(this, places);
        if (count > 0) Continue(places.Take(count));
        else Continue([e.GetPosition(this)]);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_drawing || _pen is not null) return;
        Finish(keep: true);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_pen is null) Finish(keep: true);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!_drawing) _stage.Turn(e.Delta);
    }

    protected override void OnStylusDown(StylusDownEventArgs e)
    {
        base.OnStylusDown(e);
        if (Within(e.OriginalSource)) return;
        e.Handled = true;

        // One at a time: the side of a hand on the screen is not a second pen.
        if (_drawing || _pen is not null) return;
        if (!Begin(e.GetPosition(this)) || !_drawing) return;
        _pen = e.StylusDevice;
        CaptureStylus();
    }

    protected override void OnStylusMove(StylusEventArgs e)
    {
        base.OnStylusMove(e);
        if (_pen is null || e.StylusDevice != _pen) return;
        e.Handled = true;
        Continue(e.GetStylusPoints(this).Select(p => p.ToPoint()));
    }

    protected override void OnStylusUp(StylusEventArgs e)
    {
        base.OnStylusUp(e);
        if (_pen is null || e.StylusDevice != _pen) return;
        e.Handled = true;
        Finish(keep: true);
        ReleaseStylusCapture();
    }

    protected override void OnLostStylusCapture(StylusEventArgs e)
    {
        base.OnLostStylusCapture(e);
        if (_pen is not null) Finish(keep: true);
    }

    private bool Within(object source) => _entry is { } entry && source is DependencyObject thing && (thing == entry || entry.IsAncestorOf(thing));

    // ---- a line ----

    /// <summary>In WPF's units in this window, like the two after it.</summary>
    internal bool Begin(Point at)
    {
        if (_tool == Tool.Mouse) return false;

        // A click beside what is being written ends it, and does nothing else.
        if (_entry is not null)
        {
            FinishWriting(keep: true);
            return true;
        }

        if (_tool == Tool.Text)
        {
            Write(at);
            return true;
        }

        _drawing = true;
        _points.Clear();
        _piece.Clear();
        _paper.Wet.Children.Clear();
        _paper.Wet.Opacity = _tool == Tool.Highlighter ? Ink.HighlighterOpacity : 1;
        _wet = new DrawingVisual();
        _paper.Wet.Children.Add(_wet);
        Continue([at]);
        return true;
    }

    internal void Continue(IEnumerable<Point> places)
    {
        if (!_drawing) return;
        var before = _points.Count;
        foreach (var place in places)
        {
            var point = OnDesktop(place);
            if (_points.Count > 0 && (point - _points[^1]).LengthSquared < 1) continue;
            _points.Add(point);
            _piece.Add(point);
        }

        if (_points.Count == before) return;
        var (colour, weight) = (_stage.Options.Ink, _stage.Options.Weight);

        if (_tool is Tool.Arrow or Tool.Box)
        {
            using var shape = _wet!.RenderOpen();
            Ink.Draw(shape, new Mark(_tool, [_points[0], _points[^1]], colour, weight));
            return;
        }

        using (var dc = _wet!.RenderOpen())
            Ink.DrawLine(dc, [.. _piece], new SolidColorBrush(colour), Ink.WidthOf(_tool, weight));
        if (_piece.Count < Ink.Piece) return;

        // This piece is done. The next one begins where it ends.
        _piece.RemoveRange(0, _piece.Count - 1);
        _wet = new DrawingVisual();
        _paper.Wet.Children.Add(_wet);
    }

    internal void Finish(bool keep)
    {
        if (!_drawing) return;
        _drawing = false;
        _pen = null;
        _paper.Wet.Children.Clear();
        _wet = null;
        if (!keep || _points.Count == 0) return;
        IReadOnlyList<Point> points = _tool is Tool.Arrow or Tool.Box ? [_points[0], _points[^1]] : [.. _points];
        _stage.Add(new Mark(_tool, points, _stage.Options.Ink, _stage.Options.Weight));
    }

    // ---- text ----

    /// <summary>
    /// The one thing here that has to have the keyboard. It is taken when somebody clicks to
    /// write, and goes back to the window it came from afterwards.
    /// </summary>
    private void Write(Point at)
    {
        _entryAt = OnDesktop(at);
        var size = Ink.LetterSize(_stage.Options.Weight) * View.Level / _scale;
        var ink = Frozen(_stage.Options.Ink);
        var entry = new TextBox
        {
            FontFamily = new FontFamily("Segoe UI, Nirmala UI"),
            FontWeight = FontWeights.SemiBold,
            FontSize = size,
            Foreground = ink,
            CaretBrush = ink,

            // Behind the letters while they are written, so that they can be read over anything.
            Background = Ink.Opposite(_stage.Options.Ink) == Brushes.Black ? Frozen(Color.FromArgb(0xD8, 0x16, 0x15, 0x1B)) : Frozen(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinWidth = size * 4,
            AcceptsReturn = false,
            MaxLength = 400,
        };
        AutomationProperties.SetName(entry, Tr("Text to write on the screen"));
        AutomationProperties.SetHelpText(entry, Tr("Enter puts it on the screen. Shift and Enter starts a new line."));
        entry.PreviewKeyDown += OnEntryKey;
        Canvas.SetLeft(entry, at.X);
        Canvas.SetTop(entry, at.Y);
        _surface.Children.Add(entry);
        _entry = entry;

        _hadKeyboard = NativeMethods.GetForegroundWindow();
        Activate();
        entry.Focus();
        Keyboard.Focus(entry);
    }

    private void OnEntryKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            var at = _entry!.CaretIndex;
            _entry.Text = _entry.Text.Insert(at, "\n");
            _entry.CaretIndex = at + 1;
            return;
        }

        FinishWriting(keep: true);
    }

    private void FinishWriting(bool keep)
    {
        if (_entry is not { } entry) return;
        _entry = null;
        _surface.Children.Remove(entry);

        var had = _hadKeyboard;
        _hadKeyboard = IntPtr.Zero;
        if (had != IntPtr.Zero && NativeMethods.GetForegroundWindow() == Order.HandleOf(this)) NativeMethods.SetForegroundWindow(had);

        if (keep) _stage.Add(new Mark(Tool.Text, [_entryAt], _stage.Options.Ink, _stage.Options.Weight, entry.Text.TrimEnd()));
    }

    protected override void OnClosed(EventArgs e)
    {
        Finish(keep: false);
        FinishWriting(keep: false);
        base.OnClosed(e);
    }

    private static SolidColorBrush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    /// <summary>Holds the drawings: what is there, and what is being drawn on top of it.</summary>
    private sealed class Paper : FrameworkElement
    {
        internal Paper()
        {
            All.Children.Add(Kept);
            All.Children.Add(Wet);
            AddVisualChild(All);
        }

        internal ContainerVisual All { get; } = new();

        internal ContainerVisual Kept { get; } = new();

        internal ContainerVisual Wet { get; } = new();

        protected override int VisualChildrenCount => 1;

        protected override Visual GetVisualChild(int index) => All;
    }
}
