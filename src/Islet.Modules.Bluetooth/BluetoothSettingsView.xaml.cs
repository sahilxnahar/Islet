// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Islet.Modules.Bluetooth;

/// <summary>
/// The Bluetooth-on-sleep page: the two switches, and every paired device with a
/// box beside it.
///
/// <para>Saved and applied as you change them, with no Apply button — the same as
/// the alerts and menu bar pages.</para>
/// </summary>
public partial class BluetoothSettingsView : UserControl
{
    /// <summary>
    /// One row. A class rather than a record because the check box writes back to
    /// <see cref="Chosen"/>, and because the row has to be able to refuse a tick it
    /// does not like and put the box back.
    /// </summary>
    internal sealed class DeviceRow
    {
        private readonly BluetoothSettingsView _page;
        private bool _chosen;

        internal DeviceRow(BluetoothSettingsView page, PairedDevice device, bool chosen)
        {
            _page = page;
            Device = device;
            _chosen = chosen;
        }

        internal PairedDevice Device { get; }

        /// <summary>
        /// Public, and it has to be: a WPF binding cannot see an internal property
        /// and does not say so — it resolves to nothing and the row goes blank.
        /// </summary>
        public bool Chosen
        {
            get => _chosen;
            set
            {
                if (_chosen == value) return;
                _chosen = value;
                _page.OnRowToggled(this, value);
            }
        }

        public string Title =>
            $"{Device.Name}  \u00b7  {BluetoothClassification.LabelFor(Device.Kind)}" +
            (Device.IsConnected ? "  \u00b7  connected" : "  \u00b7  not connected");

        /// <summary>
        /// The row in words. Without it the check box has no name of its own beyond
        /// the middle dots in <see cref="Title"/>, which a screen reader reads out
        /// as punctuation.
        /// </summary>
        public string Spoken =>
            $"{Device.Name}, {BluetoothClassification.LabelFor(Device.Kind)}, " +
            (Device.IsConnected ? "connected" : "not connected");

        public string Help => Device.LooksLikeInput
            ? "This device looks like something you type or point with. Ticking it means it will be disconnected when the machine sleeps, which may leave you unable to wake the machine with a keypress."
            : "Tick to disconnect this device when the machine sleeps.";

        public string Warning => Device.Kind == BluetoothDeviceKind.Mouse
            ? "This looks like a mouse. Disconnecting it on sleep saves nothing and leaves you without a pointer until it comes back."
            : "This looks like a keyboard. Disconnecting it on sleep may leave you unable to wake the machine with a keypress.";

        public Visibility WarningVisibility =>
            Device.LooksLikeInput ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly BluetoothModule _module;
    private List<DeviceRow> _rows = [];
    private bool _loading = true;

    internal BluetoothSettingsView(BluetoothModule module)
    {
        _module = module;

        InitializeComponent();

        OnSleep.IsChecked = _module.Options.DisconnectOnSleep;
        OnWake.IsChecked = _module.Options.ReconnectOnWake;

        OnSleep.Checked += (_, _) => SaveSwitches();
        OnSleep.Unchecked += (_, _) => SaveSwitches();
        OnWake.Checked += (_, _) => SaveSwitches();
        OnWake.Unchecked += (_, _) => SaveSwitches();

        RefreshButton.Click += (_, _) => ShowDevices();
        SelectAudioButton.Click += (_, _) => TickEveryAudioDevice();

        ShowDevices();
        ShowLastRun();

        _loading = false;
    }

    private void SaveSwitches()
    {
        if (_loading) return;

        _module.Options.DisconnectOnSleep = OnSleep.IsChecked == true;
        _module.Options.ReconnectOnWake = OnWake.IsChecked == true;
        _module.Apply();
    }

    private void ShowDevices()
    {
        var paired = BluetoothModule.Sweep();

        _rows = [];
        foreach (var device in paired)
            _rows.Add(new DeviceRow(this, device, _module.Options.ChoiceFor(device.Id) is not null));

        DeviceList.ItemsSource = _rows;
        EmptyLine.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        ShowError();
    }

    private void OnRowToggled(DeviceRow row, bool chosen)
    {
        // The stored "they were warned" flag is set from what the row was showing at
        // the moment it was ticked, which is the only honest reading of it: the
        // warning was on screen beside the box they clicked.
        _module.SetChosen(row.Device, chosen, confirmedInput: chosen && row.Device.LooksLikeInput);
    }

    /// <summary>
    /// Ticks the audio devices and nothing else.
    ///
    /// <para>Named for what it does rather than "select all", because it is not a
    /// select-all with an exception bolted on — a bulk action that can reach a
    /// keyboard is the thing this module exists to avoid, and
    /// <see cref="BluetoothSleepPlanner.MayBulkSelect"/> is where that rule is
    /// written down.</para>
    /// </summary>
    private void TickEveryAudioDevice()
    {
        foreach (var row in _rows)
        {
            if (row.Chosen) continue;
            if (!BluetoothSleepPlanner.MayBulkSelect(row.Device)) continue;
            if (row.Device.Kind != BluetoothDeviceKind.Audio) continue;

            row.Chosen = true;
        }

        // The rows write back through Chosen, so the list has to be rebuilt for the
        // boxes to show their new state.
        ShowDevices();
    }

    private void ShowLastRun()
    {
        if (_module.LastRun is not { } last)
        {
            LastRunLine.Visibility = Visibility.Collapsed;
            return;
        }

        LastRunLine.Text = "Last time: " +
            last.When.ToLocalTime().ToString("d MMM, HH:mm", CultureInfo.CurrentCulture) +
            " \u2014 " + last.Summary;
        LastRunLine.Visibility = Visibility.Visible;
    }

    private void ShowError()
    {
        var error = BluetoothRadio.LastErrorText;

        if (string.IsNullOrEmpty(error))
        {
            ErrorLine.Visibility = Visibility.Collapsed;
            return;
        }

        // The point of surfacing this at all: a switch that is on and silently does
        // nothing is worse than one that says what went wrong.
        ErrorLine.Text = "Last problem: " + error;
        ErrorLine.Visibility = Visibility.Visible;
    }
}
