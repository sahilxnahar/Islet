using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// Islet's own settings, as opposed to any one module's: whether it starts with
/// Windows, whether it looks for updates, the fan helper, and where the log lives.
///
/// Anything that belongs to a feature lives on that feature's page instead. The old
/// single settings window put the island's clock format, the menu bar's readouts and
/// the game-mode app list on one 340-line scroll, which is how a settings page ends
/// up being something people dread opening.
/// </summary>
public sealed class GeneralSettingsView : UserControl
{
    private readonly Settings _settings;
    private readonly ModuleHost _host;
    private readonly CheckBox _startAtLogin;
    private readonly CheckBox _checkUpdates;
    private readonly CheckBox _showFans;
    private readonly TextBlock _fanNote;
    private bool _loading = true;

    public GeneralSettingsView(Settings settings, ModuleHost host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        _settings = settings;
        _host = host;

        var stack = new StackPanel();

        _startAtLogin = Check("Start Islet when I sign in",
            "A shortcut in your Startup folder — nothing is written to the registry.");
        _startAtLogin.Click += (_, _) => OnStartAtLoginChanged();

        _checkUpdates = Check("Look for new versions",
            "Asks GitHub, once a day, whether a newer release exists. This is the only "
            + "network request Islet ever makes, and it is off until you switch it on.");
        _checkUpdates.Click += (_, _) => Save();

        stack.Children.Add(Card("STARTUP AND UPDATES", _startAtLogin, _checkUpdates));

        _showFans = Check("Read fan speeds",
            "Fan speeds live behind the BIOS, which needs administrator. Islet itself "
            + "stays unelevated: a separate helper does the asking, only ever reads, and "
            + "exits when Islet does.");
        _showFans.Click += (_, _) => OnShowFansChanged();
        _fanNote = new TextBlock
        {
            Style = (Style)Application.Current.FindResource("Hint"),
            Margin = new Thickness(0, 10, 0, 0),
        };
        stack.Children.Add(Card("SENSORS", _showFans, _fanNote));

        var logButton = new Button
        {
            Content = "Open the log folder",
            Style = (Style)Application.Current.FindResource("GhostButton"),
            Margin = new Thickness(0, 0, 8, 0),
        };
        logButton.Click += (_, _) => Shell.Open(Log.Directory);

        var advancedButton = new Button
        {
            Content = "Advanced settings…",
            Style = (Style)Application.Current.FindResource("GhostButton"),
        };
        advancedButton.Click += (_, _) => new SettingsWindow(_host, _settings)
        {
            Owner = Window.GetWindow(this),
        }.Show();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(logButton);
        buttons.Children.Add(advancedButton);

        stack.Children.Add(Card("ABOUT",
            new TextBlock
            {
                Text = $"Islet {Updater.Current.ToString(3)} — free and open source under the MIT "
                     + $"licence. Running on {WindowsVersion.Describe()}.",
                Style = (Style)Application.Current.FindResource("Hint"),
                Margin = new Thickness(0, 0, 0, 4),
            },
            buttons));

        Content = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 10, 0),
        };

        Load();
    }

    private void Load()
    {
        _loading = true;
        // The shortcut on disk is the truth, not the settings file: if someone deletes
        // it from the Startup folder, the tick must follow.
        _startAtLogin.IsChecked = StartupShortcut.IsEnabled;
        _checkUpdates.IsChecked = _settings.CheckForUpdates;
        _showFans.IsChecked = Sensors.IsRunning;
        _loading = false;
        UpdateFanNote();
    }

    private void OnStartAtLoginChanged()
    {
        if (_loading) return;
        var wanted = _startAtLogin.IsChecked == true;
        var ok = wanted ? StartupShortcut.Enable() : StartupShortcut.Disable();
        if (!ok) _startAtLogin.IsChecked = StartupShortcut.IsEnabled;
        _settings.StartAtLogin = StartupShortcut.IsEnabled;
        _settings.Save();
    }

    private void OnShowFansChanged()
    {
        if (_loading) return;

        if (_showFans.IsChecked == true)
        {
            if (!Sensors.Start()) _showFans.IsChecked = false;
        }
        else
        {
            Sensors.Stop();
        }

        _settings.ShowFans = Sensors.IsRunning;
        _settings.Save();
        UpdateFanNote();
    }

    private void UpdateFanNote() =>
        _fanNote.Text = Sensors.IsRunning
            ? "The helper is running."
            : Sensors.Declined
                ? "Left unelevated, so fan speeds stay unavailable."
                : Sensors.LastError ?? "";

    private void Save()
    {
        if (_loading) return;
        _settings.CheckForUpdates = _checkUpdates.IsChecked == true;
        _settings.Save();
    }

    private static CheckBox Check(string text, string hint)
    {
        var box = new CheckBox { Content = text, Margin = new Thickness(0, 0, 0, 2) };
        box.Tag = hint;
        return box;
    }

    private static Border Card(string heading, params UIElement[] children)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = heading,
            Style = (Style)Application.Current.FindResource("Heading"),
        });

        foreach (var child in children)
        {
            stack.Children.Add(child);

            // A check box carries its explanation in Tag so the caller can write the
            // two together; it is rendered here so every hint sits the same distance
            // under the thing it explains.
            if (child is CheckBox { Tag: string hint } && hint.Length > 0)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = hint,
                    Style = (Style)Application.Current.FindResource("Hint"),
                    Margin = new Thickness(26, 2, 0, 14),
                });
            }
        }

        return new Border
        {
            Style = (Style)Application.Current.FindResource("Card"),
            Child = stack,
        };
    }
}
