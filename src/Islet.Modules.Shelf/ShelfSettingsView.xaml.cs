// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows.Controls;

namespace Islet.Modules.Shelf;

/// <summary>
/// The module's settings page: two switches, a count, and the one sentence that
/// matters — emptying the shelf does not delete anything.
/// </summary>
public partial class ShelfSettingsView : UserControl
{
    private readonly ShelfOptions _options;
    private readonly ShelfStore _store;
    private readonly Action _changed;

    public ShelfSettingsView(ShelfOptions options, ShelfStore store, Action changed)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(changed);

        _options = options;
        _store = store;
        _changed = changed;

        InitializeComponent();

        ShelfOnTop.IsChecked = options.ShelfOnTop;
        PadOnTop.IsChecked = options.ScratchpadOnTop;

        ShelfOnTop.Checked += (_, _) => Apply();
        ShelfOnTop.Unchecked += (_, _) => Apply();
        PadOnTop.Checked += (_, _) => Apply();
        PadOnTop.Unchecked += (_, _) => Apply();

        ClearButton.Click += (_, _) =>
        {
            _store.Clear();
            _store.Save();
            UpdateCount();
        };

        PadPath.Text = "Kept in " + new ScratchpadBuffer().FilePath;
        ShortcutText.Text =
            "Ctrl+Alt+D shows the shelf, Ctrl+Alt+N the scratchpad. " +
            "Pressing the same keys again puts the window away.";

        UpdateCount();
    }

    private void Apply()
    {
        _options.ShelfOnTop = ShelfOnTop.IsChecked == true;
        _options.ScratchpadOnTop = PadOnTop.IsChecked == true;
        _changed();
    }

    private void UpdateCount()
    {
        var count = _store.Count;

        ShelfCount.Text = count switch
        {
            0 => "The shelf is empty. It is kept in " + _store.FilePath,
            1 => "1 item on the shelf, kept in " + _store.FilePath,
            _ => count.ToString(CultureInfo.CurrentCulture) + " items on the shelf, kept in " + _store.FilePath,
        };

        ClearButton.IsEnabled = count > 0;
    }
}
