// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>
/// The shelf: a window you drop files onto on their way somewhere else, and drag
/// out of when you know where that is.
///
/// Two pieces of this are load-bearing and neither is obvious.
///
/// <para>
/// <b>Dropping in reports Link, never Copy or Move.</b> The effect a drop target
/// reports is an instruction to the source: a source that is told Move deletes its
/// originals afterwards. The shelf stores a path and touches nothing, so the only
/// honest answer is Link, and Explorer draws it as "Create link in Shelf". Copy
/// would be safe but untrue, and Move would be a data-loss bug.
/// </para>
///
/// <para>
/// <b>Dragging out offers Copy and Move and lets the target choose.</b> The payload
/// is a plain <see cref="DataFormats.FileDrop"/>, so Explorer treats it exactly as
/// it treats a drag from one of its own windows, down to moving within a volume,
/// copying across one and honouring Ctrl and Shift. The shelf does not move the
/// file itself — there is no file operation in this class at all — it hands
/// Windows the paths and gets out of the way.
/// </para>
/// </summary>
public partial class ShelfWindow : Window
{
    private readonly ShelfStore _store;
    private readonly ShelfOptions _options;
    private readonly ObservableCollection<ShelfRow> _rows = [];
    private Point _pressed;
    private bool _mayDrag;
    private bool _dragging;
    private bool _placed;

    public ShelfWindow(ShelfStore store, ShelfOptions options)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(options);

        _store = store;
        _options = options;

        InitializeComponent();

        Items.ItemsSource = _rows;
        Topmost = options.ShelfOnTop;

        _store.Changed += OnStoreChanged;
        Closed += (_, _) => _store.Changed -= OnStoreChanged;

        TitleBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        CloseButton.Click += (_, _) => Hide();
        ClearButton.Click += (_, _) => ClearShelf();

        Items.PreviewMouseLeftButtonDown += OnItemsMouseDown;
        Items.PreviewMouseMove += OnItemsMouseMove;
        Items.PreviewMouseLeftButtonUp += (_, _) => _mayDrag = false;
        Items.MouseDoubleClick += OnItemsDoubleClick;
        Items.KeyDown += OnItemsKeyDown;

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        Drop += OnDrop;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
        };

        // Coming back to the shelf is exactly when it needs to be honest about
        // what has gone missing since you last looked.
        Activated += (_, _) => RefreshRows();

        Rebuild();
    }

    /// <summary>
    /// Brings the shelf up, placing it the first time near the bottom right of the
    /// work area — out of the way of whatever you are dragging from, and on the
    /// side of the screen Explorer windows are least often maximised over.
    /// </summary>
    public void Reveal()
    {
        if (!_placed)
        {
            var area = Placement.MoveToCursorScreen(this);
            Left = Math.Max(area.Left + 8, area.Right - Width - 24);
            Top = Math.Max(area.Top + 8, area.Bottom - Height - 24);
            _placed = true;
        }

        Topmost = _options.ShelfOnTop;

        Show();
        RefreshRows();

        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Up becomes down: the shortcut is a toggle, not a one-way door.</summary>
    public void Toggle()
    {
        if (IsVisible && IsActive) Hide();
        else Reveal();
    }

    // ---- the list -----------------------------------------------------

    private void OnStoreChanged(object? sender, EventArgs e) => Rebuild();

    private void Rebuild()
    {
        _rows.Clear();
        foreach (var item in _store.Items) _rows.Add(new ShelfRow(item));

        var count = _rows.Count;
        CountText.Text = count switch
        {
            0 => "",
            1 => "1 item",
            _ => count.ToString(CultureInfo.CurrentCulture) + " items",
        };

        EmptyText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Items.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ClearButton.IsEnabled = count > 0;
    }

    private void RefreshRows()
    {
        var missing = 0;
        foreach (var row in _rows)
        {
            row.Refresh();
            if (row.Missing) missing++;
        }

        if (missing > 0)
        {
            StatusText.Text = missing == 1
                ? "1 item is missing — it was renamed, moved or deleted."
                : missing.ToString(CultureInfo.CurrentCulture) +
                  " items are missing — they were renamed, moved or deleted.";
        }
        else
        {
            StatusText.Text = "Del takes a row off the shelf. Files are never deleted.";
        }
    }

    private void ClearShelf()
    {
        _store.Clear();
        _store.Save();
        StatusText.Text = "Shelf emptied. Nothing on disk was touched.";
    }

    // ---- dropping in --------------------------------------------------

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        e.Effects = EffectForDrop(e.Data.GetDataPresent(DataFormats.FileDrop), e.AllowedEffects);
        e.Handled = true;
    }

    /// <summary>
    /// What to tell the source of a drag that is over the shelf.
    ///
    /// The effect a drop target reports is an instruction, not a description: a
    /// source told <see cref="DragDropEffects.Move"/> deletes its originals once
    /// the drop is done. The shelf stores a path and touches nothing, so this must
    /// <em>never</em> answer Move, whatever the source offers — that is the one
    /// mistake in this module that would cost somebody their files, which is why
    /// it is a method of its own with checks on it rather than three lines inside
    /// an event handler.
    ///
    /// Link is the honest answer and Explorer draws it as "Create link in Shelf".
    /// A source that does not offer Link gets Copy, which is also safe: it is only
    /// ever Move that makes a source delete anything.
    /// </summary>
    internal static DragDropEffects EffectForDrop(bool hasFiles, DragDropEffects allowed)
    {
        if (!hasFiles) return DragDropEffects.None;
        if (allowed.HasFlag(DragDropEffects.Link)) return DragDropEffects.Link;
        if (allowed.HasFlag(DragDropEffects.Copy)) return DragDropEffects.Copy;

        return DragDropEffects.None;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        e.Handled = true;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;

        var before = _store.Count;
        var added = _store.Add(paths);
        if (added > 0) _store.Save();

        StatusText.Text = (added, paths.Length) switch
        {
            (0, 1) => "That is already on the shelf.",
            (0, _) => "Those are already on the shelf.",
            (_, _) when before >= ShelfStore.MaxItems => "The shelf is full.",
            (1, _) => "Added 1. The file was not copied or moved.",
            _ => "Added " + added.ToString(CultureInfo.CurrentCulture) +
                 ". The files were not copied or moved.",
        };

        RefreshRows();
    }

    // ---- dragging out -------------------------------------------------

    private void OnItemsMouseDown(object? sender, MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        _pressed = e.GetPosition(this);
        _mayDrag = RowUnder(e.OriginalSource as DependencyObject) is not null;
    }

    private void OnItemsMouseMove(object? sender, MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (!_mayDrag || _dragging || e.LeftButton != MouseButtonState.Pressed) return;

        var now = e.GetPosition(this);
        if (Math.Abs(now.X - _pressed.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(now.Y - _pressed.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _mayDrag = false;
        StartDrag();
    }

    private void StartDrag()
    {
        var chosen = Items.SelectedItems.OfType<ShelfRow>().ToList();
        if (chosen.Count == 0) return;

        var paths = chosen.Where(r => !r.Missing).Select(r => r.Path).ToArray();
        if (paths.Length == 0)
        {
            StatusText.Text = chosen.Count == 1
                ? "That file is missing, so there is nothing to drag out."
                : "Those files are missing, so there is nothing to drag out.";
            return;
        }

        var data = BuildDropData(paths);

        _dragging = true;
        DragDropEffects result;
        try
        {
            result = DragDrop.DoDragDrop(Items, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        catch (COMException ex)
        {
            // A drop target that misbehaves should not take the window with it.
            Log.Write($"shelf: the drag failed: {ex.Message}");
            return;
        }
        finally
        {
            _dragging = false;
        }

        AfterDragOut(result, paths);
    }

    /// <summary>
    /// The thing that gets dragged out: a plain <see cref="DataFormats.FileDrop"/>
    /// and nothing else, which is exactly what Explorer puts on the clipboard for
    /// its own files. Nothing in it is Islet-specific, which is why the drop works
    /// in any app that accepts files rather than only in Explorer.
    ///
    /// Its own method so that the checks can hand the real payload to Explorer's
    /// own drop handler for a folder, rather than rebuilding something that looks
    /// like it.
    /// </summary>
    internal static DataObject BuildDropData(string[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return new DataObject(DataFormats.FileDrop, paths);
    }

    /// <summary>
    /// Tidies up after a drag out.
    ///
    /// Only when the target reported Move, and only for paths that really have
    /// stopped existing, does a row leave the shelf. Anything else — a copy, a
    /// cancelled drag, a move that failed — leaves the shelf as it was. A row whose
    /// file has gone for any other reason is shown as missing instead, which is the
    /// difference between the shelf forgetting and the shelf telling you.
    /// </summary>
    private void AfterDragOut(DragDropEffects result, string[] paths)
    {
        if (result.HasFlag(DragDropEffects.Move))
        {
            var removed = _store.RemoveMissing(paths);
            if (removed > 0)
            {
                _store.Save();
                StatusText.Text = removed == 1
                    ? "Moved 1 item out."
                    : "Moved " + removed.ToString(CultureInfo.CurrentCulture) + " items out.";
            }
        }
        else if (result.HasFlag(DragDropEffects.Copy))
        {
            StatusText.Text = paths.Length == 1
                ? "Copied 1 item out. It is still on the shelf."
                : "Copied " + paths.Length.ToString(CultureInfo.CurrentCulture) +
                  " items out. They are still on the shelf.";
        }

        RefreshRows();
    }

    // ---- keyboard and double click -------------------------------------

    private void OnItemsKeyDown(object? sender, KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.Key != Key.Delete) return;

        var chosen = Items.SelectedItems.OfType<ShelfRow>().ToList();
        if (chosen.Count == 0) return;

        foreach (var row in chosen) _store.Remove(row.Path);
        _store.Save();

        StatusText.Text = chosen.Count == 1
            ? "Taken off the shelf. The file is where it was."
            : "Taken off the shelf. The files are where they were.";

        e.Handled = true;
    }

    private void OnItemsDoubleClick(object? sender, MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (RowUnder(e.OriginalSource as DependencyObject) is not { } row) return;

        e.Handled = true;

        if (row.Missing)
        {
            StatusText.Text = "That is not there any more.";
            return;
        }

        try
        {
            // Shows the file in Explorer with it selected, rather than opening it.
            // The shelf is a staging area, and what you want from a row is nearly
            // always to see where it lives.
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + row.Path + "\"")
            {
                UseShellExecute = true,
            })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Log.Write($"shelf: could not reveal {row.Path}: {ex.Message}");
        }
    }

    private static ShelfRow? RowUnder(DependencyObject? source)
    {
        while (source is not null and not ListBoxItem)
        {
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return (source as ListBoxItem)?.DataContext as ShelfRow;
    }
}
