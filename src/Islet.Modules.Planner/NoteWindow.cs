// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Islet.Core;

namespace Islet.Modules.Planner;

/// <summary>
/// One note on the desktop: a strip to hold it by, and the text.
///
/// Not on the taskbar and not in Alt+Tab, because ten notes would fill both. The page and the
/// command palette go to one instead. It comes up behind every other window and never takes
/// the keyboard, unless somebody has just asked for it.
/// </summary>
internal sealed partial class NoteWindow : Window, INoteWindow
{
    /// <summary>How far one press of an arrow moves it.</summary>
    private const int Nudge = 16;

    private readonly NotesKeeper _keeper;
    private readonly Guid _id;
    private readonly TextBox _text;
    private readonly DockPanel _strip = new() { Height = 30, LastChildFill = false };
    private readonly Border _paper;
    private readonly ToggleButton _onTop;
    private readonly List<Control> _buttons = [];
    private readonly Popup _colours;
    private Note _note;
    private bool _showing;
    private bool _asked;

    internal NoteWindow(NotesKeeper keeper, Note note)
    {
        (_keeper, _id, _note) = (keeper, note.Id, note);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        MinWidth = NotePlaces.SmallestWidth;
        MinHeight = NotePlaces.SmallestHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = TypeScale.Body;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(6),
            UseAeroCaptionButtons = false,
        });

        _text = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(Space.Sm, Space.Xs, Space.Sm, Space.Sm),
            Background = Brushes.Transparent,
            MaxLength = Note.Longest,
            VerticalContentAlignment = VerticalAlignment.Top,
            // The app's own field has a frame, and paper has none.
            Style = null,
            Template = Bare(),
        };
        AutomationProperties.SetName(_text, Tr("Note"));
        _text.TextChanged += (_, _) =>
        {
            if (!_showing) _keeper.Write(_id, _text.Text);
        };

        _strip.Children.Add(Tool("\uE710", Tr("New note"), () => _keeper.New(_note.Colour), Dock.Left));
        _strip.Children.Add(Tool("\uE711", Tr("Put this note away. It stays on the page"), () => _keeper.PutAway(_id), Dock.Right));
        _strip.Children.Add(Tool("\uE74D", Tr("Delete this note"), () => _keeper.Delete(_id), Dock.Right));
        _onTop = new ToggleButton();
        _onTop.Checked += (_, _) => Pin(true);
        _onTop.Unchecked += (_, _) => Pin(false);
        _strip.Children.Add(Dress(_onTop, "\uE718", Tr("Keep this note on top of other windows"), Dock.Right));
        var colour = Tool("\uE790", Tr("Colour of this note"), () => _colours!.IsOpen = true, Dock.Right);
        _strip.Children.Add(colour);
        _colours = Colours(colour);
        _strip.Background = Brushes.Transparent;
        _strip.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        var inside = new DockPanel();
        DockPanel.SetDock(_strip, Dock.Top);
        inside.Children.Add(_strip);
        inside.Children.Add(_text);
        _paper = new Border { Child = inside, BorderThickness = new Thickness(1) };
        Content = _paper;

        // The app changes this when the theme does, which is how a note hears of it.
        SetResourceReference(BackgroundProperty, "Bg");
        SourceInitialized += (_, _) => Dress(new WindowInteropHelper(this).Handle);
        Deactivated += (_, _) => _keeper.Flush();
        PreviewKeyDown += OnKey;
    }

    // ---- what the keeper asks ----

    /// <summary>What it says and how it looks, whether or not it is on the screen.</summary>
    internal void Draw(Note note)
    {
        _note = note;
        _showing = true;
        if (_text.Text != note.Text) _text.Text = note.Text;
        _onTop.IsChecked = note.OnTop;
        _showing = false;

        Title = note.Heading() is { Length: > 0 } heading ? Tr($"Note: {heading}") : Tr("Note");
        Topmost = note.OnTop;
        Paint();
    }

    void INoteWindow.Show(Note note)
    {
        Draw(note);
        if (IsVisible) return;

        base.Show();

        // Under whatever somebody is working in: this is the desktop, and it may be the start of the day.
        if (!note.OnTop && !_asked) SetWindowPos(Handle, Bottom, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
    }

    public void MoveTo(ScreenRect where)
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();

        // Twice: on another monitor Windows changes the size to suit its scale after the first.
        for (var i = 0; i < 2; i++) SetWindowPos(handle, IntPtr.Zero, where.Left, where.Top, where.Width, where.Height, NoZOrder | NoActivate);
    }

    public void Enter()
    {
        _asked = true;
        Activate();
        _text.Focus();
        _text.CaretIndex = _text.Text.Length;
    }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void Pin(bool on)
    {
        if (!_showing) _keeper.SetOnTop(_id, on);
    }

    // ---- moving it ----

    private void OnKey(object sender, KeyEventArgs e)
    {
        // Alt and an arrow moves it, and with Shift it changes its size. There is no mouse in that.
        if (e.Key != Key.System || !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
        var (x, y) = e.SystemKey switch
        {
            Key.Left => (-Nudge, 0),
            Key.Right => (Nudge, 0),
            Key.Up => (0, -Nudge),
            Key.Down => (0, Nudge),
            _ => (0, 0),
        };
        if ((x, y) == (0, 0) || Screens.FromWindow(Handle) is not { } screen) return;

        e.Handled = true;
        var now = Rect();
        (x, y) = ((int)(x * screen.Scale), (int)(y * screen.Scale));
        var next = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
            ? new ScreenRect(now.Left, now.Top, now.Right + x, now.Bottom + y)
            : new ScreenRect(now.Left + x, now.Top + y, now.Right + x, now.Bottom + y);
        MoveTo(Screens.Fit(next, screen.WorkArea, (int)(MinWidth * screen.Scale), (int)(MinHeight * screen.Scale)));
        WriteDown();
    }

    private void WriteDown() => _keeper.Moved(_id, Rect(), Screens.FromWindow(Handle));

    private ScreenRect Rect()
    {
        GetWindowRect(Handle, out var e);
        return new ScreenRect(e.Left, e.Top, e.Right, e.Bottom);
    }

    private IntPtr OnMessage(IntPtr window, int message, IntPtr wide, IntPtr low, ref bool handled)
    {
        // Sent when a person lets go of it, and never when Windows moves it.
        if (message == ExitSizeMove) WriteDown();
        return IntPtr.Zero;
    }

    private void Dress(IntPtr handle)
    {
        _ = SetWindowLong(handle, ExStyle, GetWindowLong(handle, ExStyle) | ToolWindow);

        // Without this, carried to the top of the screen it would fill it.
        _ = SetWindowLong(handle, Style_, GetWindowLong(handle, Style_) & ~(MaximizeBox | MinimizeBox));
        var round = 2;
        _ = DwmSetWindowAttribute(handle, CornerPreference, ref round, sizeof(int));
        HwndSource.FromHwnd(handle)?.AddHook(OnMessage);
    }

    // ---- how it looks ----

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty && _paper is not null) Paint();
    }

    private void Paint()
    {
        var look = NotePaint.For(_note.Colour, Background);
        _paper.Background = look.Paper;
        _paper.BorderBrush = look.Edge;
        _strip.Background = look.Strip;
        _text.Foreground = _text.CaretBrush = look.Ink;
        foreach (var button in _buttons) button.Foreground = look.Ink;
    }

    private Button Tool(string glyph, string spoken, Action run, Dock dock)
    {
        var button = new Button();
        button.Click += (_, _) => run();
        Dress(button, glyph, spoken, dock);
        return button;
    }

    private T Dress<T>(T button, string glyph, string spoken, Dock dock)
        where T : ButtonBase
    {
        button.Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Style = null };
        button.Width = 30;
        button.Style = null;
        button.Template = Flat(typeof(T));
        button.ToolTip = spoken;
        button.FocusVisualStyle = Shared.Look.Find("FocusRing");
        AutomationProperties.SetName(button, spoken);
        DockPanel.SetDock(button, dock);
        _buttons.Add(button);
        return button;
    }

    private Popup Colours(UIElement under)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Space.Xs) };
        var popup = new Popup { PlacementTarget = under, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        foreach (var colour in Enum.GetValues<NoteColour>())
        {
            var swatch = new Button
            {
                Width = 26,
                Height = 26,
                Margin = new Thickness(2),
                Style = null,
                Template = Swatch(),
                ToolTip = NotePaint.Name(colour),
                FocusVisualStyle = Shared.Look.Find("FocusRing"),
            };
            AutomationProperties.SetName(swatch, NotePaint.Name(colour));
            swatch.Click += (_, _) =>
            {
                popup.IsOpen = false;
                _keeper.Paint(_id, colour);
                _text.Focus();
            };
            row.Children.Add(swatch);
            popup.Opened += (_, _) => swatch.Background = NotePaint.For(colour, Background).Strip;
        }

        var frame = new Border { Child = row, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        frame.SetResourceReference(Border.BorderBrushProperty, "LineHi");
        popup.Child = frame;
        popup.Opened += (_, _) => row.Children[(int)_note.Colour].Focus();
        popup.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
            under.Focus();
        };
        return popup;
    }

    /// <summary>Darker under the pointer and while it is on, whatever the paper's colour is. Not translated: Back is the name of a part.</summary>
    private static ControlTemplate Flat(Type type)
    {
        // Not translated: the name of a part.
        var border = new FrameworkElementFactory(typeof(Border), "Back");
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        var template = new ControlTemplate(type) { VisualTree = border };
        var shade = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
        shade.Freeze();
        var over = new Trigger { Property = IsMouseOverProperty, Value = true };
        // Not translated: the name of a part.
        over.Setters.Add(new Setter(Border.BackgroundProperty, shade, "Back"));
        template.Triggers.Add(over);
        if (type == typeof(ToggleButton))
        {
            var dark = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80));
            dark.Freeze();
            var on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            // Not translated: the name of a part.
            on.Setters.Add(new Setter(Border.BackgroundProperty, dark, "Back"));
            template.Triggers.Add(on);
        }

        return template;
    }

    private static ControlTemplate Swatch()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(13));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetResourceReference(Border.BorderBrushProperty, "LineHover");
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    private static ControlTemplate Bare()
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(MarginProperty, new TemplateBindingExtension(PaddingProperty));
        host.SetValue(FocusableProperty, false);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = host };
    }

    private static readonly IntPtr Bottom = 1;
    private const int ExStyle = -20, Style_ = -16;
    private const int ToolWindow = 0x00000080, MaximizeBox = 0x00010000, MinimizeBox = 0x00020000;
    private const uint NoSize = 0x0001, NoMove = 0x0002, NoZOrder = 0x0004, NoActivate = 0x0010;
    private const int ExitSizeMove = 0x0232;
    private const int CornerPreference = 33;

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLong(IntPtr window, int index, int value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Edges rect);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
