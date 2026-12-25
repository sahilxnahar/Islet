// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Presenter;

/// <summary>The buttons. Everything on it is also a command, so nothing depends on finding a picture.</summary>
internal sealed partial class ToolbarView : UserControl
{
    private readonly Stage _stage;
    private readonly Dictionary<Tool, ToggleButton> _tools = [];
    private readonly Dictionary<string, ToggleButton> _colours = [];
    private readonly Dictionary<double, ToggleButton> _widths = [];
    private readonly Button _undo;
    private readonly Button _clear;
    private readonly ToggleButton _zoom;
    private readonly ToggleButton _dim;
    private readonly ToggleButton _rings;
    private readonly ToggleButton _keys;

    /// <summary>The buttons are being set to what is, so nothing they say is an order.</summary>
    private bool _refreshing;

    internal ToolbarView(Stage stage)
    {
        _stage = stage;
        InitializeComponent();
        PageText.Translate(this);

        AddTool(Tool.Mouse, "\uE8B0", Tr("Mouse: work with what is underneath, the drawing stays"));
        AddTool(Tool.Pen, "\uE70F", Tr("Pen"));
        AddTool(Tool.Highlighter, "\uE7E6", Tr("Highlighter"));
        AddTool(Tool.Arrow, "\uE8AD", Tr("Arrow"));
        AddTool(Tool.Box, "\uE739", Tr("Box"));
        AddTool(Tool.Text, "\uE8D2", Tr("Text"));

        _undo = Push(Edits, "\uE7A7", Tr("Undo"), stage.Undo);
        _clear = Push(Edits, "\uE74D", Tr("Clear the drawing"), stage.Clear);

        _zoom = Flip("\uE8A3", Tr("Zoom in. Turn the wheel for more or less."), _ => stage.ToggleZoom());
        _dim = Flip("\uE793", Tr("Dim everything but the window in use"), stage.Dim);
        _rings = Flip("\uE7C9", Tr("Ring round the pointer and on clicks"), stage.ShowRings);
        _keys = Flip("\uE765", Tr("Show the shortcut keys I press"), stage.ShowKeys);

        Push(Ends, "\uE70D", Tr("Hide this toolbar. What is on stays on."), () => stage.ShowToolbar(false));
        Push(Ends, "\uE711", Tr("End everything (Escape)"), stage.End);

        foreach (var colour in PresenterOptions.Colours) AddColour(colour, NameOf(colour));
        foreach (var weight in PresenterOptions.Weights) AddWidth(weight);

        // One Tab goes to each group, the arrows go along it.
        foreach (var group in new[] { Tools, Edits, Switches, Ends, Colours, Widths })
        {
            KeyboardNavigation.SetTabNavigation(group, KeyboardNavigationMode.Once);
            KeyboardNavigation.SetDirectionalNavigation(group, KeyboardNavigationMode.Contained);
        }

        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        Refresh();
    }

    internal event Action? Dragged;

    /// <summary>A name appeared beside a button, in a window of its own.</summary>
    internal event Action<ToolTip>? NameShown;

    internal IEnumerable<Control> Buttons =>
        new[] { Tools, Edits, Switches, Ends, Colours, Widths }.SelectMany(p => p.Children.OfType<Control>());

    internal void FocusFirst() => _tools[_stage.Tool].Focus();

    internal void Refresh()
    {
        _refreshing = true;
        try
        {
            var state = _stage.State;
            foreach (var (tool, button) in _tools) button.IsChecked = tool == state.Tool;
            _zoom.IsChecked = state.Zoomed;
            _dim.IsChecked = state.Dimmed;
            _rings.IsChecked = state.Rings;
            _keys.IsChecked = state.Keys;
            _undo.IsEnabled = state.CanUndo;
            _clear.IsEnabled = state.HasMarks;

            Inks.Visibility = state.Tool == Tool.Mouse ? Visibility.Collapsed : Visibility.Visible;
            foreach (var (colour, button) in _colours) button.IsChecked = colour == _stage.Options.Colour;
            foreach (var (weight, button) in _widths) button.IsChecked = weight == _stage.Options.Weight;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private static string NameOf(string colour) => Array.IndexOf(PresenterOptions.Colours, colour) switch
    {
        0 => Tr("Red"),
        1 => Tr("Yellow"),
        2 => Tr("Green"),
        3 => Tr("Blue"),
        4 => Tr("White"),
        _ => Tr("Black"),
    };

    private void AddTool(Tool tool, string glyph, string name) =>
        _tools[tool] = Pick(Tools, "pick", Icon(glyph), name, () => _stage.Use(tool));

    private void AddColour(string colour, string name)
    {
        PresenterOptions.TryColour(colour, out var ink);
        var dot = new Ellipse { Width = 20, Height = 20, Fill = new SolidColorBrush(ink), StrokeThickness = 1 };
        dot.SetResourceReference(Shape.StrokeProperty, "LineHover");
        _colours[colour] = Pick(Colours, "swatch", dot, name, () => _stage.Change(o => o with { Colour = colour }));
    }

    private void AddWidth(double weight)
    {
        var side = 4 + (weight * 1.2);
        var dot = new Ellipse { Width = side, Height = side };
        dot.SetResourceReference(Shape.FillProperty, "Ink");
        var name = weight <= 3 ? Tr("Thin") : weight <= 6 ? Tr("Medium") : Tr("Thick");
        _widths[weight] = Pick(Widths, "swatch", dot, name, () => _stage.Change(o => o with { Weight = weight }));
    }

    /// <summary>One of several. Checked and not Click, which a screen reader does not raise.</summary>
    private RadioButton Pick(StackPanel row, string style, object inside, string name, Action chosen)
    {
        var button = new RadioButton { Content = inside, Style = (Style)Resources[style], GroupName = row.Name };
        Label(button, name);
        button.Checked += (_, _) =>
        {
            if (!_refreshing) chosen();
        };
        row.Children.Add(button);
        return button;
    }

    private ToggleButton Flip(string glyph, string name, Action<bool> flipped)
    {
        var button = new ToggleButton { Content = Icon(glyph), Style = (Style)Resources["pick"] };
        Label(button, name);
        button.Checked += (_, _) => Flipped(true);
        button.Unchecked += (_, _) => Flipped(false);
        Switches.Children.Add(button);
        return button;

        void Flipped(bool on)
        {
            if (_refreshing) return;
            flipped(on);

            // It may not have worked, and then the button must not say that it did.
            Refresh();
        }
    }

    private Button Push(StackPanel row, string glyph, string name, Action pressed)
    {
        var push = new Button { Content = Icon(glyph), Style = (Style)Resources["push"] };
        Label(push, name);
        push.Click += (_, _) => pressed();
        row.Children.Add(push);
        return push;
    }

    /// <summary>Its own font and the button's colour, both of which the app's style for text would change.</summary>
    private static TextBlock Icon(string glyph)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 17 };
        icon.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Foreground)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });
        return icon;
    }

    private void Label(Control button, string name)
    {
        AutomationProperties.SetName(button, name);
        var tip = new ToolTip { Content = name };
        tip.Opened += (_, _) => NameShown?.Invoke(tip);
        button.ToolTip = tip;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (!Grip.IsMouseOver) return;
        e.Handled = true;
        Dragged?.Invoke();
    }
}

/// <summary>
/// The toolbar on the screen. It never takes the keyboard by itself. The shortcut brings the
/// keyboard to it, and brings it back.
/// </summary>
internal sealed class ToolbarWindow : Window, IToolbar
{
    /// <summary>How far above the bottom of the work area there is room for what must not be behind it.</summary>
    internal const double Above = 130;

    /// <summary>Where somebody put the middle of its bottom edge, until Islet is closed.</summary>
    private static Point? _put;

    private readonly Stage _stage;
    private readonly ToolbarView _view;
    private readonly ScreenInfo? _screen;
    private IntPtr _hadKeyboard;

    internal ToolbarWindow(Stage stage, ScreenInfo? screen)
    {
        _stage = stage;
        _screen = screen;
        _view = new ToolbarView(stage);
        _view.Dragged += Drag;
        _view.NameShown += tip =>
        {
            if (PresentationSource.FromVisual(tip) is HwndSource source) LeaveOut(source.Handle);
        };

        Title = Tr("Islet presenter tools");
        AutomationProperties.SetName(this, Title);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontSize = TypeScale.Body;
        Content = _view;

        SourceInitialized += (_, _) =>
        {
            Order.Float(this);
            LeaveOut(Order.HandleOf(this));
            if (_screen is not null) Core.Screens.MoveWindowTo(Order.HandleOf(this), _screen);
        };
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Show();

        // Its size is known before SourceInitialized, which moves it to the corner of its screen.
        Place();
    }

    internal ToolbarView View => _view;

    /// <summary>On the screen, and in no copy of it. Windows 10 before 2004 cannot, and then it is in both.</summary>
    private void LeaveOut(IntPtr handle) =>
        NativeMethods.SetWindowDisplayAffinity(handle, _stage.Options.ToolbarLeftOutOfCaptures ? NativeMethods.AffinityLeftOut : 0);

    /// <summary>In the middle at the bottom, because the island is at the top. Its bottom edge stays where it is.</summary>
    private void Place()
    {
        var handle = Order.HandleOf(this);
        if (handle == IntPtr.Zero || _screen is null || ActualHeight <= 0) return;

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var (width, height) = ((int)(ActualWidth * scale), (int)(ActualHeight * scale));
        var work = _screen.WorkArea;
        var (x, y) = _put is { } put ? ((int)put.X, (int)put.Y) : ((work.Left + work.Right) / 2, work.Bottom - (int)(Space.Lg * scale));
        var wanted = Core.Screens.Fit(new ScreenRect(x - (width / 2), y - height, x - (width / 2) + width, y), work);
        NativeMethods.SetWindowPos(
            handle, IntPtr.Zero, wanted.Left, wanted.Top, 0, 0,
            NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate | NativeMethods.SwpNoZOrder);
    }

    private void Drag()
    {
        DragMove();
        if (!NativeMethods.GetWindowRect(Order.HandleOf(this), out var now)) return;
        _put = new Point((now.Left + now.Right) / 2.0, now.Bottom);
    }

    // ---- the keyboard ----

    public bool HasKeyboard => IsActive;

    public void TakeKeyboard()
    {
        var had = NativeMethods.GetForegroundWindow();
        if (had != Order.HandleOf(this)) _hadKeyboard = had;
        Activate();
        _view.FocusFirst();
    }

    public void ReturnKeyboard()
    {
        if (_hadKeyboard != IntPtr.Zero) NativeMethods.SetForegroundWindow(_hadKeyboard);
        _hadKeyboard = IntPtr.Zero;
    }

    // ---- the stage ----

    public void Refresh()
    {
        LeaveOut(Order.HandleOf(this));
        _view.Refresh();
    }

    public void Raise() => Order.Raise(this);

    public void Veil(bool on)
    {
        // Hiding it gives the keyboard to somebody else, who would keep it.
        var had = on && HasKeyboard;
        if (had) _mine = true;
        Order.Veil(this, on);
        if (on || !_mine) return;
        _mine = false;
        Activate();
    }

    private bool _mine;

    public void Dispose()
    {
        if (HasKeyboard) ReturnKeyboard();
        Close();
    }
}
