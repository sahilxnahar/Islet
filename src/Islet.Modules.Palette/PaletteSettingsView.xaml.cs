// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Palette;

/// <summary>
/// The palette's page in the settings window.
///
/// The shortcut field records rather than reads: you click it and press the
/// combination, which is the only way of choosing a shortcut that does not involve
/// explaining to someone how to spell "Ctrl+Shift+Space".
/// </summary>
public partial class PaletteSettingsView : UserControl
{
    private readonly PaletteModule _module;
    private readonly PaletteSettings _settings;
    private bool _loading = true;

    public PaletteSettingsView(PaletteModule module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _settings = module.Settings;

        InitializeComponent();

        ShortcutBox.Text = _settings.Shortcut;
        ShortcutBox.PreviewKeyDown += OnShortcutKey;

        ConfirmBox.IsChecked = _settings.ConfirmRiskyCommands;
        ConfirmBox.Checked += (_, _) => SaveConfirm(true);
        ConfirmBox.Unchecked += (_, _) => SaveConfirm(false);

        foreach (var count in new[] { 5, 7, 9, 12, 16 })
            ResultCount.Items.Add(count.ToString(CultureInfo.CurrentCulture));

        ResultCount.SelectedItem = _settings.MaxResults.ToString(CultureInfo.CurrentCulture);
        if (ResultCount.SelectedItem is null) ResultCount.SelectedIndex = 2;
        ResultCount.SelectionChanged += OnResultCountChanged;

        ResetButton.Click += (_, _) => Apply("Ctrl+Space");
        ForgetButton.Click += (_, _) =>
        {
            _settings.Recent.Clear();
            _settings.Save();
            ForgetButton.Content = "Forgotten";
        };

        ShowResult(_module.LastShortcutResult);
        _loading = false;
    }

    /// <summary>
    /// Swallows the key and turns it into a shortcut. Tab is left alone so the
    /// field can still be left by keyboard, and a bare modifier is ignored because
    /// it is halfway through a combination rather than a combination.
    /// </summary>
    private void OnShortcutKey(object sender, KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return;

        e.Handled = true;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            return;
        }

        if (key == Key.Escape)
        {
            ShortcutBox.Text = _settings.Shortcut;
            return;
        }

        var modifiers = HotKeyModifiers.None;
        var pressed = Keyboard.Modifiers;
        if (pressed.HasFlag(ModifierKeys.Control)) modifiers |= HotKeyModifiers.Control;
        if (pressed.HasFlag(ModifierKeys.Alt)) modifiers |= HotKeyModifiers.Alt;
        if (pressed.HasFlag(ModifierKeys.Shift)) modifiers |= HotKeyModifiers.Shift;
        if (pressed.HasFlag(ModifierKeys.Windows)) modifiers |= HotKeyModifiers.Windows;

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0) return;

        Apply(new HotKey(modifiers, virtualKey).ToString());
    }

    private void Apply(string shortcut)
    {
        ShortcutBox.Text = shortcut;

        var previous = _settings.Shortcut;
        _settings.Shortcut = shortcut;

        var result = _module.ApplyShortcut();
        ShowResult(result);

        if (result.Ok || result.Outcome == HotKeyOutcome.Refused)
        {
            _settings.Save();
            return;
        }

        // A clash leaves the old shortcut in place rather than leaving the palette
        // with no way in at all.
        _settings.Shortcut = previous;
        ShortcutBox.Text = previous;
        _module.ApplyShortcut();
    }

    private void ShowResult(HotKeyResult result)
    {
        if (result.Outcome == HotKeyOutcome.Registered)
        {
            ShortcutStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x7D, 0xD3, 0xFC));
            ShortcutStatus.Text = "Click the box and press a combination to change it.";
            return;
        }

        if (string.IsNullOrEmpty(result.Message))
        {
            ShortcutStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x83, 0x96));
            ShortcutStatus.Text = "Click the box and press a combination to change it.";
            return;
        }

        ShortcutStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
        ShortcutStatus.Text = result.Message;
    }

    private void SaveConfirm(bool on)
    {
        if (_loading) return;

        _settings.ConfirmRiskyCommands = on;
        _settings.Save();
    }

    private void OnResultCountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (ResultCount.SelectedItem is not string text) return;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var count)) return;

        _settings.MaxResults = count;
        _settings.Save();
        Log.Write("Palette: showing " + text + " results");
    }
}
