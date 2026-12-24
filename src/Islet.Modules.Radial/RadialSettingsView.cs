// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Islet.Modules.Radial;

/// <summary>
/// Arranging the ring: how many slots, how big the dead zone, and what sits in
/// each direction.
///
/// Written in code rather than XAML because the page is a list whose length is a
/// setting on the same page — change the slot count and the rows below it change
/// with it — and a template over that is harder to follow than the loop.
///
/// The slot list is shown in clock order with the direction named, not numbered.
/// "Up", "Upper right", "Right" is how anybody thinks about a ring they are about
/// to flick at; "slot 3" is how the file stores it.
/// </summary>
internal sealed class RadialSettingsView : UserControl
{
    private readonly RadialModule _module;
    private readonly StackPanel _slotRows = new();

    private IReadOnlyList<RadialAction> _actions = [];
    private bool _loading;
    private bool _actionsLoaded;

    internal RadialSettingsView(RadialModule module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(Intro());
        root.Children.Add(ShapeCard());
        root.Children.Add(new Border { Style = Find("Card"), Child = SlotsPanel() });

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        // Built here rather than in a field initialiser so the page pays for it
        // when it is opened, which is the only time it is right: the palette reads
        // the Recycle Bin's size and the TCP table to build this list.
        LoadActions();
    }

    /// <summary>
    /// Reads the list of actions away from the UI thread and fills the rows in when it
    /// arrives. Reading it takes from a tenth to half a second, and the page used to
    /// wait for it before drawing anything.
    ///
    /// The rows are not drawn first with an empty list: every slot would claim that
    /// its action is no longer in the palette.
    /// </summary>
    private async void LoadActions()
    {
        try
        {
            _slotRows.Children.Add(Hint("Loading the actions\u2026"));
            _actions = await Task.Run(RadialActions.All);
            _actionsLoaded = true;
            BuildSlots();
        }
        catch (Exception ex)
        {
            Core.Log.Write($"radial: could not list the actions: {ex}");
            _slotRows.Children.Clear();
            _slotRows.Children.Add(Hint("Islet could not list the actions. The log says why."));
        }
    }

    private static StackPanel Intro()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        panel.Children.Add(Hint(
            "Hold the shortcut, flick the mouse towards a slot and let go. The direction " +
            "is what selects, not the distance, so a short flick works as well as a long " +
            "sweep. Let go while the pointer is still in the middle and nothing runs."));
        panel.Children.Add(Hint(
            "The actions are the command palette's. Anything added there turns up here, " +
            "which is the point — two lists of actions would not stay the same for long."));
        return panel;
    }

    private Border ShapeCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "THE RING", Style = Find("Heading") });

        panel.Children.Add(Slider(
            "Slots",
            "Number of slots in the ring",
            _module.Options.Slots,
            RadialGeometry.MinimumSlots,
            RadialGeometry.MaximumSlots,
            value =>
            {
                if (_loading) return;
                _module.Options.Slots = (int)value;
                _module.Options.Save();
                BuildSlots();
            },
            v => ((int)v).ToString(CultureInfo.CurrentCulture)));

        panel.Children.Add(Hint(
            "Eight is 45 degrees a slot, which is wide enough that a careless flick still " +
            "lands where it was aimed. Twelve is 30 degrees and starts to need care."));

        panel.Children.Add(Slider(
            "Dead zone",
            "Dead zone in the middle of the ring, pixels",
            _module.Options.DeadZone,
            RadialGeometry.MinimumDeadZone,
            RadialGeometry.MaximumDeadZone,
            value =>
            {
                if (_loading) return;
                _module.Options.DeadZone = value;
                _module.Options.Save();
            },
            v => ((int)v).ToString(CultureInfo.CurrentCulture) + " px",

            // 16 to 160 pixels. An arrow key moves one, which is the precision the
            // slider is for; Page Up and Page Down move sixteen, so the whole range
            // is nine presses rather than thirty-six.
            largeChange: 16));

        panel.Children.Add(Hint(
            "The circle in the middle where nothing is selected. It is the cancel that " +
            "costs nothing, because the pointer is already in it when the ring opens."));

        var release = new CheckBox
        {
            Content = "Letting go of the shortcut runs the selected slot",
            IsChecked = _module.Options.CommitOnRelease,
            Margin = new Thickness(0, 12, 0, 4),
        };
        release.Checked += (_, _) => SetCommitOnRelease(true);
        release.Unchecked += (_, _) => SetCommitOnRelease(false);
        panel.Children.Add(release);

        panel.Children.Add(Hint(
            "On, this is hold-flick-release. Off, the ring stays up and waits for a click " +
            "or a number key, which is easier with a pen or a trackpad."));

        var show = new Button
        {
            Content = "Show me the ring",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 12, 0, 0),
        };

        // Opened with no chord, so it waits to be clicked rather than running
        // whatever the pointer happens to be pointing at when a key comes up.
        show.Click += (_, _) => _module.Open();
        panel.Children.Add(show);

        panel.Children.Add(Hint(
            "Escape or a right-click closes it. The shortcut itself is on the Shortcuts page."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private void SetCommitOnRelease(bool on)
    {
        if (_loading) return;
        _module.Options.CommitOnRelease = on;
        _module.Options.Save();
    }

    private StackPanel SlotsPanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT SITS WHERE", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "Clockwise from the top. A slot set to a sub-ring opens a second ring of its " +
            "own — one level, and no deeper: a ring you have to navigate is just a menu " +
            "drawn in a circle."));
        panel.Children.Add(_slotRows);
        return panel;
    }

    /// <summary>Rebuilt whenever the slot count changes, which is the only thing that moves rows.</summary>
    private void BuildSlots()
    {
        // The slot count can be changed while the actions are still being read. The
        // rows are drawn from the current count when they arrive.
        if (!_actionsLoaded) return;

        _loading = true;
        try
        {
            _module.Options.Normalise();
            _slotRows.Children.Clear();

            var slots = _module.Options.Items;
            for (var i = 0; i < slots.Count; i++)
            {
                _slotRows.Children.Add(SlotRow(i, slots[i]));
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private Grid SlotRow(int index, RadialSlot slot)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var direction = DirectionName(index, _module.Options.Slots);

        var where = new TextBlock
        {
            Text = direction,
            VerticalAlignment = VerticalAlignment.Center,
            Style = Find("Hint"),
        };
        Grid.SetColumn(where, 0);
        grid.Children.Add(where);

        var picker = new ComboBox { VerticalAlignment = VerticalAlignment.Center };

        // Named rather than linked to the label beside it. The label is the bare
        // direction — "Up", "Left" — and read out on its own in front of the chosen
        // action it is indistinguishable from an action called "Up". The direction
        // comes from the same call that writes the label, so the two cannot drift.
        AutomationProperties.SetName(picker, "Action for the " + direction + " slot");

        // Three kinds of entry, in the order somebody reaches for them: nothing,
        // the actions, and then the sub-ring that has to be built elsewhere.
        picker.Items.Add(new Choice(null, "— empty —"));
        foreach (var action in _actions) picker.Items.Add(new Choice(action.Id, action.Title));

        if (slot.IsSubMenu)
        {
            var label = (slot.Label ?? "Sub-ring") + " — a sub-ring of " +
                        slot.Children!.Count.ToString(CultureInfo.CurrentCulture) + " actions";
            var entry = new Choice(SubMenuMarker, label);
            picker.Items.Add(entry);
            picker.SelectedItem = entry;
        }
        else
        {
            foreach (Choice choice in picker.Items)
            {
                if (!string.Equals(choice.Id, slot.CommandId, StringComparison.Ordinal)) continue;
                picker.SelectedItem = choice;
                break;
            }

            // A command id that is no longer in the palette. Said out loud rather
            // than silently reset to empty: a settings file outlives the version
            // that wrote it, and quietly dropping somebody's choice is worse than
            // telling them it has gone.
            if (picker.SelectedItem is null && !string.IsNullOrWhiteSpace(slot.CommandId))
            {
                var missing = new Choice(slot.CommandId, slot.CommandId + " — no longer in the palette");
                picker.Items.Add(missing);
                picker.SelectedItem = missing;
            }

            picker.SelectedItem ??= picker.Items[0];
        }

        picker.SelectionChanged += (_, _) =>
        {
            if (_loading || picker.SelectedItem is not Choice chosen) return;

            // The sub-ring entry is a label for something that already exists, not
            // something this box can create. Choosing it again changes nothing.
            if (string.Equals(chosen.Id, SubMenuMarker, StringComparison.Ordinal)) return;

            slot.Children = null;
            slot.CommandId = chosen.Id;

            // Cached here, where the palette's list is already in hand, so that the
            // ring itself never has to build it.
            var action = Lookup(chosen.Id);
            slot.Label = action?.Title ?? chosen.Label;
            slot.Glyph = action?.Glyph;

            if (chosen.Id is null) { slot.Label = null; slot.Glyph = null; }

            _module.Options.Save();
        };

        Grid.SetColumn(picker, 1);
        grid.Children.Add(picker);
        return grid;
    }

    private RadialAction? Lookup(string? id)
    {
        if (id is null) return null;

        foreach (var action in _actions)
        {
            if (string.Equals(action.Id, id, StringComparison.Ordinal)) return action;
        }

        return null;
    }

    /// <summary>
    /// The direction a slot points in, in words.
    ///
    /// Only the counts where every slot lands on a compass point get named — four,
    /// eight and twelve. For anything else the angle is the honest answer, and a
    /// made-up name like "upper-upper-right" would be worse than a number.
    /// </summary>
    internal static string DirectionName(int index, int slots)
    {
        var count = RadialGeometry.ClampSlots(slots);

        string[]? names = count switch
        {
            4 => ["Up", "Right", "Down", "Left"],
            8 => ["Up", "Upper right", "Right", "Lower right", "Down", "Lower left", "Left", "Upper left"],
            12 => ["12 o'clock", "1 o'clock", "2 o'clock", "3 o'clock", "4 o'clock", "5 o'clock",
                   "6 o'clock", "7 o'clock", "8 o'clock", "9 o'clock", "10 o'clock", "11 o'clock"],
            _ => null,
        };

        if (names is not null && index >= 0 && index < names.Length) return names[index];

        var angle = RadialGeometry.CentreAngle(index, count);
        return angle.ToString("0", CultureInfo.CurrentCulture) + "°";
    }

    private const string SubMenuMarker = "\u0001submenu";

    private sealed record Choice(string? Id, string Label)
    {
        public override string ToString() => Label;
    }

    // ---- small builders, the same shape the display page uses ----

    /// <summary>
    /// A labelled slider. <paramref name="spoken"/> is what a screen reader says:
    /// the label on its own is a noun with no unit, and a reader announces the
    /// value without saying what the value counts.
    /// </summary>
    private static Grid Slider(
        string label, string spoken, double value, double min, double max,
        Action<double> apply, Func<double, string> format, double largeChange = 4)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 0);

        var slider = new Islet.A11y.SpokenValueSlider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            VerticalAlignment = VerticalAlignment.Center,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            IsMoveToPointEnabled = true,
            SmallChange = 1,
            LargeChange = largeChange,
        };
        AutomationProperties.SetName(slider, spoken);
        Grid.SetColumn(slider, 1);

        var readout = new TextBlock
        {
            Text = format(slider.Value),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = Find("Hint"),
        };
        Grid.SetColumn(readout, 2);

        slider.ValueChanged += (_, e) =>
        {
            readout.Text = format(e.NewValue);
            apply(e.NewValue);
        };

        grid.Children.Add(name);
        grid.Children.Add(slider);
        grid.Children.Add(readout);
        return grid;
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static System.Windows.Style? Find(string key) =>
        Application.Current?.TryFindResource(key) as System.Windows.Style;
}
