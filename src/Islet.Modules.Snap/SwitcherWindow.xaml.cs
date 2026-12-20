// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Islet.Modules.Snap;

/// <summary>
/// The window switcher: every window on the machine, with its title, the program
/// it belongs to, which monitor it is on, and a live picture of it — filterable
/// by typing.
///
/// Two things here are the whole feature, and both are easy to get wrong:
///
/// <b>It does not touch any window until one is picked.</b> Moving the selection
/// down the list changes nothing outside this process — no raising, no
/// activating, no previewing-by-focusing. A switcher that activates as you move
/// through it is a switcher that has already interrupted whatever you were doing
/// by the time you decide to press Escape. Escape here puts the foreground back
/// where it was found.
///
/// <b>The pictures are thumbnails, not screenshots.</b> Each row registers a DWM
/// thumbnail of its window against a placeholder rectangle in this window. The
/// compositor draws them; this process never reads a pixel out of anybody's
/// window. See <see cref="Thumbnail"/> for why the alternative is worse in four
/// separate ways.
/// </summary>
public partial class SwitcherWindow : Window
{
    /// <summary>
    /// How many rows the list will show. A cap rather than virtualisation,
    /// because each row owns a thumbnail registration and a recycled container
    /// would leave a thumbnail pointing at somebody else's row. Forty is well past
    /// what anyone scrolls through — the search box is the way through a long
    /// list — and forty registrations is nothing to the compositor.
    /// </summary>
    private const int MaxRows = 40;

    private readonly Dictionary<IntPtr, Thumbnail> _thumbnails = [];
    private readonly Action<IntPtr>? _addToTabGroup;

    private List<WindowEntry> _all = [];
    private List<WindowEntry> _shown = [];

    /// <summary>Whatever was in front when the switcher opened, to go back to on Escape.</summary>
    private IntPtr _cameFrom;

    /// <summary>
    /// Set between Show() and this window really having the foreground, so the
    /// Deactivated that sometimes arrives during the handover does not close it.
    /// </summary>
    private bool _opening;

    private bool _picked;

    internal SwitcherWindow(Action<IntPtr>? addToTabGroup)
    {
        _addToTabGroup = addToTabGroup;

        InitializeComponent();

        Query.TextChanged += (_, _) => OnQueryChanged();
        Results.PreviewMouseLeftButtonUp += OnRowClicked;
        Results.SelectionChanged += (_, _) => UpdateFooter();

        // Every layout pass can move a row: scrolling, filtering, the window being
        // shown for the first time. The thumbnails have to follow, and there is no
        // cheaper signal than this one.
        Results.LayoutUpdated += (_, _) => PlaceThumbnails();

        Deactivated += (_, _) =>
        {
            if (!_opening) Dismiss(restoreForeground: false);
        };

        // Counted so that a check driving a real pointer can tell "the click never
        // arrived" — which says nothing about this code — from "the click arrived
        // and the wrong thing happened", which says everything.
        PreviewMouseLeftButtonUp += (_, _) => MouseUpsSeen++;

        Closed += (_, _) => ReleaseThumbnails();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Out of the task bar, out of Alt+Tab, and — the reason it matters here —
        // out of this switcher's own list.
        Overlay.MakeToolWindow(this);
        Overlay.RoundCorners(this);
    }

    /// <summary>The windows on screen right now, in the order shown. For the harness.</summary>
    internal IReadOnlyList<WindowEntry> Shown => _shown;

    internal IntPtr SelectedWindow =>
        Results.SelectedItem is WindowEntry entry ? entry.Hwnd : IntPtr.Zero;

    /// <summary>How many live thumbnails are registered. For the harness.</summary>
    internal int ThumbnailCount => _thumbnails.Count;

    /// <summary>How many mouse-ups this window has seen at all. For the harness.</summary>
    internal int MouseUpsSeen { get; private set; }

    // ------------------------------------------------------------------

    /// <summary>
    /// Builds the list and puts the switcher on screen, centred on the monitor the
    /// pointer is on — not the primary one, which on a docked laptop is usually
    /// the screen nobody is looking at.
    /// </summary>
    internal void Open()
    {
        _opening = true;
        _picked = false;
        _cameFrom = NativeMethods.GetForegroundWindow();

        _all = WindowList.Visible();

        Query.Text = string.Empty;
        Placeholder.Visibility = Visibility.Visible;
        Filter();

        // Alt+Tab's one genuinely good idea: start on the window you were on
        // before this one, so the shortcut alone flips between two windows.
        if (_shown.Count > 1 && _shown[0].Hwnd == _cameFrom) Results.SelectedIndex = 1;

        Show();
        UpdateLayout();
        Place();

        // Only now. A thumbnail is registered against a destination window
        // handle, and this window has none until it has been shown — the first
        // version of this registered during Filter(), which runs before Show(),
        // so every registration was against IntPtr.Zero and silently did nothing.
        // The list looked right and had no pictures in it.
        RegisterThumbnails();
        PlaceThumbnails();

        Activate();

        var handle = Overlay.HandleOf(this);
        if (handle != IntPtr.Zero) NativeMethods.SetForegroundWindow(handle);

        Query.Focus();
        Keyboard.Focus(Query);
        ScrollToSelection();

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => _opening = false);
    }

    /// <summary>
    /// Takes the switcher away. <paramref name="restoreForeground"/> is true for
    /// Escape, which should leave the desktop exactly as it was found — including
    /// which window has the keyboard.
    /// </summary>
    internal void Dismiss(bool restoreForeground)
    {
        if (!IsVisible) return;

        // Before hiding, not after. Windows only lets a process set the
        // foreground while it is itself the foreground process; hiding this
        // window first gives that up, the call is then refused, and nothing at
        // all ends up with the foreground — GetForegroundWindow comes back zero
        // and the keyboard goes nowhere. Measured doing exactly that.
        if (restoreForeground && !_picked && _cameFrom != IntPtr.Zero && NativeMethods.IsWindow(_cameFrom))
        {
            NativeMethods.SetForegroundWindow(_cameFrom);
        }

        ReleaseThumbnails();
        Hide();
    }

    private void Place()
    {
        var work = Overlay.WorkAreaUnderCursor();
        var scale = Overlay.ScaleOf(this);

        var width = (int)Math.Round(Width * scale);
        var height = (int)Math.Round(Height * scale);

        width = Math.Min(width, work.Width - 40);
        height = Math.Min(height, work.Height - 40);

        var rect = new NativeMethods.Rect
        {
            Left = work.Left + ((work.Width - width) / 2),
            Top = work.Top + ((work.Height - height) / 2),
        };

        rect.Right = rect.Left + width;
        rect.Bottom = rect.Top + height;

        Overlay.PlaceAt(this, rect);
    }

    // ---- the list ----

    private void OnQueryChanged()
    {
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Filter();
    }

    private void Filter()
    {
        var matches = WindowFilter.Apply(_all, Query.Text);

        if (matches.Count > MaxRows) matches = matches.GetRange(0, MaxRows);

        _shown = matches;

        ReleaseThumbnails();

        Results.ItemsSource = _shown;
        Results.SelectedIndex = _shown.Count > 0 ? 0 : -1;

        var any = _shown.Count > 0;
        Results.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;

        RegisterThumbnails();
        UpdateFooter();
    }

    private void UpdateFooter()
    {
        var total = _all.Count;
        var shown = _shown.Count;

        var counts = shown == total
            ? string.Create(CultureInfo.CurrentCulture, $"{total} window{(total == 1 ? "" : "s")}")
            : string.Create(CultureInfo.CurrentCulture, $"{shown} of {total} windows");

        Footer.Text = _addToTabGroup is null
            ? counts + "    ↑ ↓ to move    Enter to switch    Esc to leave everything as it was"
            : counts + "    Enter to switch    Ctrl+Enter to add to the tab group    Esc to leave it";
    }

    // ---- thumbnails ----

    private void RegisterThumbnails()
    {
        var handle = Overlay.HandleOf(this);
        if (handle == IntPtr.Zero) return;

        foreach (var entry in _shown)
        {
            if (_thumbnails.ContainsKey(entry.Hwnd)) continue;

            var thumbnail = Thumbnail.Register(handle, entry.Hwnd);
            if (thumbnail is not null) _thumbnails[entry.Hwnd] = thumbnail;
        }
    }

    private void ReleaseThumbnails()
    {
        foreach (var thumbnail in _thumbnails.Values) thumbnail.Dispose();
        _thumbnails.Clear();
    }

    /// <summary>
    /// Moves every thumbnail to where its row is now, and hides the ones whose row
    /// has scrolled out of the list.
    ///
    /// Hiding rather than unregistering: the compositor paints a thumbnail wherever
    /// it was last told to, with no idea that the row has scrolled under the search
    /// box, so a thumbnail left visible for a row that is off the top of the list
    /// is drawn over the header.
    /// </summary>
    private void PlaceThumbnails()
    {
        if (!IsVisible || _thumbnails.Count == 0) return;
        if (!Overlay.TryClientRectOf(this, Results, out var viewport)) return;

        for (var i = 0; i < _shown.Count; i++)
        {
            var entry = _shown[i];
            if (!_thumbnails.TryGetValue(entry.Hwnd, out var thumbnail)) continue;

            if (Results.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container
                || FindPlaceholder(container) is not { } placeholder
                || !Overlay.TryClientRectOf(this, placeholder, out var box))
            {
                thumbnail.Place(default, visible: false);
                continue;
            }

            var inside = box.Top >= viewport.Top && box.Bottom <= viewport.Bottom;

            // One pixel in from the placeholder's border, so the rounded frame the
            // row draws is still visible around the picture.
            var inset = new NativeMethods.Rect
            {
                Left = box.Left + 1,
                Top = box.Top + 1,
                Right = box.Right - 1,
                Bottom = box.Bottom - 1,
            };

            thumbnail.Place(inset, inside);
        }
    }

    private static FrameworkElement? FindPlaceholder(DependencyObject root)
    {
        if (root is FrameworkElement { Name: "Shot" } found) return found;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindPlaceholder(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        }

        return null;
    }

    // ---- keys and clicks ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);

        switch (e.Key)
        {
            case Key.Escape:
                Dismiss(restoreForeground: true);
                e.Handled = true;
                return;

            case Key.Down:
                Move(1);
                e.Handled = true;
                return;

            case Key.Up:
                Move(-1);
                e.Handled = true;
                return;

            case Key.PageDown:
                Move(6);
                e.Handled = true;
                return;

            case Key.PageUp:
                Move(-6);
                e.Handled = true;
                return;

            case Key.Enter:
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) AddSelectedToTabGroup();
                else Pick();

                e.Handled = true;
                return;

            default:
                return;
        }
    }

    private void Move(int by)
    {
        if (Results.Items.Count == 0) return;

        Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + by, 0, Results.Items.Count - 1);
        ScrollToSelection();
    }

    private void ScrollToSelection()
    {
        if (Results.SelectedIndex >= 0) Results.ScrollIntoView(Results.Items[Results.SelectedIndex]);
    }

    private void OnRowClicked(object sender, MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.OriginalSource is not DependencyObject source) return;
        if (Results.ContainerFromElement(source) is not ListBoxItem container) return;

        Results.SelectedItem = container.DataContext;
        Pick();
        e.Handled = true;
    }

    /// <summary>
    /// The one place a window outside this process is touched: the user has chosen
    /// one, so it is raised and given the keyboard.
    /// </summary>
    internal bool Pick()
    {
        if (Results.SelectedItem is not WindowEntry entry) return false;

        _picked = true;

        // Handed on while this window still holds the foreground, and only then
        // hidden. The other order looks tidier and does not work: a process that
        // has just hidden its last visible window is no longer the foreground
        // process, so Windows refuses the handover and the desktop is left with
        // nothing focused at all.
        var activated = WindowActions.Activate(entry.Hwnd);

        Dismiss(restoreForeground: false);

        return activated;
    }

    private void AddSelectedToTabGroup()
    {
        if (_addToTabGroup is null) return;
        if (Results.SelectedItem is not WindowEntry entry) return;

        _picked = true;
        Dismiss(restoreForeground: false);
        _addToTabGroup(entry.Hwnd);
    }
}
