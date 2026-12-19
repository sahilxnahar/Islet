// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Islet.Modules.Snap;

/// <summary>
/// The page the host puts in the settings window: the switch, the gap, and the
/// sixteen shortcuts.
///
/// Each shortcut is recorded by pressing it rather than typed, which is the only
/// way a person can tell Ctrl+Alt+NumPad5 from Ctrl+Alt+5. That means the module
/// has to let go of its shortcuts while the page is listening: a registered hot
/// key is swallowed by Windows before any application sees the key, this one
/// included.
/// </summary>
public partial class SnapSettingsView : UserControl
{
    private readonly SnapOptions _options;
    private readonly SnapModule _module;
    private readonly Dictionary<SnapPosition, Button> _buttons = [];

    private SnapPosition? _listening;
    private bool _loading;

    internal SnapSettingsView(SnapOptions options, SnapModule module)
    {
        _options = options;
        _module = module;

        InitializeComponent();

        BuildRows();
        LoadValues();
        ShowRejections();
    }

    private void LoadValues()
    {
        _loading = true;

        EnabledBox.IsChecked = _options.Enabled;
        GapBox.Text = _options.Gap.ToString(CultureInfo.CurrentCulture);

        foreach (var (position, button) in _buttons)
        {
            button.Content = _options.ShortcutFor(position).ToDisplayString();
        }

        _loading = false;
    }

    private void BuildRows()
    {
        foreach (var position in SnapPositions.All)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = SnapPositions.Label(position),
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
            };

            var button = new Button
            {
                Style = (Style)FindResource("ShortcutButton"),
                MinWidth = 132,
                Tag = position,
                Focusable = true,
            };

            button.Click += OnRecordClick;
            button.PreviewKeyDown += OnRecordKey;
            button.LostKeyboardFocus += OnRecordLostFocus;

            Grid.SetColumn(label, 0);
            Grid.SetColumn(button, 1);
            row.Children.Add(label);
            row.Children.Add(button);

            _buttons[position] = button;
            ShortcutRows.Children.Add(row);
        }
    }

    // ------------------------------------------------------------------

    private void OnEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        _options.Enabled = EnabledBox.IsChecked == true;
        _module.ApplyOptions(_options);
    }

    private void OnGapChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        // A gap bigger than this is not a gap, it is a margin, and a negative one
        // would push windows off their monitor.
        var gap = int.TryParse(GapBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var parsed)
            ? Math.Clamp(parsed, 0, 64)
            : _options.Gap;

        GapBox.Text = gap.ToString(CultureInfo.CurrentCulture);

        if (gap == _options.Gap) return;

        _options.Gap = gap;
        _module.ApplyOptions(_options);
    }

    private void OnResetAll(object sender, RoutedEventArgs e)
    {
        _options.Shortcuts.Clear();
        _module.ApplyOptions(_options);

        LoadValues();
        ShowRejections();
        Say("Back to the shipped shortcuts.");
    }

    // ---- recording -----------------------------------------------------

    private void OnRecordClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var position = (SnapPosition)button.Tag;

        if (_listening == position)
        {
            StopListening();
            return;
        }

        StopListening();

        _listening = position;

        // Let go of every shortcut, or the key being recorded never arrives.
        _module.SuspendShortcuts();

        button.Content = "Press keys…";
        button.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x47));
        button.BorderBrush = new SolidColorBrush(Color.FromRgb(0x7D, 0xD3, 0xFC));
        button.Focus();

        Say("Press the keys for " + SnapPositions.Label(position).ToLowerInvariant() + ".");
    }

    private void OnRecordKey(object sender, KeyEventArgs e)
    {
        if (_listening is not { } position) return;

        e.Handled = true;

        // Alt-combinations arrive as Key.System with the real key alongside, and
        // an IME can swallow the key the same way.
        var key = e.Key;
        if (key == Key.System) key = e.SystemKey;
        if (key == Key.ImeProcessed) key = e.ImeProcessedKey;

        var modifiers = Keyboard.Modifiers;

        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            StopListening();
            Say("Left as it was.");
            return;
        }

        // Delete on its own clears the shortcut. With a modifier held it is a
        // shortcut like any other, so the bare press is the only way to unbind.
        if (modifiers == ModifierKeys.None && key is Key.Delete or Key.Back)
        {
            _options.SetShortcut(position, SnapShortcut.None);
            Commit(position, "Removed.");
            return;
        }

        if (!SnapShortcut.FromKeyPress(key, modifiers, out var pressed)) return;

        var shortcut = pressed.Value;

        if (!shortcut.IsUsable)
        {
            Say("A shortcut needs Ctrl, Alt or the Windows key, or it would swallow that key everywhere.");
            return;
        }

        if (_options.PositionUsing(shortcut, position) is { } clash)
        {
            Say($"{shortcut.ToDisplayString()} is already {SnapPositions.Label(clash).ToLowerInvariant()}.");
            return;
        }

        _options.SetShortcut(position, shortcut);
        Commit(position, shortcut.ToDisplayString() + " it is.");
    }

    private void OnRecordLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Clicking elsewhere means the user changed their mind; keeping the button
        // lit and the module's shortcuts released would be a trap.
        if (_listening is not null) StopListening();
    }

    /// <summary>Saves, re-claims the shortcuts, and puts the page back to normal.</summary>
    private void Commit(SnapPosition position, string message)
    {
        _listening = null;

        // ApplyOptions saves and re-registers, which is also what ends the
        // suspension started when recording began.
        _module.ApplyOptions(_options);

        Reset(position);
        ShowRejections();
        Say(message);
    }

    private void StopListening()
    {
        if (_listening is not { } position) return;

        _listening = null;
        Reset(position);

        _module.ResumeShortcuts();
    }

    private void Reset(SnapPosition position)
    {
        if (!_buttons.TryGetValue(position, out var button)) return;

        button.Content = _options.ShortcutFor(position).ToDisplayString();
        button.ClearValue(BackgroundProperty);
        button.ClearValue(BorderBrushProperty);
    }

    private void Say(string message) => StatusText.Text = message;

    /// <summary>
    /// Names the shortcuts Windows refused. Without this they simply do nothing,
    /// which reads as the module being broken rather than as a collision.
    /// </summary>
    private void ShowRejections()
    {
        var rejected = _module.RejectedShortcuts;

        if (rejected.Count == 0 || !_module.IsRunning)
        {
            ClashCard.Visibility = Visibility.Collapsed;
            return;
        }

        var lines = rejected.Select(r =>
            $"{r.Shortcut.ToDisplayString()} — {SnapPositions.Label(r.Position).ToLowerInvariant()}");

        ClashText.Text =
            "Another program is already using these, so they do nothing here. Pick different keys:\n\n" +
            string.Join("\n", lines);

        ClashCard.Visibility = Visibility.Visible;
    }
}
