// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;

namespace Islet.Modules.Clipboard;

/// <summary>
/// The module's page in the settings window.
///
/// Plain controls and an explicit Save, rather than two-way binding: changing the
/// hotkey has to unregister the old one and claim the new one, and doing that on
/// every keystroke in a text box would fight the user for their own keyboard.
/// </summary>
public partial class ClipboardSettingsView : UserControl
{
    private readonly ClipboardOptions _options;
    private readonly Action _clearHistory;
    private readonly Action _hotkeyChanged;

    private string _pendingHotkey;

    internal ClipboardSettingsView(ClipboardOptions options, Action clearHistory, Action hotkeyChanged)
    {
        _options = options;
        _clearHistory = clearHistory;
        _hotkeyChanged = hotkeyChanged;
        _pendingHotkey = options.Hotkey;

        InitializeComponent();

        HotkeyBox.Text = _pendingHotkey;
        MaxEntriesBox.Text = _options.MaxEntries.ToString(CultureInfo.CurrentCulture);
        MaxImagesBox.Text = _options.MaxImageEntries.ToString(CultureInfo.CurrentCulture);
        IgnoredAppsBox.Text = string.Join(Environment.NewLine, _options.IgnoredApps);

        HotkeyBox.PreviewKeyDown += OnHotkeyKeyDown;
        SaveButton.Click += (_, _) => Save();
        ClearButton.Click += (_, _) => ClearHistory();
    }

    /// <summary>
    /// Reads a combination straight from the keyboard. PreviewKeyDown rather than
    /// KeyDown because the text box would otherwise act on the keys first, and
    /// modifiers have to be ignored on their own or the box would settle on "Ctrl"
    /// the moment Ctrl went down.
    /// </summary>
    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None)
        {
            HotkeyWarning.Text = "A global shortcut needs Ctrl, Alt or Shift — a bare key would be swallowed everywhere.";
            HotkeyWarning.Visibility = System.Windows.Visibility.Visible;
            return;
        }

        var parts = new List<string>(4);
        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        parts.Add(key.ToString());

        _pendingHotkey = string.Join('+', parts);
        HotkeyBox.Text = _pendingHotkey;
        HotkeyWarning.Visibility = System.Windows.Visibility.Collapsed;
    }

    private void Save()
    {
        var hotkeyMoved = !string.Equals(_options.Hotkey, _pendingHotkey, StringComparison.Ordinal);

        if (ClipboardOptions.TryParseHotkey(_pendingHotkey, out _, out _))
        {
            _options.Hotkey = _pendingHotkey;
        }
        else
        {
            hotkeyMoved = false;
            HotkeyBox.Text = _options.Hotkey;
        }

        if (int.TryParse(MaxEntriesBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var max))
            _options.MaxEntries = Math.Clamp(max, 1, 5000);

        if (int.TryParse(MaxImagesBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var images))
            _options.MaxImageEntries = Math.Clamp(images, 0, 500);

        MaxEntriesBox.Text = _options.MaxEntries.ToString(CultureInfo.CurrentCulture);
        MaxImagesBox.Text = _options.MaxImageEntries.ToString(CultureInfo.CurrentCulture);

        _options.IgnoredApps = [.. IgnoredAppsBox.Text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(StripExeSuffix)
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

        IgnoredAppsBox.Text = string.Join(Environment.NewLine, _options.IgnoredApps);

        _options.Save();
        if (hotkeyMoved) _hotkeyChanged();

        SavedNote.Text = "Saved";
    }

    /// <summary>
    /// Process names have no extension, but everyone types one. Accept both rather
    /// than silently never matching.
    /// </summary>
    private static string StripExeSuffix(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private void ClearHistory()
    {
        _clearHistory();
        SavedNote.Text = "History cleared";
    }
}
