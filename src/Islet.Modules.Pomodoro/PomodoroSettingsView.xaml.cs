// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Pomodoro;

/// <summary>
/// The lengths, and the two rules about what happens when a block ends.
///
/// Lists rather than boxes you type a number into. Every one of these is a round
/// number somebody picks off a short list of round numbers — nobody has ever wanted
/// a 23-minute focus block — and a list cannot be left holding "4" halfway through
/// typing "45", which a text box can and which would then be saved.
///
/// Saved the moment anything changes, like every other settings page in the suite.
/// </summary>
public partial class PomodoroSettingsView : UserControl
{
    private readonly PomodoroOptions _options;
    private readonly Action _save;

    private bool _loading = true;

    internal PomodoroSettingsView(PomodoroOptions options, Action save)
    {
        _options = options;
        _save = save;

        InitializeComponent();
        PageText.Translate(this);

        Load();

        FocusMinutes.SelectionChanged += (_, _) => OnChanged();
        ShortBreakMinutes.SelectionChanged += (_, _) => OnChanged();
        LongBreakMinutes.SelectionChanged += (_, _) => OnChanged();
        BlocksBeforeLongBreak.SelectionChanged += (_, _) => OnChanged();

        AutoStartBreaks.Checked += (_, _) => OnChanged();
        AutoStartBreaks.Unchecked += (_, _) => OnChanged();
        AutoStartFocus.Checked += (_, _) => OnChanged();
        AutoStartFocus.Unchecked += (_, _) => OnChanged();
        SilenceNotifications.Checked += (_, _) => OnChanged();
        SilenceNotifications.Unchecked += (_, _) => OnChanged();
    }

    private void Load()
    {
        _loading = true;

        Fill(FocusMinutes, [15, 20, 25, 30, 45, 50, 60, 90], _options.FocusMinutes, Minutes);
        Fill(ShortBreakMinutes, [3, 5, 8, 10, 15], _options.ShortBreakMinutes, Minutes);
        Fill(LongBreakMinutes, [10, 15, 20, 25, 30], _options.LongBreakMinutes, Minutes);
        Fill(BlocksBeforeLongBreak, [2, 3, 4, 5, 6], _options.BlocksBeforeLongBreak, Blocks);

        AutoStartBreaks.IsChecked = _options.AutoStartBreaks;
        AutoStartFocus.IsChecked = _options.AutoStartFocus;
        SilenceNotifications.IsChecked = _options.SilenceNotifications;

        if (!DoNotDisturb.Shared.IsAvailable)
        {
            SilenceNotifications.IsEnabled = false;
            SilenceHint.Text = Tr("This copy of Windows does not let Islet turn Do Not Disturb on, so the timer runs without it.");
        }

        _loading = false;
    }

    private static string Minutes(int value) =>
        Plural(value, $"{value} minute", $"{value} minutes");

    private static string Blocks(int value) =>
        Plural(value, $"{value} block", $"{value} blocks");

    /// <summary>
    /// Fills a list and selects the saved value.
    ///
    /// A hand-edited file can hold a number that is not on the list. Adding it rather
    /// than selecting the nearest one means reading this page cannot quietly change
    /// what is in the file — the same bargain the island's battery threshold makes,
    /// except that here the number is worth keeping, because somebody who wrote 37
    /// into the file meant 37.
    /// </summary>
    private static void Fill(ComboBox list, int[] choices, int selected, Func<int, string> describe)
    {
        list.Items.Clear();

        var values = Array.IndexOf(choices, selected) >= 0 ? choices : [.. choices, selected];
        Array.Sort(values);

        foreach (var value in values)
        {
            var item = new ComboBoxItem
            {
                Content = describe(value),
                Tag = value.ToString(CultureInfo.InvariantCulture),
            };

            list.Items.Add(item);
            if (value == selected) list.SelectedItem = item;
        }

        list.SelectedItem ??= list.Items[0];
    }

    private static int Read(ComboBox list, int fallback) =>
        list.SelectedItem is ComboBoxItem { Tag: string tag } &&
        int.TryParse(tag, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    private void OnChanged()
    {
        if (_loading) return;

        _options.FocusMinutes = Read(FocusMinutes, _options.FocusMinutes);
        _options.ShortBreakMinutes = Read(ShortBreakMinutes, _options.ShortBreakMinutes);
        _options.LongBreakMinutes = Read(LongBreakMinutes, _options.LongBreakMinutes);
        _options.BlocksBeforeLongBreak = Read(BlocksBeforeLongBreak, _options.BlocksBeforeLongBreak);

        _options.AutoStartBreaks = AutoStartBreaks.IsChecked == true;
        _options.AutoStartFocus = AutoStartFocus.IsChecked == true;
        _options.SilenceNotifications = SilenceNotifications.IsChecked == true;

        _save();
    }
}
