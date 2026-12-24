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

        AppsBox.IsChecked = _settings.SearchApps;
        AppsBox.Checked += (_, _) => SaveSearch(apps: true);
        AppsBox.Unchecked += (_, _) => SaveSearch(apps: false);

        FilesBox.IsChecked = _settings.SearchFiles;
        FilesBox.Checked += (_, _) => SaveSearch(files: true);
        FilesBox.Unchecked += (_, _) => SaveSearch(files: false);

        foreach (var count in new[] { 5, 7, 9, 12, 16 })
            ResultCount.Items.Add(count.ToString(CultureInfo.CurrentCulture));

        ResultCount.SelectedItem = _settings.MaxResults.ToString(CultureInfo.CurrentCulture);
        if (ResultCount.SelectedItem is null) ResultCount.SelectedIndex = 2;
        ResultCount.SelectionChanged += OnResultCountChanged;

        // Ask the settings object what it ships with rather than repeating it.
        // The literal that used to be here said "Ctrl+Space" and stayed saying it
        // after the default moved, so Reset would have handed the old binding
        // back -- the one case where a user is most sure of what they are getting.
        ResetButton.Click += (_, _) => Apply(new PaletteSettings().Shortcut);
        ForgetButton.Click += (_, _) =>
        {
            _settings.Recent.Clear();
            _settings.Save();
            ForgetButton.Content = "Forgotten";
        };

        PluginsCard.Show(module.Plugins);

        RefreshShortcutStatus();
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

        if (result.Ok || result.Outcome == HotKeyOutcome.Refused)
        {
            _settings.Save();
            RefreshShortcutStatus();
            return;
        }

        // A clash leaves the old shortcut in place rather than leaving the palette
        // with no way in at all. The message about the combination that was refused
        // would otherwise be lost by the re-registration below, which succeeds, so
        // it is kept and shown against the shortcut the user is left with.
        var refusal = result.Message;

        _settings.Shortcut = previous;
        ShortcutBox.Text = previous;
        _module.ApplyShortcut();

        RefreshShortcutStatus();
        ShortcutStatus.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        ShortcutStatus.Text = refusal + $" Still on {previous}.";
    }

    /// <summary>
    /// Draws how the shortcut actually stands, asked of the module each time
    /// rather than captured.
    ///
    /// This used to take a <see cref="HotKeyResult"/> and treat
    /// <c>Outcome == Registered</c> as the good case. That is the struct's default,
    /// so a page opened before the module had ever asked Windows for anything drew
    /// the accent-coloured everything-is-fine line — the same defect the clipboard
    /// module had, on the surface a user actually looks at. A settings page that
    /// cannot say a setting is not in force is worse than no page, because it
    /// answers the question wrongly instead of not at all.
    /// </summary>
    private void RefreshShortcutStatus()
    {
        var state = _module.ShortcutState;

        // Three states, three colours. An amber warning for a combination the user
        // chose to switch off would be crying wolf; silence about one another
        // program has taken is the bug being fixed.
        ShortcutStatus.SetResourceReference(TextBlock.ForegroundProperty, state switch
        {
            PaletteShortcutState.Live => "Accent",
            PaletteShortcutState.ModuleOff => "Faint",
            _ => "Warn",
        });

        ShortcutStatus.Text = _module.ShortcutMessage;
    }

    private void SaveConfirm(bool on)
    {
        if (_loading) return;

        _settings.ConfirmRiskyCommands = on;
        _settings.Save();
    }

    private void SaveSearch(bool? apps = null, bool? files = null)
    {
        if (_loading) return;

        _settings.SearchApps = apps ?? _settings.SearchApps;
        _settings.SearchFiles = files ?? _settings.SearchFiles;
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
