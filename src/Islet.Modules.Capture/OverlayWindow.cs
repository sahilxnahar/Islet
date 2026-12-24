// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>
/// One screen, frozen. There is a window for each, because WPF gives a window one scaling
/// and two screens may have two.
/// </summary>
internal sealed class OverlayWindow : Window
{
    private readonly CaptureSession _session;
    private readonly FrozenScreen _screen;
    private readonly ICaptureActions _actions;
    private readonly OverlaySurface _surface;
    private readonly Canvas _over = new();
    private readonly Border _hint;
    private readonly TextBlock _hintDetail;

    private CaptureBar? _bar;
    private TextBox? _entry;
    private (int X, int Y) _entryAt;

    internal OverlayWindow(CaptureSession session, FrozenScreen screen, ICaptureActions actions, Func<ColourFormat> colourFormat)
    {
        _session = session;
        _screen = screen;
        _actions = actions;

        Title = "Islet: " + Purpose(session);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Look.Dress(this);
        Background = Brushes.Black;

        // Whole pixels are looked after by the surface. Rounding here would move the picture.
        UseLayoutRounding = false;

        var picture = new Image { Source = screen.Picture, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);
        AutomationProperties.SetName(picture, "The screen as it was");

        _surface = new OverlaySurface(session, screen, colourFormat) { Cursor = Cursors.Cross };
        _surface.MouseMove += OnMove;
        _surface.MouseLeftButtonDown += OnDown;
        _surface.MouseLeftButtonUp += OnUp;
        _surface.MouseRightButtonUp += (_, _) =>
        {
            if (!_session.IsSettled) _actions.Leave();
        };

        var words = new StackPanel { MaxWidth = 720 };
        words.Children.Add(Look.Spoken(Instructions(session), "Ink"));
        _hintDetail = Look.Spoken(string.Empty, "Muted", TypeScale.Caption);
        _hintDetail.TextAlignment = TextAlignment.Center;
        words.Children.Add(_hintDetail);
        _hint = Look.Panel(words);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Top;
        _hint.Margin = new Thickness(0, Space.Xl, 0, Space.Xl);
        _hint.IsHitTestVisible = false;

        var root = new Grid();
        root.Children.Add(picture);
        root.Children.Add(_surface);
        root.Children.Add(_hint);
        root.Children.Add(_over);
        Content = root;

        SourceInitialized += (_, _) => Cover();
        Loaded += (_, _) =>
        {
            Cover();
            _surface.Rescale(VisualTreeHelper.GetDpi(this).DpiScaleX);
            Refresh();
        };

        // The scaling of a new window is the main screen's until it is on its own one, and
        // WPF then resizes it to suit. It has to be put back over the whole screen after that.
        DpiChanged += (_, e) =>
        {
            _surface.Rescale(e.NewDpi.DpiScaleX);
            Dispatcher.BeginInvoke(() =>
            {
                Cover();
                Refresh();
            });
        };

        _session.Changed += Refresh;
        _session.TextWanted += OnTextWanted;
        Closed += (_, _) =>
        {
            _session.Changed -= Refresh;
            _session.TextWanted -= OnTextWanted;
        };
    }

    internal FrozenScreen Screen => _screen;

    internal CaptureBar? Bar => _bar;

    internal OverlaySurface Surface => _surface;

    private void Cover()
    {
        var bounds = _screen.Bounds;
        NativeMethods.SetWindowPos(
            new WindowInteropHelper(this).Handle, IntPtr.Zero,
            bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
    }

    private static string Purpose(CaptureSession session) => session.Tool switch
    {
        CaptureTool.Text => "copy text from the screen",
        CaptureTool.Colour => "pick a colour",
        CaptureTool.QrCode => "read a QR code",
        CaptureTool.Recording => "choose what to record",
        _ => "take a screenshot",
    };

    private static string Instructions(CaptureSession session)
    {
        if (session.Tool == CaptureTool.Colour)
            return "Click to copy a colour. Arrow keys move one pixel, Enter copies, Esc leaves.";
        if (session.Aim == CaptureAim.Window)
            return "Click a window. Tab goes through them, Enter takes one, Esc leaves.";

        var what = session.Tool switch
        {
            CaptureTool.Text => "Drag over the text.",
            CaptureTool.QrCode => "Drag over the QR code.",
            CaptureTool.Recording => "Drag over what is to be recorded.",
            _ => "Drag an area.",
        };
        return what + " Arrow keys move it, with Shift they resize it, Enter takes it. Esc leaves.";
    }

    // ---- what is shown ----

    private void Refresh()
    {
        _surface.InvalidateVisual();

        var home = _session.Screen == _screen;
        _hint.Visibility = home && !_session.IsSettled && !_session.IsDragging ? Visibility.Visible : Visibility.Collapsed;
        if (_hint.Visibility == Visibility.Visible)
        {
            var detail = Detail();
            _hintDetail.Visibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Look.Say(_hintDetail, detail);

            // At the other end of the screen from the pointer, and from the magnifier with it.
            _hint.VerticalAlignment = _session.Y < _screen.Bounds.Top + (_screen.Bounds.Height / 3)
                ? VerticalAlignment.Bottom
                : VerticalAlignment.Top;
        }

        if (_session.Tool != CaptureTool.Screenshot) return;

        var area = _session.Area;
        var hasBar = _session.IsSettled && !area.IsEmpty() &&
                     _session.Screens.At(area.Right - 1, area.Bottom - 1) == _screen;

        if (!hasBar)
        {
            if (_bar is not null) _bar.Visibility = Visibility.Collapsed;
            return;
        }

        if (_bar is null)
        {
            _bar = new CaptureBar(_session, _actions) { MaxWidth = Math.Max(200, (_screen.Bounds.Width / _surface.Map.Scale) - (2 * Space.Sm)) };
            _over.Children.Add(_bar);
        }

        // Out of the way while something is being dragged, but still there to go back to.
        _bar.Visibility = _session.IsDragging ? Visibility.Hidden : Visibility.Visible;
        _bar.Refresh();
        PlaceBar(area);
    }

    private void PlaceBar(ScreenRect area)
    {
        var scale = _surface.Map.Scale;
        _bar!.Measure(new Size(_bar.MaxWidth, double.PositiveInfinity));
        var width = (int)Math.Ceiling(_bar.DesiredSize.Width * scale);
        var height = (int)Math.Ceiling(_bar.DesiredSize.Height * scale);
        var (x, y) = SelectionMath.Beside(area.Within(_screen.Bounds), _screen.Bounds, width, height, (int)Math.Round(Space.Sm * scale));
        var (left, top) = _surface.Map.ToUnits(x, y);
        Canvas.SetLeft(_bar, left);
        Canvas.SetTop(_bar, top);
    }

    private string Detail()
    {
        if (_session.Tool == CaptureTool.Colour) return string.Empty;
        if (_session.Aim == CaptureAim.Window)
            return _session.Hovered is { } window ? WindowBoxes.TitleOf(window.Handle) : "No window here";

        var area = _session.Area;
        return area.IsEmpty()
            ? "Enter now takes this whole screen."
            : string.Create(CultureInfo.CurrentCulture, $"{OverlaySurface.Size(area)} at {area.Left}, {area.Top}");
    }

    internal void Say(string message) => _bar?.Say(message);

    // ---- the mouse ----

    private int Reach => (int)Math.Round(8 * _surface.Map.Scale);

    private (int X, int Y) At(MouseEventArgs e)
    {
        var at = e.GetPosition(_surface);
        return _surface.Map.ToDesktop(at.X, at.Y);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        var (x, y) = At(e);
        if (_session.IsSettled && !_session.IsDragging)
        {
            _surface.Cursor = _session.Drawing.Kind switch
            {
                MarkKind.None => CursorFor(SelectionMath.GripAt(_session.Area, x, y, Reach)),
                MarkKind.Text => Cursors.IBeam,
                _ => Cursors.Cross,
            };

            // Nothing drawn depends on it.
            return;
        }

        _session.PointerMoved(x, y);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsActive) Activate();
        CommitText();

        var (x, y) = At(e);

        // Held, so that a drag goes on across the edge of this screen.
        _surface.CaptureMouse();
        _session.PointerDown(x, y, Reach);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        var (x, y) = At(e);
        _surface.ReleaseMouseCapture();
        _session.PointerUp(x, y);
    }

    private static Cursor CursorFor(Grip grip) => grip switch
    {
        Grip.Inside => Cursors.SizeAll,
        Grip.Left or Grip.Right => Cursors.SizeWE,
        Grip.Top or Grip.Bottom => Cursors.SizeNS,
        Grip.TopLeft or Grip.BottomRight => Cursors.SizeNWSE,
        Grip.TopRight or Grip.BottomLeft => Cursors.SizeNESW,
        _ => Cursors.Cross,
    };

    // ---- the keyboard ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled) e.Handled = Press(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement);
    }

    /// <summary>True if the key was for the overlay and nothing else should have it.</summary>
    internal bool Press(Key key, ModifierKeys held, IInputElement? focused)
    {
        var shift = held.HasFlag(ModifierKeys.Shift);
        var control = held.HasFlag(ModifierKeys.Control);

        if (_entry is not null)
        {
            if (key == Key.Escape) CancelText();
            else if (key == Key.Enter && !shift) CommitText();
            else return false;
            return true;
        }

        // An open list has its own use for these keys, Escape included.
        if (focused is ComboBoxItem or ComboBox { IsDropDownOpen: true }) return false;

        switch (key)
        {
            case Key.Escape:
                _actions.Leave();
                return true;

            case Key.Left or Key.Right or Key.Up or Key.Down when focused is not ComboBox:
                var by = control ? 10 : 1;
                _session.Step(
                    key == Key.Left ? -by : key == Key.Right ? by : 0,
                    key == Key.Up ? -by : key == Key.Down ? by : 0,
                    shift);
                return true;

            case Key.Tab when !_session.IsSettled:
                if (_session.Aim == CaptureAim.Window) _session.NextWindow(shift ? -1 : 1);
                return true;

            case Key.Enter when !_session.IsSettled:
                _session.Confirm();
                return true;

            // On a button, Enter is that button's.
            case Key.Enter when focused is not ButtonBase and not ComboBox && _bar is not null:
            case Key.C when control && _bar is not null:
                _actions.Copy();
                return true;

            case Key.S when control && _bar is not null:
                _actions.Save();
                return true;

            case Key.Y when control:
            case Key.Z when control && shift:
                _session.Drawing.Redo();
                _session.Redraw();
                return true;

            case Key.Z when control:
                _session.Drawing.Undo();
                _session.Redraw();
                return true;

            default:
                return false;
        }
    }

    // ---- writing on the picture ----

    private void OnTextWanted(int x, int y)
    {
        if (!_screen.Bounds.Contains(x, y)) return;

        CommitText();
        _entryAt = (x, y);
        var scale = _surface.Map.Scale;

        _entry = new TextBox
        {
            AcceptsReturn = true,
            MinWidth = 120,
            FontFamily = new FontFamily("Segoe UI"),
            FontWeight = FontWeights.SemiBold,
            FontSize = MarkPainter.LetterSize(_session.Drawing.Weight * _screen.Scale) / scale,
            Foreground = new SolidColorBrush(_session.Drawing.Colour),
            CaretBrush = new SolidColorBrush(_session.Drawing.Colour),
            Background = MarkPainter.Opposite(_session.Drawing.Colour),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Padding = default,
        };
        AutomationProperties.SetName(_entry, "Text to write on the picture. Enter puts it there, Shift and Enter starts a new line.");
        _entry.LostKeyboardFocus += OnEntryLeft;

        // The box has a border and a margin of its own before its first letter.
        var (left, top) = _surface.Map.ToUnits(x, y);
        Canvas.SetLeft(_entry, left - 3);
        Canvas.SetTop(_entry, top - 1);
        _over.Children.Add(_entry);

        // Not yet: this is still the click, and the click would take the keyboard back.
        Dispatcher.BeginInvoke(() => _entry?.Focus());
    }

    private void OnEntryLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Another program coming to the front is not the end of a sentence.
        if (e.NewFocus is not null) CommitText();
    }

    internal TextBox? Entry => _entry;

    internal void CommitText()
    {
        if (_entry is not { } entry) return;
        CancelText();
        _session.Drawing.AddText(_entryAt.X, _entryAt.Y, entry.Text, _screen.Scale);
        _session.Redraw();
    }

    private void CancelText()
    {
        if (_entry is not { } entry) return;
        _entry = null;
        entry.LostKeyboardFocus -= OnEntryLeft;
        _over.Children.Remove(entry);
        Focus();
    }
}
