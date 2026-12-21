// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Islet.Core;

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

        SwitcherBox.IsChecked = _options.SwitcherEnabled;
        TabsBox.IsChecked = _options.TabsEnabled;
        QuitBox.IsChecked = _options.QuitOnCloseEnabled;
        ProtectBox.IsChecked = _options.CloseProtectionEnabled;
        UnsavedOnlyBox.IsChecked = _options.ConfirmOnlyWhenTitleLooksUnsaved;

        foreach (var (position, button) in _buttons)
        {
            ShowShortcut(button, position, _options.ShortcutFor(position).ToDisplayString());
        }

        _loading = false;

        ShowAppLists();
        RefreshCandidates();
    }

    // ---- the four window features --------------------------------------

    private void OnFeatureChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        _options.SwitcherEnabled = SwitcherBox.IsChecked == true;
        _options.TabsEnabled = TabsBox.IsChecked == true;
        _options.QuitOnCloseEnabled = QuitBox.IsChecked == true;
        _options.CloseProtectionEnabled = ProtectBox.IsChecked == true;
        _options.ConfirmOnlyWhenTitleLooksUnsaved = UnsavedOnlyBox.IsChecked == true;

        _module.ApplyOptions(_options);
    }

    private void OnRefreshCandidates(object sender, RoutedEventArgs e) => RefreshCandidates();

    /// <summary>
    /// The programs with a window open right now, for the two pickers.
    ///
    /// A list of what is running rather than a file browser: nobody knows where
    /// their chat application's executable lives, and everybody can pick its name
    /// out of a list. One entry per program, not per window.
    /// </summary>
    private void RefreshCandidates()
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var window in WindowList.Visible())
        {
            if (string.IsNullOrEmpty(window.ExecutablePath)) continue;
            seen.TryAdd(window.ExecutablePath, window.App);
        }

        var entries = seen
            .Select(pair => new AppChoice(pair.Key, pair.Value))
            .OrderBy(choice => choice.Name, StringComparer.CurrentCulture)
            .ToList();

        FillPicker(QuitCandidates, entries);
        FillPicker(ProtectCandidates, entries);
    }

    private static void FillPicker(ComboBox picker, List<AppChoice> entries)
    {
        var chosen = picker.SelectedItem as AppChoice;

        picker.ItemsSource = entries;
        picker.DisplayMemberPath = nameof(AppChoice.Name);

        if (chosen is not null)
        {
            picker.SelectedItem = entries.Find(entry =>
                string.Equals(entry.Path, chosen.Path, StringComparison.OrdinalIgnoreCase));
        }

        if (picker.SelectedItem is null && entries.Count > 0) picker.SelectedIndex = 0;
    }

    private void OnAddQuitApp(object sender, RoutedEventArgs e)
    {
        if (QuitCandidates.SelectedItem is not AppChoice choice) return;
        if (!SnapOptions.AddTo(_options.QuitOnCloseApps, choice.Path)) return;

        _module.ApplyOptions(_options);
        ShowAppLists();
        Say($"{choice.Name} will be ended when its last window closes.");
    }

    private void OnAddProtectedApp(object sender, RoutedEventArgs e)
    {
        if (ProtectCandidates.SelectedItem is not AppChoice choice) return;
        if (!SnapOptions.AddTo(_options.ProtectedApps, choice.Path)) return;

        _module.ApplyOptions(_options);
        ShowAppLists();
        Say($"Islet will ask before its own close shortcut closes a {choice.Name} window.");
    }

    /// <summary>Draws both per-application lists, each row with a way out of it.</summary>
    private void ShowAppLists()
    {
        QuitList.ItemsSource = BuildAppRows(_options.QuitOnCloseApps);
        ProtectList.ItemsSource = BuildAppRows(_options.ProtectedApps);
    }

    private List<UIElement> BuildAppRows(List<string> paths)
    {
        var rows = new List<UIElement>(paths.Count);

        foreach (var path in paths)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = WindowList.NameOf(path),
                FontSize = TypeScale.Body,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,

                // The full path, because two programs can share a name and the
                // list is written against the path.
                ToolTip = path,
                Margin = new Thickness(0, 0, 12, 0),
            };

            var remove = new Button { Content = "Remove", Padding = new Thickness(12, 4, 12, 4), FontSize = TypeScale.Body };

            var captured = path;
            var list = paths;

            remove.Click += (_, _) =>
            {
                SnapOptions.RemoveFrom(list, captured);
                _module.ApplyOptions(_options);
                ShowAppLists();
            };

            Grid.SetColumn(label, 0);
            Grid.SetColumn(remove, 1);
            row.Children.Add(label);
            row.Children.Add(remove);

            rows.Add(row);
        }

        return rows;
    }

    /// <summary>One program in a picker: what to call it, and the path it is stored as.</summary>
    private sealed record AppChoice(string Path, string Name);

    private void BuildRows()
    {
        foreach (var position in SnapPositions.All)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = SnapPositions.Label(position),
                FontSize = TypeScale.Body,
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

        ShowShortcut(button, position, "Press keys…");
        button.SetResourceReference(Control.BackgroundProperty, "AccentSoft");
        button.SetResourceReference(Control.BorderBrushProperty, "Accent");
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

        ShowShortcut(button, position, _options.ShortcutFor(position).ToDisplayString());
        button.ClearValue(BackgroundProperty);
        button.ClearValue(BorderBrushProperty);
    }


    /// <summary>
    /// Puts <paramref name="text"/> on a shortcut button and, at the same time, gives
    /// the button a spoken name that begins with what the shortcut actually does.
    ///
    /// <para>Printed, each button sits in a row whose left column names the position,
    /// so the button only has to show the keys. Heard, the label is never read: the
    /// page was seventeen buttons in a row announcing "Control Alt Shift Left, button"
    /// and nothing to say which one moved a window where. The two are set together so
    /// that the name cannot be left behind when the keys change.</para>
    /// </summary>
    /// <param name="button">The button to label.</param>
    /// <param name="position">The snap position the button records a shortcut for.</param>
    /// <param name="text">What to print on the button.</param>
    private static void ShowShortcut(Button button, SnapPosition position, string text)
    {
        button.Content = text;
        AutomationProperties.SetName(button, SnapPositions.Label(position) + ", shortcut " + text);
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
