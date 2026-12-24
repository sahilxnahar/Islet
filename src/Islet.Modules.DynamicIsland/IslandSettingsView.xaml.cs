// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// The island's own settings, on the island's own page.
///
/// Saved the moment anything changes, and applied straight away: the island moves
/// as you pick a corner, which answers "did that do anything?" without a word.
/// </summary>
public partial class IslandSettingsView : UserControl
{
    private readonly Settings _settings;

    /// <summary>
    /// Rebuilds the island. Only the two settings that cannot be changed in place
    /// use it: auto-hide, and the two watchers. See DynamicIslandModule.
    /// </summary>
    private readonly Action _rebuild;

    /// <summary>
    /// Hands the island its settings again with the window left where it is. What
    /// every switch about what the island draws uses, which is nearly all of them.
    /// </summary>
    private readonly Action _apply;

    /// <summary>
    /// The two watchers' settings, which live in their own file rather than in the
    /// shared one. Loaded here because this page is built on demand, long after
    /// startup, so there is nothing to defer.
    /// </summary>
    private readonly IslandExtrasOptions _extras;

    private bool _loading = true;
    private bool _watchingDisplays;

    internal IslandSettingsView(Settings settings, Action rebuild, Action apply)
    {
        _settings = settings;
        _rebuild = rebuild;
        _apply = apply;
        _extras = IslandExtrasOptions.Load();

        InitializeComponent();

        Load();

        DisplayPicker.SelectionChanged += OnDisplayChanged;

        // Someone plugging a monitor in with this page open should see it appear in
        // the list, not have to close the page and come back.
        Loaded += OnViewLoaded;
        Unloaded += OnViewUnloaded;

        foreach (var box in new[] { ShowClock, ShowDate, ShowBattery, ShowStats, ShowMedia,
                                    Use24Hour, ShowSeconds })
        {
            box.Checked += (_, _) => OnChanged();
            box.Unchecked += (_, _) => OnChanged();
        }

        // Auto-hide is the one switch in the shared settings that the window cannot
        // take in place: the poll that brings the island back from off the screen is
        // built in its constructor, so turning it on means building one.
        AutoHide.Checked += (_, _) => OnChanged(rebuild: true);
        AutoHide.Unchecked += (_, _) => OnChanged(rebuild: true);

        foreach (var anchor in new[] { AnchorTopCentre, AnchorTopLeft, AnchorTopRight, AnchorBottom })
        {
            anchor.Checked += (_, _) => OnChanged();
        }

        // The two watchers save to their own file, so they are not part of OnChanged.
        // The two media-row extras live in that file too, for the same reason: they
        // belong to the island rather than to the suite.
        ShowProgress.Checked += (_, _) => OnExtrasChanged();
        ShowProgress.Unchecked += (_, _) => OnExtrasChanged();
        ShowLevelBars.Checked += (_, _) => OnExtrasChanged();
        ShowLevelBars.Unchecked += (_, _) => OnExtrasChanged();
        ShowPomodoro.Checked += (_, _) => OnExtrasChanged();
        ShowPomodoro.Unchecked += (_, _) => OnExtrasChanged();

        // The watchers hold a folder watch and a device poll, both built with the
        // window, so these three are the ones that rebuild it.
        WatchDownloads.Checked += (_, _) => OnExtrasChanged(rebuild: true);
        WatchDownloads.Unchecked += (_, _) => OnExtrasChanged(rebuild: true);
        WatchBatteries.Checked += (_, _) => OnExtrasChanged(rebuild: true);
        WatchBatteries.Unchecked += (_, _) => OnExtrasChanged(rebuild: true);
        BatteryThreshold.SelectionChanged += (_, _) => OnExtrasChanged(rebuild: true);
        PickFolder.Click += (_, _) => ChooseFolder();
        CheckBatteries.Click += (_, _) => ReportBatteries();

        // These two start and stop without the window being rebuilt.
        WatchNotifications.Checked += (_, _) => _ = AllowNotificationsAsync();
        WatchNotifications.Unchecked += (_, _) => OnExtrasChanged();
        NotificationNameOnly.Checked += (_, _) => OnExtrasChanged();
        NotificationNameOnly.Unchecked += (_, _) => OnExtrasChanged();
        FindApps.Click += (_, _) => _ = ListAppsAsync();

        WatchMeetings.Checked += (_, _) => OnExtrasChanged();
        WatchMeetings.Unchecked += (_, _) => OnExtrasChanged();
        MeetingLead.SelectionChanged += (_, _) => OnExtrasChanged();
        PickCalendar.Click += (_, _) => ChooseCalendar();
        UseWindowsCalendar.Click += (_, _) => UseCalendar("");
        CheckCalendar.Click += (_, _) => _ = ReportCalendarAsync();
    }

    /// <summary>
    /// The one place Islet asks to read notifications: here, because somebody has just
    /// asked for it. Windows may put up a prompt, and the answer is theirs. If it is
    /// no, the switch goes back, so that it never says something is on that is not.
    /// </summary>
    private async Task AllowNotificationsAsync()
    {
        if (_loading) return;

        NotificationReport.Visibility = Visibility.Collapsed;

        bool allowed;
        try
        {
            allowed = await WindowsNotifications.RequestAccessAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Log.Write($"island: asking for notifications failed ({ex.GetType().Name} 0x{ex.HResult:X8})");
            allowed = false;
        }

        if (allowed)
        {
            // Reads the switch again, which may have been turned off during the prompt.
            OnExtrasChanged();
            return;
        }

        _loading = true;
        WatchNotifications.IsChecked = false;
        _loading = false;

        NotificationReport.Visibility = Visibility.Visible;
        Report(NotificationReport,
            "Windows did not allow it. You can change that in Settings, under Privacy & security, Notifications.");
    }

    /// <summary>
    /// Offers the programs that have something in the notification centre now. On
    /// demand, because asking loads 24 MB that this page otherwise has no use for.
    /// </summary>
    private async Task ListAppsAsync()
    {
        LeaveOutReport.Text = "Looking…";

        try
        {
            var found = await Task.Run(WindowsNotifications.AppsAsync).ConfigureAwait(true);

            ShowLeaveOut(found);
            Report(LeaveOutReport, found.Count == 0
                ? "No app has a notification waiting, or Windows has not allowed Islet to look."
                : "Tick an app to leave its notifications out.");
        }
        catch (Exception ex)
        {
            Log.Write($"island: listing apps failed ({ex.GetType().Name} 0x{ex.HResult:X8})");
            Report(LeaveOutReport, "Windows did not answer. Try again in a moment.");
        }
    }

    /// <summary>The programs already left out, ticked, and then any others there are to offer.</summary>
    private void ShowLeaveOut(IReadOnlyList<QuietApp> others)
    {
        LeaveOutList.Children.Clear();

        var all = _extras.NotificationLeaveOut
            .Concat(others)
            .DistinctBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var app in all)
        {
            var name = app.Name.Length > 0 ? app.Name : app.Id;
            var box = new CheckBox
            {
                // A TextBlock, or an underscore in the name would be taken for an
                // access key and disappear.
                Content = new TextBlock { Text = name },
                Margin = new Thickness(0, 4, 0, 4),
                IsChecked = _extras.NotificationLeaveOut.Exists(a => IsSame(a, app)),
            };

            System.Windows.Automation.AutomationProperties.SetName(box, "Leave out " + name);

            box.Checked += (_, _) => LeaveOut(app, true);
            box.Unchecked += (_, _) => LeaveOut(app, false);
            LeaveOutList.Children.Add(box);
        }

        if (all.Count == 0) LeaveOutReport.Text = "None.";
    }

    private void LeaveOut(QuietApp app, bool leaveOut)
    {
        _extras.NotificationLeaveOut.RemoveAll(a => IsSame(a, app));
        if (leaveOut) _extras.NotificationLeaveOut.Add(app);

        OnExtrasChanged();
    }

    private static bool IsSame(QuietApp a, QuietApp b) =>
        string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);

    private void ChooseCalendar()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Which calendar should the island read?",
            Filter = "Calendar files (*.ics)|*.ics|All files (*.*)|*.*",
        };

        if (dialog.ShowDialog() == true) UseCalendar(dialog.FileName);
    }

    /// <param name="file">Empty for the calendar in Windows.</param>
    private void UseCalendar(string file)
    {
        _extras.CalendarFile = file;
        ShowCalendar();
        OnExtrasChanged();

        // Straight away, because choosing the wrong file looks exactly like having no
        // meetings.
        _ = ReportCalendarAsync();
    }

    private void ShowCalendar() =>
        CalendarSource.Text = _extras.CalendarFile.Length > 0 ? _extras.CalendarFile : "Windows calendar";

    private async Task ReportCalendarAsync()
    {
        CalendarReport.Text = "Reading…";
        var file = _extras.CalendarFile;

        try
        {
            var use24Hour = _settings.IslandUse24Hour;
            var text = await Task.Run(() => MeetingWatcher.DescribeAsync(file, use24Hour)).ConfigureAwait(true);

            // Another may have been chosen while this one was being read.
            if (file == _extras.CalendarFile) Report(CalendarReport, text);
        }
        catch (Exception ex)
        {
            Log.Write($"island: checking the calendar failed ({ex.GetType().Name} 0x{ex.HResult:X8})");
            Report(CalendarReport, "The calendar could not be read.");
        }
    }

    /// <summary>
    /// Answers under a button, and has a screen reader say so. Somebody who pressed the
    /// button is not looking at the line it writes to.
    /// </summary>
    private static void Report(TextBlock line, string text)
    {
        line.Text = text;

        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(line)?
            .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    /// <summary>
    /// What this machine's devices actually say, on demand.
    ///
    /// Not on a timer and not on load: walking the device list takes a few
    /// milliseconds and there is no reason to do it to somebody who opened this page
    /// to move the island to the other monitor. On demand, though, it is the only
    /// honest answer to "I ticked the box and nothing happened" — on most desktops
    /// nothing is ever going to happen, because nothing attached reports a level.
    /// </summary>
    private void ReportBatteries()
    {
        BatteryReport.Text = "Asking…";
        CheckBatteries.IsEnabled = false;

        _ = ReportBatteriesAsync();
    }

    private async Task ReportBatteriesAsync()
    {
        try
        {
            var text = await Task.Run(DeviceBatteryWatcher.DescribeWhatIsAttached).ConfigureAwait(true);
            BatteryReport.Text = text;
        }
        catch (Exception ex)
        {
            BatteryReport.Text = "Could not ask Windows: " + ex.Message;
        }
        finally
        {
            CheckBatteries.IsEnabled = true;
        }
    }

    /// <summary>
    /// Picks the folder to watch.
    ///
    /// An empty setting means "the Downloads folder, wherever it is now", which is
    /// not the same as writing today's Downloads path into the file: people move that
    /// folder onto a second drive, and a settings file holding the old path would
    /// quietly watch somewhere that no longer receives anything.
    /// </summary>
    private void ChooseFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Which folder should the island watch?",
            InitialDirectory = _extras.ResolveFolder(),
        };

        if (dialog.ShowDialog() != true) return;

        var chosen = dialog.FolderName;

        // Choosing Downloads itself goes back to meaning "wherever Downloads is",
        // rather than freezing today's path.
        _extras.DownloadFolder =
            string.Equals(chosen, IslandExtrasOptions.DefaultFolder(), StringComparison.OrdinalIgnoreCase)
                ? ""
                : chosen;

        ShowFolder();

        // The folder is what the watcher watches, and the watcher is built with the
        // window, so this one rebuilds.
        SaveExtras(rebuild: true);
    }

    private void ShowFolder() => DownloadFolder.Text = _extras.ResolveFolder();

    private void OnExtrasChanged(bool rebuild = false)
    {
        if (_loading) return;

        _extras.ShowTrackProgress = ShowProgress.IsChecked == true;
        _extras.ShowLevelBars = ShowLevelBars.IsChecked == true;
        _extras.ShowPomodoro = ShowPomodoro.IsChecked == true;
        _extras.WatchDownloads = WatchDownloads.IsChecked == true;
        _extras.WatchDeviceBatteries = WatchBatteries.IsChecked == true;
        _extras.WatchNotifications = WatchNotifications.IsChecked == true;
        _extras.NotificationNameOnly = NotificationNameOnly.IsChecked == true;
        _extras.WatchMeetings = WatchMeetings.IsChecked == true;

        if (MeetingLead.SelectedItem is ComboBoxItem { Tag: int lead }) _extras.MeetingLeadMinutes = lead;

        if (BatteryThreshold.SelectedItem is ComboBoxItem { Tag: string tag } &&
            int.TryParse(tag, CultureInfo.InvariantCulture, out var threshold))
        {
            _extras.DeviceBatteryThreshold = threshold;
        }

        SaveExtras(rebuild);
    }

    /// <summary>
    /// Writes the island's own file and tells the island to read it again.
    ///
    /// The island re-reads the file rather than being handed this copy of it, which
    /// is deliberate: this page is not the only thing that ever writes it — the
    /// device-battery ledger does too, from the window — and a page that pushed its
    /// in-memory copy across would quietly undo whatever had been written since it
    /// was loaded.
    /// </summary>
    private void SaveExtras(bool rebuild)
    {
        _extras.Save();

        if (rebuild) _rebuild();
        else _apply();
    }

    private void OnViewLoaded(object sender, RoutedEventArgs e)
    {
        if (_watchingDisplays) return;

        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        _watchingDisplays = true;
    }

    private void OnViewUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_watchingDisplays) return;

        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        _watchingDisplays = false;
    }

    /// <summary>SystemEvents raises this off the UI thread; the list lives on it.</summary>
    private void OnDisplaysChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(LoadDisplays));

    /// <summary>
    /// Fills the picker. The saved monitor stays selected even when it is not
    /// attached, so that reading this page cannot change what it says.
    /// </summary>
    private void LoadDisplays()
    {
        var wasLoading = _loading;
        _loading = true;

        DisplayPicker.Items.Clear();
        object? selected = null;

        foreach (var choice in Screens.Choices(_settings.IslandDisplay))
        {
            DisplayPicker.Items.Add(choice);

            if (string.Equals(choice.Id, _settings.IslandDisplay, StringComparison.OrdinalIgnoreCase))
                selected = choice;
        }

        DisplayPicker.SelectedItem = selected ?? DisplayPicker.Items[0];

        _loading = wasLoading;
    }

    private void OnDisplayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (DisplayPicker.SelectedItem is not DisplayChoice choice) return;
        if (string.Equals(choice.Id, _settings.IslandDisplay, StringComparison.Ordinal)) return;

        _settings.IslandDisplay = choice.Id;
        _settings.Save();
        _apply();
    }

    private void Load()
    {
        _loading = true;

        LoadDisplays();

        switch (_settings.IslandAnchor)
        {
            case IslandAnchor.TopLeft: AnchorTopLeft.IsChecked = true; break;
            case IslandAnchor.TopRight: AnchorTopRight.IsChecked = true; break;
            case IslandAnchor.BottomCentre: AnchorBottom.IsChecked = true; break;
            default: AnchorTopCentre.IsChecked = true; break;
        }

        ShowClock.IsChecked = _settings.IslandShowClock;
        ShowDate.IsChecked = _settings.IslandShowDate;
        ShowBattery.IsChecked = _settings.IslandShowBattery;
        ShowStats.IsChecked = _settings.IslandShowSystemStats;
        ShowMedia.IsChecked = _settings.IslandShowMedia;
        AutoHide.IsChecked = _settings.IslandAutoHide;
        Use24Hour.IsChecked = _settings.IslandUse24Hour;
        ShowSeconds.IsChecked = _settings.IslandShowSeconds;

        ShowProgress.IsChecked = _extras.ShowTrackProgress;
        ShowLevelBars.IsChecked = _extras.ShowLevelBars;
        ShowPomodoro.IsChecked = _extras.ShowPomodoro;

        WatchDownloads.IsChecked = _extras.WatchDownloads;
        WatchBatteries.IsChecked = _extras.WatchDeviceBatteries;
        ShowFolder();
        LoadThresholds();

        WatchNotifications.IsChecked = _extras.WatchNotifications;
        NotificationNameOnly.IsChecked = _extras.NotificationNameOnly;
        ShowLeaveOut([]);

        WatchMeetings.IsChecked = _extras.WatchMeetings;
        ShowCalendar();
        LoadLeads();

        _loading = false;
    }

    /// <summary>
    /// A short list rather than a slider. Five per cent is "it is about to die" and
    /// forty is "think about a charger"; the points in between that anyone would
    /// actually pick are these, and a slider would only invite someone to choose 23.
    /// </summary>
    private void LoadThresholds()
    {
        int[] choices = [5, 10, 15, 20, 25, 30, 40];

        BatteryThreshold.Items.Clear();

        foreach (var choice in choices)
        {
            var item = new ComboBoxItem
            {
                Content = choice.ToString(CultureInfo.CurrentCulture) + "% or less",
                Tag = choice.ToString(CultureInfo.InvariantCulture),
            };

            BatteryThreshold.Items.Add(item);
            if (choice == _extras.DeviceBatteryThreshold) BatteryThreshold.SelectedItem = item;
        }

        // A hand-edited file can hold a number that is not on the list; selecting
        // nothing beats selecting something that would overwrite it on the next tick.
        BatteryThreshold.SelectedItem ??= BatteryThreshold.Items[3];
    }

    private void LoadLeads()
    {
        MeetingLead.Items.Clear();

        // A number from an edited file goes on the list beside the usual ones, rather
        // than being changed by somebody opening this page.
        foreach (var minutes in new SortedSet<int> { 5, 10, 15, 30, _extras.MeetingLeadMinutes })
        {
            var item = new ComboBoxItem
            {
                Content = minutes == 1
                    ? "1 minute before"
                    : minutes.ToString(CultureInfo.CurrentCulture) + " minutes before",
                Tag = minutes,
            };

            MeetingLead.Items.Add(item);
            if (minutes == _extras.MeetingLeadMinutes) MeetingLead.SelectedItem = item;
        }
    }

    private void OnChanged(bool rebuild = false)
    {
        if (_loading) return;

        _settings.IslandAnchor =
            AnchorTopLeft.IsChecked == true ? IslandAnchor.TopLeft :
            AnchorTopRight.IsChecked == true ? IslandAnchor.TopRight :
            AnchorBottom.IsChecked == true ? IslandAnchor.BottomCentre :
            IslandAnchor.TopCentre;

        _settings.IslandShowClock = ShowClock.IsChecked == true;
        _settings.IslandShowDate = ShowDate.IsChecked == true;
        _settings.IslandShowBattery = ShowBattery.IsChecked == true;
        _settings.IslandShowSystemStats = ShowStats.IsChecked == true;
        _settings.IslandShowMedia = ShowMedia.IsChecked == true;
        _settings.IslandAutoHide = AutoHide.IsChecked == true;
        _settings.IslandUse24Hour = Use24Hour.IsChecked == true;
        _settings.IslandShowSeconds = ShowSeconds.IsChecked == true;

        _settings.Save();

        if (rebuild) _rebuild();
        else _apply();
    }
}
