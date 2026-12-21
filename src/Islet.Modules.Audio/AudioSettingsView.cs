// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core.Audio;

namespace Islet.Modules.Audio;

/// <summary>
/// The module's page: the output priority list, the duck, and the badge.
///
/// In code rather than XAML, like the input and display pages, and for the same
/// reason: the device list is a length nobody knows until something is plugged
/// in, and half the rows are built from it.
///
/// The list shows devices that are not here as well as the ones that are. That
/// is the whole point of a priority list — you rank the headphones while they
/// are in, and the ranking has to survive taking them out.
/// </summary>
internal sealed class AudioSettingsView : UserControl
{
    private readonly AudioModule _module;
    private readonly AudioOptions _options;
    private readonly StackPanel _list;
    private readonly StackPanel _apps;
    private readonly TextBlock _status;
    private readonly TextBlock _micStatus;
    private readonly TextBlock _appStatus;

    internal AudioSettingsView(AudioModule module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _options = module.Options;

        _list = new StackPanel();
        _apps = new StackPanel();
        _status = Hint("");
        _micStatus = Hint("");
        _appStatus = Hint("");

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(MicrophoneCard());
        root.Children.Add(PriorityCard());
        root.Children.Add(AppRoutingCard());
        root.Children.Add(DuckCard());

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        BuildList();
        UpdateStatus();
        BuildAppList();
    }

    // ---- microphones ----------------------------------------------------

    private Border MicrophoneCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "MICROPHONES", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "The mute key, the Sound flyout and Win+Alt+K all act on the default microphone " +
            "only. On a call with the laptop open and a headset plugged in, the laptop's " +
            "array stays live. This mutes every one of them and then reads each back to " +
            "check it took."));

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };

        var mute = new Button { Content = "Mute them all", Style = Find("GhostButton") };
        mute.Click += (_, _) => ReportMute(_module.SetMute(true));
        row.Children.Add(mute);

        var unmute = new Button
        {
            Content = "Unmute",
            Style = Find("GhostButton"),
            Margin = new Thickness(8, 0, 0, 0),
        };

        unmute.Click += (_, _) => ReportMute(_module.SetMute(false));
        row.Children.Add(unmute);

        panel.Children.Add(row);
        panel.Children.Add(_micStatus);

        var mics = AudioEndpoints.List(AudioDirection.Input);
        _micStatus.Text = mics.Count switch
        {
            0 => "No microphones found.",
            1 => "One microphone: " + mics[0].Name + ".",
            _ => string.Create(CultureInfo.CurrentCulture, $"{mics.Count} microphones. All of them."),
        };

        panel.Children.Add(Hint(
            "The shortcut for this is on the Shortcuts page, under Tools, and starts unbound " +
            "so it cannot collide with anything on first run."));

        panel.Children.Add(Switch(
            "Show a badge on screen while muted",
            _options.ShowMutedBadge,
            value => { _options.ShowMutedBadge = value; Apply(); }));

        panel.Children.Add(Choice(
            "Badge position",
            "Corner of the screen the muted-microphone badge sits in",
            ["Top centre", "Top left", "Top right", "Bottom right"],
            (int)_options.BadgePosition,
            index => { _options.BadgePosition = (BadgeCorner)index; Apply(); }));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private void ReportMute(MicMuteReport report) => _micStatus.Text = report.Summary() + ".";

    // ---- priority -------------------------------------------------------

    private Border PriorityCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "OUTPUT PRIORITY", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "Put your outputs in the order you want them. When one is plugged in or taken " +
            "out, Islet moves to the highest one on the list that is actually there. It only " +
            "acts when a device arrives or leaves — if you pick a device by hand it is left " +
            "alone for as long as that device is plugged in."));

        panel.Children.Add(Switch(
            "Follow the list when devices change",
            _options.FollowPriority,
            value => { _options.FollowPriority = value; Apply(); }));

        panel.Children.Add(_list);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };

        var refresh = new Button { Content = "Look again", Style = Find("GhostButton") };
        refresh.Click += (_, _) => { BuildList(); UpdateStatus(); };
        row.Children.Add(refresh);

        var now = new Button
        {
            Content = "Apply now",
            Style = Find("GhostButton"),
            Margin = new Thickness(8, 0, 0, 0),
        };

        now.Click += (_, _) =>
        {
            _module.ApplyPriorityNow();
            BuildList();
            UpdateStatus();
        };

        row.Children.Add(now);
        panel.Children.Add(row);
        panel.Children.Add(_status);

        return new Border { Style = Find("Card"), Child = panel };
    }

    /// <summary>
    /// Every output: the ones ranked, in order, then the ones that are plugged in
    /// and not ranked yet.
    /// </summary>
    private void BuildList()
    {
        _list.Children.Clear();

        var present = AudioEndpoints.List(AudioDirection.Output);
        var presentById = new Dictionary<string, AudioEndpoint>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in present) presentById[device.Id] = device;

        for (var i = 0; i < _options.OutputPriority.Count; i++)
        {
            var ranked = _options.OutputPriority[i];
            var here = presentById.TryGetValue(ranked.Id, out var live);

            // Keep the saved name fresh: a driver update renames a device and the
            // row would otherwise show what it was called a year ago.
            if (here && live is not null && !string.IsNullOrWhiteSpace(live.Name)) ranked.Name = live.Name;

            _list.Children.Add(Row(ranked.Name, here, live?.IsDefault == true, i));
        }

        foreach (var device in present)
        {
            if (Ranked(device.Id)) continue;
            _list.Children.Add(UnrankedRow(device));
        }

        if (_list.Children.Count == 0) _list.Children.Add(Hint("No outputs found."));
    }

    private Grid Row(string name, bool present, bool isDefault, int index)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var rank = new TextBlock
        {
            Text = (index + 1).ToString(CultureInfo.CurrentCulture) + ".",
            VerticalAlignment = VerticalAlignment.Center,
            Style = Find("Hint"),
        };

        Grid.SetColumn(rank, 0);

        var label = new TextBlock
        {
            Text = name + (isDefault ? "   — in use" : present ? "   — plugged in" : "   — not here"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = present ? 1.0 : 0.5,
        };

        Grid.SetColumn(label, 1);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Small("↑", () => Move(index, -1), index > 0));
        buttons.Children.Add(Small("↓", () => Move(index, 1), index < _options.OutputPriority.Count - 1));
        buttons.Children.Add(Small("✕", () => RemoveAt(index), true));
        Grid.SetColumn(buttons, 2);

        grid.Children.Add(rank);
        grid.Children.Add(label);
        grid.Children.Add(buttons);
        return grid;
    }

    private Grid UnrankedRow(AudioEndpoint device)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = device.Name + (device.IsDefault ? "   — in use, not ranked" : "   — not ranked"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = 0.75,
        };

        Grid.SetColumn(label, 1);

        var add = Small("+ Add", () =>
        {
            _options.OutputPriority.Add(new AudioOptions.RankedDevice { Id = device.Id, Name = device.Name });
            Apply();
            BuildList();
            UpdateStatus();
        }, true);

        Grid.SetColumn(add, 2);

        grid.Children.Add(label);
        grid.Children.Add(add);
        return grid;
    }

    private void Move(int index, int by)
    {
        var to = index + by;
        if (to < 0 || to >= _options.OutputPriority.Count) return;

        (_options.OutputPriority[index], _options.OutputPriority[to]) =
            (_options.OutputPriority[to], _options.OutputPriority[index]);

        Apply();
        BuildList();
        UpdateStatus();
    }

    private void RemoveAt(int index)
    {
        if (index < 0 || index >= _options.OutputPriority.Count) return;

        _options.OutputPriority.RemoveAt(index);
        Apply();
        BuildList();
        UpdateStatus();
    }

    private bool Ranked(string id)
    {
        foreach (var ranked in _options.OutputPriority)
        {
            if (string.Equals(ranked.Id, id, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private void UpdateStatus()
    {
        var present = new List<string>();
        foreach (var device in AudioEndpoints.List(AudioDirection.Output)) present.Add(device.Id);

        var best = OutputPolicy.Best(_options.PriorityIds, present);

        var line = best is null
            ? "Right now nothing on the list is plugged in, so Islet would leave the device alone."
            : "Right now the list would pick " + NameOf(best) + ".";

        _status.Text = line + "  " + _module.LastDecision;
    }

    private static string NameOf(string id)
    {
        foreach (var device in AudioEndpoints.List(AudioDirection.Output))
        {
            if (string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase)) return device.Name;
        }

        return AudioEndpoints.Brief(id);
    }

    // ---- per-application output -----------------------------------------

    /// <summary>
    /// Pairing one application with one output: music to the speakers while a
    /// call holds the headset.
    ///
    /// <para>The card is built around what the feature can honestly offer. An
    /// application can only be paired while it is making sound, because the only
    /// handle Windows gives for this is a process id — so the chooser lists
    /// what is running, and the saved pairings are listed separately above it
    /// and survive the application closing. A pairing whose device is unplugged
    /// stays on the page saying so, rather than vanishing.</para>
    ///
    /// <para>If Windows will not hand over the interface at all, the card says
    /// that in one sentence and shows nothing else. A page of switches that do
    /// nothing is worse than an admission.</para>
    /// </summary>
    private Border AppRoutingCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "PER-APP OUTPUT", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "Send one application's sound somewhere of its own — music to the speakers while " +
            "a call keeps the headset. Windows has had this in Settings since 2018 but has " +
            "never published the API for it, so Islet talks to the same undocumented interface " +
            "the Settings page uses."));

        if (AudioModule.RoutingUnavailable is { } why)
        {
            panel.Children.Add(Hint(why + " Nothing on this card would do anything, so it is not shown."));
            return new Border { Style = Find("Card"), Child = panel };
        }

        panel.Children.Add(Hint(
            "Windows remembers the pairing itself, keyed by the program's file — so it holds " +
            "after the application closes, after Islet closes, and across a restart. " +
            "\"Back to default\" really removes it rather than pinning the program to whatever " +
            "the default is today."));

        panel.Children.Add(Switch(
            "Apply the pairings",
            _options.RouteApps,
            value =>
            {
                _options.RouteApps = value;
                Apply();
                _module.ApplyRoutesNow();
                BuildAppList();
            }));

        panel.Children.Add(_apps);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };

        var refresh = new Button { Content = "Look again", Style = Find("GhostButton") };
        refresh.Click += (_, _) => BuildAppList();
        row.Children.Add(refresh);

        var now = new Button
        {
            Content = "Apply now",
            Style = Find("GhostButton"),
            Margin = new Thickness(8, 0, 0, 0),
        };

        now.Click += (_, _) => { _module.ApplyRoutesNow(); BuildAppList(); };
        row.Children.Add(now);

        panel.Children.Add(row);
        panel.Children.Add(_appStatus);

        return new Border { Style = Find("Card"), Child = panel };
    }

    /// <summary>
    /// The saved pairings first, then the applications currently making sound
    /// that are not paired yet.
    /// </summary>
    private void BuildAppList()
    {
        _apps.Children.Clear();

        var outputs = AudioEndpoints.List(AudioDirection.Output);
        var outputById = new Dictionary<string, AudioEndpoint>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in outputs) outputById[device.Id] = device;

        // One row per application, not per process: a browser with six processes
        // making sound is one thing to the person reading the page, and the
        // override is keyed by the executable anyway.
        var running = new Dictionary<string, AudioAppSession>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in AudioEndpoints.AppSessions())
        {
            if (session.Executable is null) continue;
            running.TryAdd(session.Executable, session);
        }

        foreach (var route in _options.AppRoutes)
        {
            var here = outputById.TryGetValue(route.DeviceId, out var live);

            // Keep the saved name fresh, the same way the priority list does.
            if (here && live is not null && !string.IsNullOrWhiteSpace(live.Name)) route.DeviceName = live.Name;

            var state = !here
                ? "device not plugged in — pairing kept"
                : running.ContainsKey(route.Executable) ? "in use" : "not running";

            _apps.Children.Add(PairedRow(route, state));
        }

        var any = false;
        foreach (var (executable, session) in running)
        {
            if (Paired(executable)) continue;
            _apps.Children.Add(UnpairedRow(session, outputs));
            any = true;
        }

        if (_options.AppRoutes.Count == 0 && !any)
        {
            _apps.Children.Add(Hint(
                "Nothing is making sound at the moment. Start something playing and it will " +
                "appear here to be paired."));
        }

        _appStatus.Text = _module.LastRouteNote;
    }

    private Grid PairedRow(AudioOptions.AppRoute route, string state)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = route.Name + "  →  " + route.DeviceName + "   — " + state,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = state.StartsWith("device not", StringComparison.Ordinal) ? 0.6 : 1.0,
        };

        AutomationProperties.SetName(
            label, route.Name + " plays through " + route.DeviceName + ", " + state);

        Grid.SetColumn(label, 0);

        var back = Small("Back to default", () => Unpair(route), true);
        AutomationProperties.SetName(back, "Stop sending " + route.Name + " to " + route.DeviceName);
        Grid.SetColumn(back, 1);

        grid.Children.Add(label);
        grid.Children.Add(back);
        return grid;
    }

    private Grid UnpairedRow(AudioAppSession session, IReadOnlyList<AudioEndpoint> outputs)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = session.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = 0.75,
        };

        Grid.SetColumn(label, 0);

        var box = new ComboBox { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(box, "Output for " + session.Name);

        box.Items.Add("Send it to…");
        foreach (var device in outputs) box.Items.Add(device.Name);
        box.SelectedIndex = 0;

        box.SelectionChanged += (_, _) =>
        {
            var index = box.SelectedIndex - 1;
            if (index < 0 || index >= outputs.Count) return;
            Pair(session, outputs[index]);
        };

        Grid.SetColumn(box, 1);

        grid.Children.Add(label);
        grid.Children.Add(box);
        return grid;
    }

    private void Pair(AudioAppSession session, AudioEndpoint device)
    {
        if (session.Executable is null) return;

        // A pairing supersedes a clear that had not been carried out yet. Leaving
        // the clear pending would undo this a few seconds from now.
        _options.PendingClears.RemoveAll(p =>
            string.Equals(p, session.Executable, StringComparison.OrdinalIgnoreCase));

        _options.AppRoutes.Add(new AudioOptions.AppRoute
        {
            Executable = session.Executable,
            Name = session.Name,
            DeviceId = device.Id,
            DeviceName = device.Name,
        });

        Apply();
        _module.ApplyRoutesNow();
        BuildAppList();
    }

    /// <summary>
    /// Removes a pairing, and makes sure Windows is told.
    ///
    /// <para>Deleting the row is the easy half. Windows is holding the override,
    /// not Islet, so the row going away would leave the application pinned with
    /// nothing on the page saying so. The clear is recorded as pending and
    /// <see cref="AudioModule.ApplyRoutesNow"/> carries it out at once if the
    /// application is running — and the next time it is seen if it is not.</para>
    /// </summary>
    private void Unpair(AudioOptions.AppRoute route)
    {
        _options.AppRoutes.Remove(route);

        if (!_options.PendingClears.Exists(p =>
                string.Equals(p, route.Executable, StringComparison.OrdinalIgnoreCase)))
        {
            _options.PendingClears.Add(route.Executable);
        }

        Apply();
        _module.ApplyRoutesNow();
        BuildAppList();
    }

    private bool Paired(string executable)
    {
        foreach (var route in _options.AppRoutes)
        {
            if (string.Equals(route.Executable, executable, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    // ---- ducking --------------------------------------------------------

    private Border DuckCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "QUIET UNPLUG", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "Pull the headphones out at three in the morning and the speakers should not wake " +
            "the house. Islet cannot react fast enough to beat the first sound — by the time " +
            "Windows says the jack has gone, the audio engine has already moved the stream. So " +
            "it does not react: while something else is playing, every other output is already " +
            "sitting at the level below, lowered at leisure, and the unplug has nothing to race."));

        panel.Children.Add(Switch(
            "Keep the other outputs quiet",
            _options.DuckOnUnplug,
            value => { _options.DuckOnUnplug = value; Apply(); }));

        panel.Children.Add(Slider(
            "Quiet level",
            "Level the other outputs are held at, percent",
            _options.DuckPercent,
            1,
            100,
            value => { _options.DuckPercent = (int)value; Apply(); }));

        panel.Children.Add(Hint(
            "The level is given back when you choose that device yourself. After an unplug it " +
            "stays quiet — that is the point — and the slider is yours again."));

        if (_module.LastNoticeMs is { } ms)
        {
            panel.Children.Add(Hint(string.Create(
                CultureInfo.CurrentCulture,
                $"The last device change reached Islet {ms:F1} ms after Windows raised it.")));
        }

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- plumbing -------------------------------------------------------

    private void Apply() => _module.ApplyOptions(_options);

    private static Button Small(string text, Action click, bool enabled)
    {
        var button = new Button
        {
            Content = text,
            Style = Find("GhostButton"),
            Margin = new Thickness(4, 0, 0, 0),
            Padding = new Thickness(8, 2, 8, 2),
            MinWidth = 30,
            IsEnabled = enabled,
        };

        button.Click += (_, _) => click();
        return button;
    }

    private static CheckBox Switch(string label, bool value, Action<bool> apply)
    {
        var box = new CheckBox
        {
            Content = label,
            IsChecked = value,
            Margin = new Thickness(0, 8, 0, 0),
        };

        box.Checked += (_, _) => apply(true);
        box.Unchecked += (_, _) => apply(false);
        return box;
    }

    private static Grid Choice(string label, string spoken, string[] items, int selected,
        Action<int> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 0);

        var box = new ComboBox
        {
            SelectedIndex = Math.Clamp(selected, 0, items.Length - 1),
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 160,
        };

        AutomationProperties.SetName(box, spoken);

        foreach (var item in items) box.Items.Add(item);
        box.SelectionChanged += (_, _) => apply(box.SelectedIndex);
        Grid.SetColumn(box, 1);

        grid.Children.Add(name);
        grid.Children.Add(box);
        return grid;
    }

    private static Grid Slider(string label, string spoken, double value, double min, double max,
        Action<double> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 4) };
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
            LargeChange = 10,
        };

        AutomationProperties.SetName(slider, spoken);
        Grid.SetColumn(slider, 1);

        var readout = new TextBlock
        {
            Text = Percent(slider.Value),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = Find("Hint"),
        };

        Grid.SetColumn(readout, 2);

        slider.ValueChanged += (_, e) =>
        {
            readout.Text = Percent(e.NewValue);
            apply(e.NewValue);
        };

        grid.Children.Add(name);
        grid.Children.Add(slider);
        grid.Children.Add(readout);
        return grid;
    }

    private static string Percent(double value) =>
        ((int)value).ToString(CultureInfo.CurrentCulture) + "%";

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;
}
