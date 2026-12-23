// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Islet.Modules.Shelf;

/// <summary>
/// The scratchpad window: a text box, a word count, and nothing else.
///
/// It never asks anything. There is no Save, no Save As, no "do you want to keep
/// your changes" on close — the buffer is written a moment after typing stops, and
/// again when the window closes, the module stops or the window loses focus. A
/// dialog here would defeat the point of the thing: it is worth having only
/// because it is instant.
/// </summary>
public partial class ScratchpadWindow : Window
{
    /// <summary>
    /// How often the debounce is checked. Well under the delay itself, so the
    /// write lands within a fraction of a second of when it is due, and cheap
    /// enough that a window left open all day costs nothing worth measuring.
    /// </summary>
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Beyond this many characters on one line, wrapping is turned off and a
    /// horizontal scrollbar appears instead. WPF lays wrapped text out line by
    /// line and a single line of a few hundred thousand characters takes long
    /// enough to look like the app has hung. A note with a line that long is a
    /// pasted blob, and a pasted blob is read by scrolling anyway.
    /// </summary>
    private const int WrapLimit = 20_000;

    private readonly ScratchpadBuffer _buffer;
    private readonly ShelfOptions _options;
    private readonly DispatcherTimer _tick;
    private bool _placed;
    private bool _loading;
    private bool _countsStale;

    public ScratchpadWindow(ScratchpadBuffer buffer, ShelfOptions options)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(options);

        _buffer = buffer;
        _options = options;

        InitializeComponent();

        Topmost = options.ScratchpadOnTop;

        _loading = true;
        Editor.Text = _buffer.Text;
        _loading = false;

        ApplyWrapping(_buffer.Text);
        UpdateCounts();
        SavedText.Text = "Saved";

        Editor.TextChanged += OnTextChanged;

        TitleBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        CloseButton.Click += (_, _) => Hide();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;

            Hide();
            e.Handled = true;
        };

        // Three moments the note is written whatever the debounce says: losing
        // focus, hiding, and closing. Between them, every ordinary way of leaving
        // the scratchpad ends with it on disk.
        Deactivated += (_, _) => Save();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false) Save();
        };
        Closing += (_, _) => Save();

        _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TickInterval };
        _tick.Tick += OnTick;
        _tick.Start();

        Closed += (_, _) =>
        {
            _tick.Stop();
            _tick.Tick -= OnTick;
        };
    }

    /// <summary>
    /// Brings the scratchpad up with the caret already in it. One keystroke away
    /// means the keystroke lands in the note, not on a window that then has to be
    /// clicked.
    /// </summary>
    public void Reveal()
    {
        if (!_placed)
        {
            var area = Placement.MoveToCursorScreen(this);
            Left = area.Left + ((area.Width - Width) / 2);
            Top = area.Top + ((area.Height - Height) / 3);
            _placed = true;
        }

        Topmost = _options.ScratchpadOnTop;

        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();

        Editor.Focus();
        Editor.CaretIndex = Editor.Text.Length;
    }

    public void Toggle()
    {
        if (IsVisible && IsActive) Hide();
        else Reveal();
    }

    /// <summary>Writes now if there is anything unwritten.</summary>
    public void Save()
    {
        if (_buffer.Flush()) SavedText.Text = "Saved";
    }

    // ------------------------------------------------------------------

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_loading) return;

        _buffer.Set(Editor.Text, DateTime.UtcNow);

        // The counts are worked out on the timer rather than here. Both of them
        // walk the whole buffer, and a note with a pasted megabyte in it would
        // otherwise do two full passes per keystroke — a quarter of a second of
        // lag on the readout is invisible, and a stutter while typing is not.
        _countsStale = true;

        if (_buffer.IsDirty) SavedText.Text = "…";
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_countsStale)
        {
            _countsStale = false;
            UpdateCounts();
            ApplyWrapping(Editor.Text);
        }

        if (_buffer.Tick(DateTime.UtcNow)) SavedText.Text = "Saved";
    }

    private void UpdateCounts()
    {
        var text = Editor.Text;
        var words = ScratchpadBuffer.CountWords(text);

        CountsText.Text = words == 1
            ? "1 word"
            : words.ToString(CultureInfo.CurrentCulture) + " words";
    }

    private void ApplyWrapping(string text)
    {
        var longest = ScratchpadBuffer.LongestLine(text);
        var wrap = longest <= WrapLimit;

        Editor.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Editor.HorizontalScrollBarVisibility = wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }
}
