// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// One place to see and change every shortcut Islet holds.
///
/// Recording rather than typing: a text box asking for "Ctrl+Shift+V" makes people
/// guess at spelling and lets them save something that was never going to work.
/// Pressing the keys cannot be spelled wrong, and it shows immediately when the
/// combination is already taken.
/// </summary>
public sealed class ShortcutsView : UserControl
{
    private readonly ShortcutRegistry _registry;
    private readonly StackPanel _list = new();
    private RecorderButton? _recording;

    public ShortcutsView(ShortcutRegistry registry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };

        root.Children.Add(new TextBlock
        {
            Text = "Press a shortcut to change it. Press Escape to leave it alone, "
                 + "or Backspace to take the shortcut away.",
            Style = (Style)Application.Current.FindResource("Hint"),
            Margin = new Thickness(0, 0, 0, 16),
            TextWrapping = TextWrapping.Wrap,
        });

        root.Children.Add(_list);
        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root,
        };

        Rebuild();
        _registry.Changed += OnRegistryChanged;
        Unloaded += (_, _) => _registry.Changed -= OnRegistryChanged;
    }

    private void OnRegistryChanged(object? sender, EventArgs e)
    {
        // The registry fires on whichever thread rebound the key; the list is ours.
        if (!Dispatcher.CheckAccess()) Dispatcher.BeginInvoke(Rebuild);
        else Rebuild();
    }

    private void Rebuild()
    {
        // Rebuilding wholesale while someone is mid-recording would snatch the
        // keyboard out from under them.
        if (_recording is not null) return;

        _list.Children.Clear();

        var bindings = _registry.Bindings;
        if (bindings.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "No module with a shortcut is running.",
                Style = (Style)Application.Current.FindResource("Hint"),
            });
            return;
        }

        // Bindings arrive in the order their modules registered, so rows that share a
        // group are not necessarily next to each other: three modules register under
        // "Tools" and two under "Islet". Starting a new card whenever the group differs
        // from the previous row therefore produced a page with two separate TOOLS cards,
        // which reads as a bug in the list rather than as two groups. Collect by name,
        // and keep each group where it first appeared so the order still follows the
        // sidebar rather than the alphabet.
        var groups = new List<(string Name, StackPanel Rows)>();

        foreach (var binding in bindings)
        {
            var name = binding.Action.Group;
            var slot = groups.FindIndex(g => string.Equals(g.Name, name, StringComparison.Ordinal));

            if (slot < 0)
            {
                groups.Add((name, new StackPanel()));
                slot = groups.Count - 1;
            }

            groups[slot].Rows.Children.Add(Row(binding));
        }

        foreach (var (name, rows) in groups) _list.Children.Add(Card(name, rows));
    }

    private Grid Row(ShortcutBinding binding)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var actionName = new TextBlock
        {
            Text = binding.Action.Name,
            TextWrapping = TextWrapping.Wrap,
        };
        actionName.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        label.Children.Add(actionName);

        // Only say something when there is something to say. A row that reads
        // "working" under every shortcut is noise; a row that explains why a key
        // did nothing is the whole point.
        if (binding.IsBroken)
        {
            var why = new TextBlock
            {
                Text = binding.Message,
                Style = (Style)Application.Current.FindResource("Hint"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0),
            };
            why.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            label.Children.Add(why);
        }


        // A second kind of problem, and the quieter one. The block above fires
        // when Windows refused the registration. This fires when it accepted —
        // which proves only that Islet asked first, not that the combination was
        // going spare. Shown in the ordinary hint colour rather than the warning
        // colour: nothing is broken, and taking a key on purpose is allowed.
        var shadows = ShadowedShortcuts.Warning(binding.Current);
        if (!binding.Current.IsEmpty && shadows is not null)
        {
            var note = new TextBlock
            {
                Text = shadows,
                Style = (Style)Application.Current.FindResource("Hint"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0),
            };
            label.Children.Add(note);
        }

        Grid.SetColumn(label, 0);
        grid.Children.Add(label);

        var recorder = new RecorderButton(binding, this);
        Grid.SetColumn(recorder, 1);
        grid.Children.Add(recorder);

        var reset = new Button
        {
            Content = "Reset",
            Style = (Style)Application.Current.FindResource("GhostButton"),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            // Nothing to reset to, and nothing to reset from: hide rather than
            // offer a button that would do nothing.
            Visibility = binding.IsDefault ? Visibility.Hidden : Visibility.Visible,
            ToolTip = binding.Action.Default.IsEmpty
                ? "Take the shortcut away again"
                : "Back to " + binding.Action.Default.ToString(),
        };
        AutomationProperties.SetName(reset, "Reset the shortcut for " + binding.Action.Name);
        reset.Click += (_, _) => _registry.ResetToDefault(binding.Action.Id);
        Grid.SetColumn(reset, 2);
        grid.Children.Add(reset);

        return grid;
    }

    /// <summary>Called by the recorder when a combination has been pressed.</summary>
    private void Commit(RecorderButton recorder, HotKey key)
    {
        var id = recorder.Binding.Action.Id;
        _recording = null;

        if (key == recorder.Binding.Current)
        {
            Rebuild();
            return;
        }

        var holder = _registry.WhoHolds(key, id);
        if (holder is not null)
        {
            var answer = MessageBox.Show(
                Window.GetWindow(this)!,
                $"{key} is already used by \u201c{holder.Name}\u201d.\n\n"
                + "Take it for this one instead? That one will be left with no shortcut.",
                "Islet",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.OK)
            {
                Rebuild();
                return;
            }

            _registry.Rebind(holder.Id, default);
        }

        var result = _registry.Rebind(id, key);
        Rebuild();

        // Windows refusing is common enough to deserve a real explanation: it owns
        // a long list of Win+key combinations, and any other running program may
        // already hold what was just pressed.
        if (!result.Ok && !key.IsEmpty)
        {
            MessageBox.Show(
                Window.GetWindow(this)!,
                result.Message + "\n\nThe shortcut has been remembered, so it will "
                + "start working if that program stops using it.",
                "Islet", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void Cancel()
    {
        _recording = null;
        Rebuild();
    }

    private static Border Card(string heading, UIElement content)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = heading.ToUpperInvariant(),
            Style = (Style)Application.Current.FindResource("Heading"),
        });
        stack.Children.Add(content);

        return new Border
        {
            Style = (Style)Application.Current.FindResource("Card"),
            Child = stack,
            Margin = new Thickness(0, 0, 0, 16),
        };
    }

    /// <summary>
    /// The button that shows a shortcut and records a new one. It takes the
    /// keyboard while armed so that the combination being pressed cannot also
    /// trigger whatever it is currently bound to.
    /// </summary>
    private sealed class RecorderButton : Button
    {
        private static readonly HashSet<Key> ModifierKeys =
        [
            Key.LeftCtrl, Key.RightCtrl,
            Key.LeftShift, Key.RightShift,
            Key.LeftAlt, Key.RightAlt,
            Key.LWin, Key.RWin,
            Key.System,
        ];

        private readonly ShortcutsView _owner;
        private bool _armed;

        public ShortcutBinding Binding { get; }

        public RecorderButton(ShortcutBinding binding, ShortcutsView owner)
        {
            Binding = binding;
            _owner = owner;

            Style = (Style)Application.Current.FindResource("GhostButton");
            MinWidth = 150;
            VerticalAlignment = VerticalAlignment.Center;
            Focusable = true;

            Show();
            Click += (_, _) => Arm();
            LostKeyboardFocus += (_, _) => { if (_armed) Disarm(); };
        }

        private void Show()
        {
            var text = Binding.Current.IsEmpty ? "Not set" : Binding.Current.ToString();
            Content = text;

            // Printed, the action is the first column of the same row and the button
            // only has to show the keys. Heard, the column is never read: this page
            // was eight buttons in a row all saying "Not set, button". The spoken name
            // carries the action, and the reason a shortcut is not working — which is
            // the whole point of the warning line beside it — goes in the description,
            // because that line is not a tab stop either.
            AutomationProperties.SetName(this, Binding.Action.Name + ", shortcut " + text);
            AutomationProperties.SetHelpText(this, Binding.IsBroken ? Binding.Message : string.Empty);
            SetResourceReference(ForegroundProperty,
                Binding.IsBroken ? "Warn" : Binding.Current.IsEmpty ? "Muted" : "Ink");
        }

        private void Arm()
        {
            _armed = true;
            _owner._recording = this;
            Content = "Press keys\u2026";
            SetResourceReference(ForegroundProperty, "Accent");
            Keyboard.Focus(this);
        }

        private void Disarm()
        {
            _armed = false;
            if (ReferenceEquals(_owner._recording, this)) _owner.Cancel();
            else Show();
        }

        protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
        {
            ArgumentNullException.ThrowIfNull(e);

            if (!_armed)
            {
                base.OnPreviewKeyDown(e);
                return;
            }

            e.Handled = true;

            if (e.Key == Key.Escape)
            {
                _armed = false;
                _owner.Cancel();
                return;
            }

            if (e.Key is Key.Back or Key.Delete)
            {
                _armed = false;
                _owner.Commit(this, default);
                return;
            }

            // Hold Ctrl and nothing has been chosen yet — wait for the real key.
            if (ModifierKeys.Contains(e.Key)) return;

            // Alt arrives as Key.System with the real key in SystemKey.
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (ModifierKeys.Contains(key)) return;

            var modifiers = HotKeyModifiers.None;
            var held = Keyboard.Modifiers;
            if (held.HasFlag(System.Windows.Input.ModifierKeys.Control)) modifiers |= HotKeyModifiers.Control;
            if (held.HasFlag(System.Windows.Input.ModifierKeys.Alt)) modifiers |= HotKeyModifiers.Alt;
            if (held.HasFlag(System.Windows.Input.ModifierKeys.Shift)) modifiers |= HotKeyModifiers.Shift;
            if (held.HasFlag(System.Windows.Input.ModifierKeys.Windows)) modifiers |= HotKeyModifiers.Windows;

            // A global shortcut with no modifier would swallow that key everywhere
            // in Windows, which is never what someone meant to do.
            if (modifiers == HotKeyModifiers.None)
            {
                Content = "Add Ctrl, Alt or Shift";
                return;
            }

            var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0) return;

            _armed = false;
            _owner.Commit(this, new HotKey(modifiers, vk));
        }
    }
}
