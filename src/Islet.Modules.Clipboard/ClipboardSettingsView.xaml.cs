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
    /// <summary>
    /// What the "after N seconds" box is filled with the first time it is switched
    /// on. Ninety seconds is roughly what password managers use for the same job:
    /// long enough to copy something and go and find the field it belongs in, short
    /// enough to be worth doing.
    /// </summary>
    private const int DefaultAutoClearSeconds = 90;

    private readonly ClipboardOptions _options;
    private readonly Action _clearHistory;
    private readonly Action _hotkeyChanged;
    private readonly Action _autoClearChanged;
    private readonly Func<bool> _hotkeyUnavailable;

    private string _pendingHotkey;

    /// <param name="hotkeyUnavailable">
    /// Whether Windows refused the combination, asked live rather than passed as a
    /// value: this page can be opened before the module has started, and the answer
    /// changes when the hotkey is saved.
    /// </param>
    internal ClipboardSettingsView(
        ClipboardOptions options,
        Action clearHistory,
        Action hotkeyChanged,
        Action autoClearChanged,
        Func<bool> hotkeyUnavailable)
    {
        _options = options;
        _clearHistory = clearHistory;
        _hotkeyChanged = hotkeyChanged;
        _autoClearChanged = autoClearChanged;
        _hotkeyUnavailable = hotkeyUnavailable;
        _pendingHotkey = options.Hotkey;

        InitializeComponent();

        HotkeyBox.Text = _pendingHotkey;
        ShowHotkeyState();
        MaxEntriesBox.Text = _options.MaxEntries.ToString(CultureInfo.CurrentCulture);
        MaxImagesBox.Text = _options.MaxImageEntries.ToString(CultureInfo.CurrentCulture);
        IgnoredAppsBox.Text = string.Join(Environment.NewLine, _options.IgnoredApps);

        CleanLinksBox.IsChecked = _options.CleanLinks;
        AnnounceCleanedBox.IsChecked = _options.AnnounceCleanedLinks;

        PasteInOrderBox.IsChecked = _options.PasteInOrder;

        AutoClearTimerBox.IsChecked = _options.AutoClearAfterSeconds > 0;
        AutoClearSecondsBox.Text = (_options.AutoClearAfterSeconds > 0
            ? _options.AutoClearAfterSeconds
            : DefaultAutoClearSeconds).ToString(CultureInfo.CurrentCulture);
        AutoClearLockBox.IsChecked = _options.AutoClearOnLock;
        AutoClearSleepBox.IsChecked = _options.AutoClearOnSleep;

        // "Tell me" is meaningless on its own, and a live control that does nothing
        // is a worse explanation than a greyed-out one.
        CleanLinksBox.Checked += (_, _) => SyncEnabled();
        CleanLinksBox.Unchecked += (_, _) => SyncEnabled();
        AutoClearTimerBox.Checked += (_, _) => SyncEnabled();
        AutoClearTimerBox.Unchecked += (_, _) => SyncEnabled();
        SyncEnabled();

        HotkeyBox.PreviewKeyDown += OnHotkeyKeyDown;
        SaveButton.Click += (_, _) => Save();
        ClearButton.Click += (_, _) => ClearHistory();
    }

    /// <summary>
    /// Says so when Windows would not give us the combination the box is showing.
    ///
    /// <para>Without this the page showed the shortcut exactly as it does when it
    /// works — the same text, no warning — which is the one surface the user looks
    /// at when the shortcut does nothing. A settings page that cannot tell you a
    /// setting is not in force is worse than no settings page, because it answers
    /// the question wrongly instead of not at all.</para>
    /// </summary>
    private void ShowHotkeyState()
    {
        if (!_hotkeyUnavailable())
        {
            HotkeyWarning.Visibility = System.Windows.Visibility.Collapsed;
            return;
        }

        HotkeyWarning.Text =
            $"Another app is already holding {_options.Hotkey}, so Islet could not claim it and " +
            "this shortcut does nothing. Pick a different combination, or open the history from " +
            "the tray icon.";
        HotkeyWarning.Visibility = System.Windows.Visibility.Visible;
    }

    private void SyncEnabled()
    {
        AnnounceCleanedBox.IsEnabled = CleanLinksBox.IsChecked == true;
        AutoClearSecondsBox.IsEnabled = AutoClearTimerBox.IsChecked == true;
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

        _options.CleanLinks = CleanLinksBox.IsChecked == true;
        _options.AnnounceCleanedLinks = AnnounceCleanedBox.IsChecked == true;
        _options.PasteInOrder = PasteInOrderBox.IsChecked == true;

        if (AutoClearTimerBox.IsChecked == true &&
            int.TryParse(AutoClearSecondsBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var seconds))
        {
            // Floor of ten seconds. Anything shorter is a clipboard that empties
            // itself before the user has crossed the screen to paste it, which
            // reads as a bug rather than as a setting.
            _options.AutoClearAfterSeconds = Math.Clamp(seconds, 10, 24 * 60 * 60);
        }
        else
        {
            _options.AutoClearAfterSeconds = 0;
        }

        AutoClearSecondsBox.Text = (_options.AutoClearAfterSeconds > 0
            ? _options.AutoClearAfterSeconds
            : DefaultAutoClearSeconds).ToString(CultureInfo.CurrentCulture);
        AutoClearTimerBox.IsChecked = _options.AutoClearAfterSeconds > 0;

        _options.AutoClearOnLock = AutoClearLockBox.IsChecked == true;
        _options.AutoClearOnSleep = AutoClearSleepBox.IsChecked == true;

        _options.Save();
        if (hotkeyMoved) _hotkeyChanged();

        // After the re-registration, not before: _hotkeyChanged is what tries to
        // claim the new combination, so this is the first moment the answer is
        // about the hotkey now saved. A user who moves off a combination another
        // app was holding should see the warning go away without reopening the
        // page, and one who moves onto a taken combination should see it appear.
        ShowHotkeyState();

        // Always, not only when something changed: this is what attaches and
        // detaches the session and power hooks, and getting it wrong in the "off"
        // direction leaves a feature running after it was switched off.
        _autoClearChanged();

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
