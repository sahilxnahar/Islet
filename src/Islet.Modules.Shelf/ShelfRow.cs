// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Shelf;

/// <summary>
/// One row of the shelf list: a <see cref="ShelfItem"/> with the two things the
/// list needs that the model has no business knowing about — an icon, and whether
/// the path was still there the last time anyone looked.
///
/// Whether it exists is checked when the window opens or is brought forward, not
/// on every repaint: a list that hit the disk once per row per frame would stall
/// on a network share, and the point of refreshing on activation is that the
/// moment you come back to the shelf is exactly the moment you want it honest.
/// </summary>
internal sealed class ShelfRow : INotifyPropertyChanged
{
    private bool _missing;

    public ShelfRow(ShelfItem item)
    {
        Item = item;
        IsDirectory = item.IsDirectory;
        Icon = FileIcons.For(item.Path, IsDirectory);
        _missing = !item.Exists;
    }

    public ShelfItem Item { get; }

    public string Path => Item.Path;

    public string Name => Item.Name;

    public string Folder => Item.Folder;

    public bool IsDirectory { get; }

    public BitmapSource? Icon { get; }

    /// <summary>
    /// True when the path no longer leads anywhere — renamed, deleted, or on a
    /// drive that is not plugged in. The row stays on the list and says so.
    /// </summary>
    public bool Missing
    {
        get => _missing;
        private set
        {
            if (_missing == value) return;

            _missing = value;
            Raise(nameof(Missing));
            Raise(nameof(Detail));
            Raise(nameof(RowOpacity));
            Raise(nameof(Spoken));
        }
    }

    /// <summary>The second line: where it came from, or why it cannot be used.</summary>
    public string Detail => Missing ? "missing — " + Folder : Folder;

    public double RowOpacity => Missing ? 0.55 : 1.0;

    /// <summary>
    /// The row in words, for a screen reader.
    ///
    /// <para>A ListBoxItem with no name of its own is announced as the bound
    /// object's ToString, which here is "Islet.Modules.Shelf.ShelfRow" — the
    /// same six words for every file on the shelf.</para>
    ///
    /// <para>Whether a row is a folder is carried on screen only by its icon,
    /// and whether it is missing only by a dimming and the word in the second
    /// line, so both are said here.</para>
    /// </summary>
    public string Spoken =>
        (IsDirectory ? "Folder " : "File ") + Name + ". " + Detail;

    /// <summary>Looks again. Returns true if the answer changed.</summary>
    public bool Refresh()
    {
        var before = Missing;
        Missing = !Item.Exists;
        return before != Missing;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
