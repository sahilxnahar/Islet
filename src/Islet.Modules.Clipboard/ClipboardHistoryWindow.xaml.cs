// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using Islet.Core;

namespace Islet.Modules.Clipboard;

/// <summary>
/// The history, as a search box with a list under it.
///
/// It is built once and then shown and hidden, never recreated. Recreating it would
/// mean re-running XAML parsing and re-binding the list on every press of the
/// hotkey, and the whole point of this window is that it is there the instant it is
/// asked for.
///
/// Filtering goes through a <see cref="CollectionView"/> rather than a second list:
/// one pass over the entries per keystroke, no copying, and the selection survives
/// the filter changing underneath it.
/// </summary>
public partial class ClipboardHistoryWindow : Window
{
    private readonly ClipboardStore _store;
    private readonly ClipboardWatcher _watcher;
    private readonly ICollectionView _view;

    private IntPtr _returnTo;

    internal ClipboardHistoryWindow(ClipboardStore store, ClipboardWatcher watcher)
    {
        _store = store;
        _watcher = watcher;

        InitializeComponent();

        _view = CollectionViewSource.GetDefaultView(_store.Entries);
        _view.Filter = Matches;

        // Pinned entries float to the top; everything else stays in the order the
        // store keeps, which is most-recent-first.
        _view.SortDescriptions.Add(new SortDescription(nameof(ClipboardEntry.IsPinned), ListSortDirection.Descending));
        _view.SortDescriptions.Add(new SortDescription(nameof(ClipboardEntry.CapturedUtc), ListSortDirection.Descending));

        HistoryList.ItemsSource = _view;

        SearchBox.TextChanged += OnSearchChanged;
        SearchBox.PreviewKeyDown += OnKeyDown;
        HistoryList.PreviewKeyDown += OnKeyDown;
        HistoryList.MouseDoubleClick += OnDoubleClick;
        HistoryList.SelectionChanged += (_, _) => UpdateOriginalChip();

        Deactivated += (_, _) => HideWindow();
        SourceInitialized += OnSourceInitialized;

        // Force the HWND into existence now. Without it PresentationSource is null
        // until the first Show(), which would make the DPI maths in
        // PlaceOnActiveScreen wrong exactly once — and on a scaled monitor that is a
        // window that jumps the first time you open it.
        _ = new WindowInteropHelper(this).EnsureHandle();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        DarkTitleBar.Apply(handle);
        DarkTitleBar.ApplyRoundedCorners(handle);
    }

    /// <summary>
    /// Brings the window up over whatever the user was doing and remembers what
    /// that was, so Enter has somewhere to paste back into.
    /// </summary>
    internal void ShowFor(IntPtr returnTo)
    {
        _returnTo = returnTo;

        SearchBox.Text = string.Empty;
        foreach (var entry in _store.Entries) entry.RefreshTimestampText();
        _view.Refresh();

        PlaceOnActiveScreen();

        Show();
        Activate();

        // Select the most recent entry, not nothing: the commonest use of a history
        // is "the thing before the thing I have now", which is one Down away.
        if (HistoryList.Items.Count > 0) HistoryList.SelectedIndex = 0;

        SearchBox.Focus();
        UpdateChrome();
    }

    /// <summary>
    /// Centres the window on the monitor the pointer is on. WPF only knows about
    /// the primary screen without being told, and a history window that opens on
    /// the wrong monitor is worse than one that opens slowly.
    /// </summary>
    private void PlaceOnActiveScreen()
    {
        if (!NativeMethods.GetCursorPos(out var cursor)) return;

        var monitor = NativeMethods.MonitorFromPoint(cursor, NativeMethods.MonitorDefaulttonearest);
        if (monitor == IntPtr.Zero) return;

        var info = new NativeMethods.MonitorInfo();
        info.cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MonitorInfo>();
        if (!NativeMethods.GetMonitorInfo(monitor, ref info)) return;

        var source = PresentationSource.FromVisual(this);
        var scaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        var scaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        var work = info.rcWork;
        var width = (work.Right - work.Left) * scaleX;
        var height = (work.Bottom - work.Top) * scaleY;

        Left = (work.Left * scaleX) + ((width - Width) / 2);

        // A third of the way down rather than halfway: the eye starts at the search
        // box, and a list that grows downwards from the middle feels low.
        Top = (work.Top * scaleY) + Math.Max(0, (height - Height) / 3);
    }

    internal void HideWindow()
    {
        if (!IsVisible) return;

        Hide();

        // The decoded thumbnails are the only thing in this module that holds real
        // memory. Nothing is looking at them once the window is gone.
        foreach (var entry in _store.Entries) entry.ReleaseThumbnail();
    }

    // ------------------------------------------------------------------

    private bool Matches(object item) =>
        item is ClipboardEntry entry && entry.Matches(SearchBox.Text.Trim());

    private void OnSearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _view.Refresh();

        // Refreshing drops the selection, and a filtered list with nothing selected
        // means Enter does nothing. Put it back on the best remaining match.
        if (HistoryList.Items.Count > 0) HistoryList.SelectedIndex = 0;

        UpdateChrome();
    }

    private void UpdateChrome()
    {
        var shown = HistoryList.Items.Count;
        var total = _store.Entries.Count;

        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        CountText.Text = shown == total
            ? string.Create(CultureInfo.CurrentCulture, $"{total}")
            : string.Create(CultureInfo.CurrentCulture, $"{shown} of {total}");

        EmptyText.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = total == 0
            ? "Nothing copied yet.\nCopy something and it will appear here."
            : "No entry matches that.";

        if (_watcher.HotkeyUnavailable)
            EmptyText.Text += "\n\nAnother app is holding the hotkey, so Islet could not claim it.";

        UpdateOriginalChip();
    }

    private void UpdateOriginalChip() =>
        OriginalChip.Visibility = HistoryList.SelectedItem is ClipboardEntry { WasCleaned: true }
            ? Visibility.Visible
            : Visibility.Collapsed;

    // ------------------------------------------------------------------

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                HideWindow();
                e.Handled = true;
                break;

            // Ctrl+Enter on a cleaned link pastes what was actually copied. On
            // anything else it is plain Enter, so there is no wrong guess to make
            // about which entries it applies to.
            case Key.Enter:
                PasteSelected(useOriginal: (Keyboard.Modifiers & ModifierKeys.Control) != 0);
                e.Handled = true;
                break;

            case Key.Down:
                Move(1);
                e.Handled = true;
                break;

            case Key.Up:
                Move(-1);
                e.Handled = true;
                break;

            case Key.PageDown:
                Move(8);
                e.Handled = true;
                break;

            case Key.PageUp:
                Move(-8);
                e.Handled = true;
                break;

            case Key.Delete:
                RemoveSelected();
                e.Handled = true;
                break;

            case Key.P when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                TogglePin();
                e.Handled = true;
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// Moves the selection without moving focus. The search box keeps the caret the
    /// whole time, so the user can narrow and choose in one continuous motion
    /// instead of tabbing between two controls.
    /// </summary>
    private void Move(int by)
    {
        var count = HistoryList.Items.Count;
        if (count == 0) return;

        var next = Math.Clamp(HistoryList.SelectedIndex + by, 0, count - 1);
        HistoryList.SelectedIndex = next;
        HistoryList.ScrollIntoView(HistoryList.Items[next]);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e) =>
        PasteSelected(useOriginal: (Keyboard.Modifiers & ModifierKeys.Control) != 0);

    private void PasteSelected(bool useOriginal)
    {
        if (HistoryList.SelectedItem is not ClipboardEntry entry) return;

        if (!Paster.PlaceOnClipboard(entry, useOriginal)) return;

        // Our own write must not come back as a new entry: pasting is not copying,
        // and recording it would put "Islet" at the top of the user's history.
        //
        // After the write, not before — the guard is the sequence number the write
        // produced. The time-based guard that used to stand here cleared itself on
        // the first notification and one write raises two, so the second landed as a
        // fresh copy. For an ordinary paste that only re-dated the entry; for "paste
        // the original" (Ctrl+Enter) the dirty link was recorded as a new entry and,
        // with cleaning on, immediately cleaned again — the feature undoing itself.
        _watcher.NoteSelfWrite();

        var target = _returnTo;
        HideWindow();
        Paster.PasteInto(target);
    }

    private void RemoveSelected()
    {
        if (HistoryList.SelectedItem is not ClipboardEntry entry) return;

        var index = HistoryList.SelectedIndex;
        _store.Remove(entry);
        _view.Refresh();

        if (HistoryList.Items.Count > 0)
            HistoryList.SelectedIndex = Math.Min(index, HistoryList.Items.Count - 1);

        UpdateChrome();
    }

    private void TogglePin()
    {
        if (HistoryList.SelectedItem is not ClipboardEntry entry) return;

        entry.IsPinned = !entry.IsPinned;
        _store.NotifyChanged();

        // Pinning re-sorts the list, so follow the entry to wherever it went rather
        // than leaving the selection on whatever slid into its place.
        _view.Refresh();
        HistoryList.SelectedItem = entry;
        HistoryList.ScrollIntoView(entry);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        Log.Write("clipboard: history window closed");
    }
}
