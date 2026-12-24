// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Islet.Core;

namespace Islet.Modules.Bluetooth;

/// <summary>
/// Drops the Bluetooth devices you choose when the machine sleeps, and brings them
/// back when it wakes.
///
/// <para>The problem is ordinary. A laptop sleeps with headphones connected; the
/// headphones stay attached to a machine that is not playing anything, so they never
/// fall back to the phone, and they are flat by the afternoon. Or the reverse: the
/// machine wakes, silently takes the headset back, and the call the user was on goes
/// quiet.</para>
///
/// <para><b>Off on a fresh install, and applying to nothing.</b> Both, separately.
/// This module changes how the machine behaves, which is the line
/// <see cref="IModule.EnabledByDefault"/> draws, and on top of that its device list
/// starts empty — so even someone who switches it on has nothing happen until they
/// pick a device. There is no sensible default here: the right answer is "my
/// headphones" and nothing in Windows knows which of your devices those are.</para>
///
/// <para><b>Keyboards and mice are protected.</b> Disconnecting a Bluetooth keyboard
/// on sleep is how somebody ends up unable to wake their own machine with a keypress,
/// and disconnecting a mouse achieves nothing anyone wanted. They can be chosen, one
/// at a time and with the warning in front of you; they cannot be swept up by
/// "select all", and a device that only turns out to be a keyboard later is dropped
/// from the plan at the moment of sleep rather than going through on a tick from
/// when it was out of range and unclassifiable.</para>
/// </summary>
public sealed partial class BluetoothModule : IModule, IConfigurableModule, IDisposable
{
    private BluetoothSleepOptions _options = new();
    private BluetoothSleepService? _service;
    private bool _running;

    public string Id => "bluetooth";

    public string Name => "Bluetooth on sleep";

    public string Description =>
        "Disconnects the Bluetooth devices you choose when the machine sleeps, so your headphones go back to your phone instead of going flat.";

    /// <summary>
    /// A machine with no Bluetooth radio cannot do any of this. Shown greyed with
    /// the reason rather than hidden, because a feature that silently is not there
    /// looks like a bug.
    /// </summary>
    public bool IsAvailable => BluetoothRadio.HasRadio();

    public string? UnavailableReason =>
        IsAvailable ? null : "This machine has no Bluetooth radio, or Bluetooth is switched off in Windows.";

    /// <summary>
    /// False. It disconnects hardware, and a first run must not do that to anybody.
    /// </summary>
    public bool EnabledByDefault => false;

    internal BluetoothSleepOptions Options => _options;

    internal LastRun? LastRun => _service?.Last;

    public void Start()
    {
        if (_running) return;
        _running = true;

        _options = BluetoothSleepOptions.Load();
        _service = new BluetoothSleepService(() => _options);
        _service.Refresh();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        // Unhooks the power handler. SystemEvents is static and would otherwise keep
        // a stopped module disconnecting devices for the life of the process.
        _service?.Dispose();
        _service = null;
    }

    public void Dispose() => Stop();

    public object CreateSettingsView() => new BluetoothSettingsView(this);

    /// <summary>Every paired device, with the detail the settings page needs.</summary>
    internal static IReadOnlyList<PairedDevice> Sweep() => BluetoothRadio.Paired(withServices: true);

    /// <summary>
    /// Saves and re-applies. Called by the settings page on every change, so there is
    /// no Apply button — the same as the alerts and menu bar pages.
    /// </summary>
    internal void Apply()
    {
        BluetoothSleepOptions.Sanitise(_options);
        _options.Save();
        _service?.Refresh();
    }

    /// <summary>
    /// Ticks or unticks one device.
    ///
    /// <para><paramref name="confirmedInput"/> is the record of whether the user was
    /// looking at the keyboard-or-mouse warning when they ticked it. It is stored
    /// rather than re-derived because the classification is not stable over time —
    /// see <see cref="DeviceChoice.InputDeviceConfirmed"/>.</para>
    /// </summary>
    internal void SetChosen(PairedDevice device, bool chosen, bool confirmedInput)
    {
        var existing = _options.ChoiceFor(device.Id);

        if (!chosen)
        {
            if (existing is not null) _options.Devices.Remove(existing);
            Apply();
            return;
        }

        if (existing is null)
        {
            existing = new DeviceChoice { Id = device.Id };
            _options.Devices.Add(existing);
        }

        existing.Name = device.Name;
        existing.InputDeviceConfirmed = confirmedInput;

        Apply();
    }
}
